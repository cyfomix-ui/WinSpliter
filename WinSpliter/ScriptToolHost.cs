using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinSpliter;

internal sealed class LocalizedText
{
    public string Ja { get; set; } = "";
    public string En { get; set; } = "";
    public string Current => L10n.Japanese ? (string.IsNullOrWhiteSpace(Ja) ? En : Ja) : (string.IsNullOrWhiteSpace(En) ? Ja : En);
}

internal sealed class ScriptToolManifest
{
    public string Id { get; set; } = "";
    public Dictionary<string,string> Name { get; set; } = new();
    public Dictionary<string,string> Description { get; set; } = new();
    public string Version { get; set; } = "1.0.0";
    public string Icon { get; set; } = "";
    public string Type { get; set; } = "";
    public string EntryPoint { get; set; } = "";
    public string[] Arguments { get; set; } = [];
    public bool SingleInstance { get; set; } = true;
    public bool ShowConsole { get; set; }
    public string Protocol { get; set; } = "jsonl-stdio-v1";
    public string[] Capabilities { get; set; } = [];
    public string DisplayName => Name.TryGetValue(L10n.Japanese ? "ja" : "en", out var v) ? v : Name.Values.FirstOrDefault() ?? Id;
    public string DisplayDescription => Description.TryGetValue(L10n.Japanese ? "ja" : "en", out var v) ? v : Description.Values.FirstOrDefault() ?? "";
}

internal sealed record ScriptPaneContext(string PaneId,int Index,string Title,string ManagedHwnd,int ProcessId,string ProcessName,string WindowClass,string WindowTitle,bool Visible,bool Iconic,Rectangle ContentBoundsScreen);
internal sealed record ScriptWorkspaceContext(string WorkspaceId,string FrameHwnd,bool Active,Rectangle Bounds,IReadOnlyList<ScriptPaneContext> Panes);

internal sealed class ScriptToolDefinition
{
    public required string DirectoryPath { get; init; }
    public required string ManifestPath { get; init; }
    public required string EntryPointPath { get; init; }
    public required ScriptToolManifest Manifest { get; init; }
    public required string ManifestHash { get; init; }
}

internal sealed class ScriptToolManager : IDisposable
{
    private const int MaxMessageBytes = 1024 * 1024;
    private readonly MainForm _workspace;
    private readonly Dictionary<string,ScriptToolDefinition> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,ScriptToolSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    public event EventHandler? ToolsChanged;
    public IReadOnlyCollection<ScriptToolDefinition> Tools => _tools.Values;
    public static string ToolsRoot => Path.Combine(AppContext.BaseDirectory,"Tools");

    public ScriptToolManager(MainForm workspace) { _workspace=workspace; Reload(); }

    public void Reload()
    {
        _tools.Clear(); Directory.CreateDirectory(ToolsRoot);
        foreach(var manifestPath in Directory.EnumerateFiles(ToolsRoot,"tool.json",SearchOption.AllDirectories))
        {
            try
            {
                var dir=Path.GetDirectoryName(manifestPath)!;
                if (!string.Equals(Path.GetDirectoryName(dir),ToolsRoot,StringComparison.OrdinalIgnoreCase)) continue;
                var json=File.ReadAllText(manifestPath,Encoding.UTF8);
                var m=JsonSerializer.Deserialize<ScriptToolManifest>(json,new JsonSerializerOptions{PropertyNameCaseInsensitive=true}) ?? throw new InvalidDataException("Empty manifest");
                if(string.IsNullOrWhiteSpace(m.Id)||!new[]{"python","powershell","executable"}.Contains(m.Type,StringComparer.OrdinalIgnoreCase)||m.Protocol!="jsonl-stdio-v1") throw new InvalidDataException("Invalid id/type/protocol");
                var entry=Path.GetFullPath(Path.Combine(dir,m.EntryPoint));
                var root=Path.GetFullPath(dir)+Path.DirectorySeparatorChar;
                if(!entry.StartsWith(root,StringComparison.OrdinalIgnoreCase)||entry.StartsWith("\\\\")||!File.Exists(entry)) throw new InvalidDataException("Unsafe or missing entryPoint");
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
                _tools[m.Id]=new ScriptToolDefinition{DirectoryPath=dir,ManifestPath=manifestPath,EntryPointPath=entry,Manifest=m,ManifestHash=hash};
            }
            catch(Exception ex){AppLog.Write(LogLevel.Warning,$"Script tool disabled: {manifestPath}",ex);}
        }
        ToolsChanged?.Invoke(this,EventArgs.Empty);
    }

    public Image GetIcon(ScriptToolDefinition tool)
    {
        try { var p=Path.Combine(tool.DirectoryPath,tool.Manifest.Icon); if(File.Exists(p)) using(var i=Image.FromFile(p)) return new Bitmap(i,new Size(34,34)); } catch{}
        using var bmp=SystemIcons.Application.ToBitmap(); return new Bitmap(bmp,new Size(34,34));
    }

    public async void ShowTool(string id)
    {
        if(!_tools.TryGetValue(id,out var tool)) return;
        if(tool.Manifest.SingleInstance && _sessions.TryGetValue(id,out var existing) && existing.IsRunning){ existing.RequestActivate(); return; }
        if(!EnsureApproved(tool)) return;
        try
        {
            var session=new ScriptToolSession(this,_workspace,tool);
            _sessions[id]=session;
            session.Exited += (_,_)=>{if(_sessions.TryGetValue(id,out var x)&&ReferenceEquals(x,session))_sessions.Remove(id);};
            await session.StartAsync();
        }
        catch(Exception ex){AppLog.Write(LogLevel.Error,$"Tool start failed: {id}",ex); MessageBox.Show(ex.Message,L10n.T("外部ツール起動エラー","Script tool error"),MessageBoxButtons.OK,MessageBoxIcon.Error);}
    }

    private bool EnsureApproved(ScriptToolDefinition tool)
    {
        if(SettingsStore.Current.ScriptToolApprovals.TryGetValue(tool.Manifest.Id,out var hash)&&hash==tool.ManifestHash) return true;
        var caps=string.Join(Environment.NewLine,tool.Manifest.Capabilities.Select(x=>"• "+x));
        var text=$"{tool.Manifest.DisplayName}\n\n{tool.Manifest.DisplayDescription}\n\n{L10n.T("要求する権限:","Requested capabilities:")}\n{caps}\n\n{L10n.T("信頼したツールだけ許可してください。Pythonは通常のユーザー権限で動作し、完全なサンドボックスではありません。","Only allow trusted tools. Scripts run with normal user rights and are not a complete sandbox.")}";
        if(MessageBox.Show(text,L10n.T("外部ツールの許可","Script tool permission"),MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK) return false;
        SettingsStore.Current.ScriptToolApprovals[tool.Manifest.Id]=tool.ManifestHash; SettingsStore.Save(); return true;
    }

    internal string? ResolveRuntime(ScriptToolDefinition tool)
    {
        if(tool.Manifest.Type.Equals("executable",StringComparison.OrdinalIgnoreCase)) return tool.EntryPointPath;
        if(tool.Manifest.Type.Equals("powershell",StringComparison.OrdinalIgnoreCase)) return FindExecutable(["pwsh.exe","powershell.exe"]);
        var configured=SettingsStore.Current.PythonExecutable;
        if(!string.IsNullOrWhiteSpace(configured)&&File.Exists(configured)) return configured;
        var bundled=Path.Combine(AppContext.BaseDirectory,"Tools","python","python.exe"); if(File.Exists(bundled)) return bundled;
        return FindExecutable(["py.exe","python.exe"]);
    }
    private static string? FindExecutable(IEnumerable<string> names)
    {
        foreach(var name in names) try { var p=Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).Select(x=>Path.Combine(x,name)).FirstOrDefault(File.Exists); if(p!=null)return p; } catch{}
        return null;
    }
    internal void RemoveSession(string id,ScriptToolSession session){if(_sessions.TryGetValue(id,out var x)&&ReferenceEquals(x,session))_sessions.Remove(id);}
    public void Dispose(){foreach(var s in _sessions.Values.ToArray())s.Dispose();_sessions.Clear();}
}

internal sealed class ScriptToolSession : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ScriptToolManager _manager; private readonly MainForm _workspace; private readonly ScriptToolDefinition _tool;
    private Process? _process; private readonly SemaphoreSlim _writeGate=new(1,1); private PointerCapture? _capture; private bool _disposed;
    public bool IsRunning => _process is {HasExited:false}; public event EventHandler? Exited;
    public ScriptToolSession(ScriptToolManager manager,MainForm workspace,ScriptToolDefinition tool){_manager=manager;_workspace=workspace;_tool=tool;}
    public async Task StartAsync()
    {
        var runtime=_manager.ResolveRuntime(_tool) ?? throw new FileNotFoundException(_tool.Manifest.Type=="python"?L10n.T("Pythonが見つかりません。設定でPython実行ファイルを指定してください。","Python was not found. Configure Python executable in Settings."):"Runtime not found");
        var args=new List<string>();
        if(_tool.Manifest.Type.Equals("python",StringComparison.OrdinalIgnoreCase)){if(Path.GetFileName(runtime).Equals("py.exe",StringComparison.OrdinalIgnoreCase))args.Add("-3");args.Add(_tool.EntryPointPath);}
        else if(_tool.Manifest.Type.Equals("powershell",StringComparison.OrdinalIgnoreCase)){args.AddRange(["-NoProfile","-ExecutionPolicy","Bypass","-File",_tool.EntryPointPath]);}
        args.AddRange(_tool.Manifest.Arguments);
        var psi=new ProcessStartInfo(runtime){WorkingDirectory=_tool.DirectoryPath,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=!_tool.Manifest.ShowConsole}; foreach(var a in args)psi.ArgumentList.Add(a);
        _process=new Process{StartInfo=psi,EnableRaisingEvents=true}; _process.Exited+=(_,_)=>{_manager.RemoveSession(_tool.Manifest.Id,this);Exited?.Invoke(this,EventArgs.Empty);};
        if(!_process.Start())throw new InvalidOperationException("Process start failed");
        _=ReadStdoutAsync(); _=ReadStderrAsync();
        await SendAsync(new{jsonrpc="2.0",method="host.initialize",@params=new{protocolVersion=1,toolId=_tool.Manifest.Id,sessionId=Guid.NewGuid().ToString("N"),workspaceId=_workspace.WorkspaceId.ToString("N"),language=L10n.Japanese?"ja-JP":"en-US",dpi=_workspace.DeviceDpi}});
    }
    public void RequestActivate()=>_=SendAsync(new{jsonrpc="2.0",method="host.activate",@params=new{}});
    private async Task ReadStdoutAsync(){try{while(!_disposed&&_process is {HasExited:false}){var line=await _process.StandardOutput.ReadLineAsync();if(line==null)break;if(Encoding.UTF8.GetByteCount(line)>1024*1024)throw new InvalidDataException("Protocol message too large");await HandleRequestAsync(line);}}catch(Exception ex){AppLog.Write(LogLevel.Error,$"Tool protocol failed: {_tool.Manifest.Id}",ex);Dispose();}}
    private async Task ReadStderrAsync(){try{while(!_disposed&&_process is {HasExited:false}){var line=await _process.StandardError.ReadLineAsync();if(line==null)break;AppLog.Write(LogLevel.Information,$"Tool stderr [{_tool.Manifest.Id}]: {line[..Math.Min(line.Length,4000)]}");}}catch{}}
    private bool Has(string cap)=>_tool.Manifest.Capabilities.Contains(cap,StringComparer.OrdinalIgnoreCase);
    private async Task HandleRequestAsync(string line)
    {
        JsonNode? n; try{n=JsonNode.Parse(line,new JsonNodeOptions{PropertyNameCaseInsensitive=true},new JsonDocumentOptions{MaxDepth=32});}catch{throw new InvalidDataException("Invalid JSONL");}
        var method=n?["method"]?.GetValue<string>()??""; var id=n?["id"]?.DeepClone(); var p=n?["params"] as JsonObject;
        object? result=null;
        try
        {
            result=await _workspace.InvokeAsync(async()=>await DispatchUiAsync(method,p));
            if(id!=null)await SendAsync(new JsonObject{{"jsonrpc","2.0"},{"id",id},{"result",JsonSerializer.SerializeToNode(result, JsonOptions)}});
        }
        catch(Exception ex){if(id!=null)await SendAsync(new JsonObject{{"jsonrpc","2.0"},{"id",id},{"error",new JsonObject{{"code",-32000},{"message",ex.Message}}}});}
    }
    private async Task<object?> DispatchUiAsync(string method,JsonObject? p)
    {
        switch(method)
        {
            case "workspace.getContext": case "workspace.getActive": Require("workspace.read"); return _workspace.GetScriptWorkspaceContext();
            case "pane.list": Require("pane.read"); return _workspace.GetScriptWorkspaceContext().Panes;
            case "pane.get": case "pane.validate": Require("pane.read"); return ResolvePane(p,true);
            case "pane.resolvePoint": Require("pane.read"); return ResolvePoint(p);
            case "pane.getWindowAtPoint": Require("pane.read"); var pt=ResolvePoint(p); return new{hwnd=Hex(NativeMethods.WindowFromPoint(new NativeMethods.POINT{X=pt.X,Y=pt.Y}))};
            case "pointer.capture": Require("pointer.capture"); return await CaptureAsync(p);
            case "input.click": Require("input.click"); return Click(p);
            case "input.paste": Require("input.paste"); return Paste(p);
            case "input.key": Require("input.key"); return Key(p);
            case "clipboard.setTemporary": Require("clipboard.temporary"); Clipboard.SetText(p?["text"]?.GetValue<string>()??""); return new{success=true};
            case "clipboard.restore": Require("clipboard.temporary"); return new{success=true};
            case "host.closeTool": Dispose(); return new{closed=true};
            case "host.cancel": _capture?.Cancel(); return new{cancelled=true};
            default: throw new InvalidOperationException("Unknown method: "+method);
        }
    }
    private void Require(string cap){if(!Has(cap))throw new UnauthorizedAccessException("Capability denied: "+cap);}
    private ScriptPaneContext ResolvePane(JsonObject? p,bool validate)
    {
        var paneId=p?["paneId"]?.GetValue<string>()??""; var pane=_workspace.GetScriptWorkspaceContext().Panes.FirstOrDefault(x=>x.PaneId==paneId)??throw new InvalidOperationException("Pane not found");
        if(validate&&(!NativeMethods.IsWindow(new IntPtr(Convert.ToInt64(pane.ManagedHwnd[2..],16)))||!pane.Visible))throw new InvalidOperationException("Pane window is unavailable"); return pane;
    }
    private Point ResolvePoint(JsonObject? p){var pane=ResolvePane(p,true);var expectedProcess=p?["processName"]?.GetValue<string>();var expectedClass=p?["windowClass"]?.GetValue<string>();if(!string.IsNullOrWhiteSpace(expectedProcess)&&!string.Equals(expectedProcess,pane.ProcessName,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Pane process changed");if(!string.IsNullOrWhiteSpace(expectedClass)&&!string.Equals(expectedClass,pane.WindowClass,StringComparison.Ordinal))throw new InvalidOperationException("Pane window class changed");var rel=p?["relativePoint"] as JsonObject??throw new InvalidOperationException("relativePoint required");double x=rel["x"]?.GetValue<double>()??-1,y=rel["y"]?.GetValue<double>()??-1;if(x<0||x>1||y<0||y>1)throw new InvalidOperationException("Point outside pane");return new Point(pane.ContentBoundsScreen.Left+(int)Math.Round((pane.ContentBoundsScreen.Width-1)*x),pane.ContentBoundsScreen.Top+(int)Math.Round((pane.ContentBoundsScreen.Height-1)*y));}
    private async Task<object> CaptureAsync(JsonObject? p){var pane=ResolvePane(p,true);_capture?.Dispose();_capture=new PointerCapture(pane,Math.Clamp(p?["timeoutMs"]?.GetValue<int>()??15000,1000,30000));try{return await _capture.CaptureAsync();}finally{_capture.Dispose();_capture=null;}}
    private object Click(JsonObject? p){var pt=ResolvePoint(p);NativeMethods.SetCursorPos(pt.X,pt.Y);var inp=new[]{new NativeMethods.INPUT{type=NativeMethods.INPUT_MOUSE,U=new NativeMethods.InputUnion{mi=new NativeMethods.MOUSEINPUT{dwFlags=NativeMethods.MOUSEEVENTF_LEFTDOWN}}},new NativeMethods.INPUT{type=NativeMethods.INPUT_MOUSE,U=new NativeMethods.InputUnion{mi=new NativeMethods.MOUSEINPUT{dwFlags=NativeMethods.MOUSEEVENTF_LEFTUP}}}};var sent=NativeMethods.SendInput((uint)inp.Length,inp,Marshal.SizeOf<NativeMethods.INPUT>());return new{success=sent==(uint)inp.Length,screenPoint=new{x=pt.X,y=pt.Y}};}
    private object Paste(JsonObject? p){ResolvePane(p,true);var text=p?["text"]?.GetValue<string>()??"";var preserve=p?["preserveClipboard"]?.GetValue<bool>()??true;string? old=null;try{if(preserve&&Clipboard.ContainsText())old=Clipboard.GetText();Clipboard.SetText(text);SendKeyCombo(NativeMethods.VK_CONTROL,(ushort)'V');Thread.Sleep(80);return new{success=true,length=text.Length};}finally{if(preserve&&old!=null)try{Clipboard.SetText(old);}catch{}}}
    private object Key(JsonObject? p){ResolvePane(p,true);var key=(p?["key"]?.GetValue<string>()??"").ToLowerInvariant();var mods=p?["modifiers"]?.AsArray().Select(x=>x?.GetValue<string>()??"").ToArray()??[];if(key=="enter"&&mods.Contains("Ctrl",StringComparer.OrdinalIgnoreCase))SendKeyCombo(NativeMethods.VK_CONTROL,NativeMethods.VK_RETURN);else if(key=="enter")SendSingle(NativeMethods.VK_RETURN);else if(key=="escape")SendSingle(NativeMethods.VK_ESCAPE);else if(key=="tab")SendSingle(NativeMethods.VK_TAB);else throw new InvalidOperationException("Key not allowed");return new{success=true};}
    private static void SendSingle(ushort k){var a=new[]{KeyInput(k,0),KeyInput(k,NativeMethods.KEYEVENTF_KEYUP)};NativeMethods.SendInput(2,a,Marshal.SizeOf<NativeMethods.INPUT>());}
    private static void SendKeyCombo(ushort mod,ushort k){var a=new[]{KeyInput(mod,0),KeyInput(k,0),KeyInput(k,NativeMethods.KEYEVENTF_KEYUP),KeyInput(mod,NativeMethods.KEYEVENTF_KEYUP)};NativeMethods.SendInput(4,a,Marshal.SizeOf<NativeMethods.INPUT>());}
    private static NativeMethods.INPUT KeyInput(ushort k,uint f)=>new(){type=NativeMethods.INPUT_KEYBOARD,U=new NativeMethods.InputUnion{ki=new NativeMethods.KEYBDINPUT{wVk=k,dwFlags=f}}};
    private static string Hex(IntPtr h)=>$"0x{h.ToInt64():X}";
    private async Task SendAsync(object value){if(_process is not {HasExited:false})return;var json=JsonSerializer.Serialize(value, JsonOptions);await _writeGate.WaitAsync();try{await _process.StandardInput.WriteLineAsync(json);await _process.StandardInput.FlushAsync();}finally{_writeGate.Release();}}
    public void Dispose(){if(_disposed)return;_disposed=true;_capture?.Dispose();try{if(_process is {HasExited:false}){_process.StandardInput.WriteLine(JsonSerializer.Serialize(new{jsonrpc="2.0",method="host.shutdown",@params=new{}}, JsonOptions));if(!_process.WaitForExit(1000))_process.Kill(true);}}catch{} _process?.Dispose();_manager.RemoveSession(_tool.Manifest.Id,this);}
}

internal sealed class PointerCapture : IDisposable
{
    private readonly ScriptPaneContext _pane; private readonly int _timeout; private readonly TaskCompletionSource<object> _tcs=new(TaskCreationOptions.RunContinuationsAsynchronously); private NativeMethods.LowLevelMouseProc? _proc; private IntPtr _hook; private CancellationTokenSource? _cts;
    public PointerCapture(ScriptPaneContext pane,int timeout){_pane=pane;_timeout=timeout;}
    public Task<object> CaptureAsync(){_proc=Hook;_hook=NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL,_proc,NativeMethods.GetModuleHandle(null),0);if(_hook==IntPtr.Zero)throw new InvalidOperationException("Mouse hook failed");_cts=new();_=WatchEscapeAsync(_cts.Token);_=Task.Delay(_timeout,_cts.Token).ContinueWith(t=>{if(!t.IsCanceled)_tcs.TrySetResult(new{captured=false,reason="timeout"});Dispose();},TaskScheduler.Default);return _tcs.Task;}
    private async Task WatchEscapeAsync(CancellationToken token){try{while(!token.IsCancellationRequested){if((NativeMethods.GetAsyncKeyState(NativeMethods.VK_ESCAPE)&0x8000)!=0){Cancel();return;}await Task.Delay(50,token);}}catch(OperationCanceledException){}}
    private IntPtr Hook(int code,IntPtr wp,IntPtr lp){if(code>=0&&wp.ToInt32()==NativeMethods.WM_LBUTTONDOWN){var info=Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lp);var pt=new Point(info.pt.X,info.pt.Y);if(_pane.ContentBoundsScreen.Contains(pt)){var hwnd=NativeMethods.WindowFromPoint(info.pt);var paneHwnd=new IntPtr(Convert.ToInt64(_pane.ManagedHwnd[2..],16));var clickedRoot=NativeMethods.GetAncestor(hwnd,NativeMethods.GA_ROOT);var paneRoot=NativeMethods.GetAncestor(paneHwnd,NativeMethods.GA_ROOT);if(clickedRoot!=paneRoot)return NativeMethods.CallNextHookEx(_hook,code,wp,lp);var relX=(pt.X-_pane.ContentBoundsScreen.Left)/(double)Math.Max(1,_pane.ContentBoundsScreen.Width);var relY=(pt.Y-_pane.ContentBoundsScreen.Top)/(double)Math.Max(1,_pane.ContentBoundsScreen.Height);_tcs.TrySetResult(new{captured=true,screenPoint=new{x=pt.X,y=pt.Y},relativePoint=new{x=relX,y=relY},windowHwnd=$"0x{hwnd.ToInt64():X}",processName=_pane.ProcessName,windowClass=NativeMethods.WindowClassName(hwnd),windowTitle=NativeMethods.WindowTitle(hwnd)});Dispose();}}return NativeMethods.CallNextHookEx(_hook,code,wp,lp);}
    public void Cancel(){_tcs.TrySetResult(new{captured=false,reason="cancelled"});Dispose();}
    public void Dispose(){_cts?.Cancel();if(_hook!=IntPtr.Zero){NativeMethods.UnhookWindowsHookEx(_hook);_hook=IntPtr.Zero;}}
}

internal static class ControlInvokeExtensions
{
    public static Task<T> InvokeAsync<T>(this Control c,Func<Task<T>> action){var tcs=new TaskCompletionSource<T>();c.BeginInvoke(async()=>{try{tcs.SetResult(await action());}catch(Exception ex){tcs.SetException(ex);}});return tcs.Task;}
}
