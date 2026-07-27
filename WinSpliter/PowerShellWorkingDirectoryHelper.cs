using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WinSpliter;

/// <summary>
/// Reads the current directory stored in a PowerShell process' RTL_USER_PROCESS_PARAMETERS.
/// For Windows Terminal windows, searches descendant pwsh/powershell processes.
/// This is a finite, save-time operation and does not install hooks or timers.
/// </summary>
internal static class PowerShellWorkingDirectoryHelper
{
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        out ProcessBasicInformation processInformation,
        int processInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(
        IntPtr processHandle,
        IntPtr baseAddress,
        byte[] buffer,
        int size,
        out IntPtr bytesRead);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    public static string TryGetForWindow(IntPtr hwnd, string fallback, out string reason)
    {
        reason = "Unavailable";
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return ValidFallback(fallback, ref reason);

        NativeMethods.GetWindowThreadProcessId(hwnd, out var rawPid);
        if (rawPid == 0)
            return ValidFallback(fallback, ref reason);

        var rootPid = unchecked((int)rawPid);
        string rootName;
        try
        {
            using var root = Process.GetProcessById(rootPid);
            rootName = root.ProcessName;
        }
        catch
        {
            return ValidFallback(fallback, ref reason);
        }

        // PowerShell Set-Location changes the runspace location but does not reliably update
        // RTL_USER_PROCESS_PARAMETERS.CurrentDirectory. Ask the live shell for Get-Location
        // first; the process-memory path remains a fallback for hosts that reject input.
        if ((IsShellProcess(rootName) || IsTerminalProcess(rootName)) &&
            TryCaptureRunspaceLocation(hwnd, out var runspaceDirectory, out var captureReason))
        {
            reason = captureReason;
            return runspaceDirectory;
        }

        if (IsShellProcess(rootName) && TryReadCurrentDirectory(rootPid, out var direct))
        {
            reason = $"DirectProcessCurrentDirectoryFallback:{rootName}:{rootPid}";
            return direct;
        }

        if (IsTerminalProcess(rootName))
        {
            foreach (var candidate in FindPowerShellDescendants(rootPid))
            {
                if (TryReadCurrentDirectory(candidate.Pid, out var directory))
                {
                    reason = $"TerminalDescendant:{candidate.Name}:{candidate.Pid}";
                    return directory;
                }
            }
        }

        // Some console hosts expose the shell as the parent rather than a descendant.
        var parentPid = TryGetParentProcessId(rootPid);
        if (parentPid > 0)
        {
            try
            {
                using var parent = Process.GetProcessById(parentPid);
                if (IsShellProcess(parent.ProcessName) && TryReadCurrentDirectory(parentPid, out var parentDirectory))
                {
                    reason = $"ParentProcess:{parent.ProcessName}:{parentPid}";
                    return parentDirectory;
                }
            }
            catch { }
        }

        return ValidFallback(fallback, ref reason);
    }

    private static bool TryCaptureRunspaceLocation(IntPtr hwnd, out string directory, out string reason)
    {
        directory = string.Empty;
        reason = "InputCaptureUnavailable";
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
            return false;

        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero)
            root = hwnd;

        var captureDirectory = Path.Combine(
            Path.GetTempPath(),
            "WinSpliter",
            "PowerShellCwd");
        Directory.CreateDirectory(captureDirectory);
        var captureFile = Path.Combine(captureDirectory, $"cwd_{Environment.ProcessId}_{Guid.NewGuid():N}.txt");
        var escapedFile = captureFile.Replace("'", "''");
        var command =
            "$__ws_p=(Get-Location).ProviderPath;" +
            $"[IO.File]::WriteAllText('{escapedFile}',$__ws_p,[Text.UTF8Encoding]::new($false));" +
            "Remove-Variable __ws_p -ErrorAction SilentlyContinue";

        var previousForeground = NativeMethods.GetForegroundWindow();
        string? previousClipboardText = null;
        var clipboardHadText = false;
        try
        {
            try
            {
                clipboardHadText = Clipboard.ContainsText();
                if (clipboardHadText)
                    previousClipboardText = Clipboard.GetText();
                Clipboard.SetText(command);
            }
            catch (Exception ex)
            {
                reason = $"ClipboardPrepareFailed:{ex.GetType().Name}";
                return false;
            }

            if (!NativeMethods.SetForegroundWindow(root))
            {
                reason = "TemporaryForegroundFailed";
                return false;
            }

            // This save-time keystroke is intentional: the user accepted the small chance
            // of interrupting live input in exchange for accurately capturing Get-Location.
            SendKeys.SendWait("^v");
            SendKeys.SendWait("{ENTER}");

            for (var attempt = 0; attempt < 20; attempt++)
            {
                Thread.Sleep(50);
                if (!File.Exists(captureFile))
                    continue;

                string value;
                try { value = File.ReadAllText(captureFile).Trim(); }
                catch { continue; }

                if (Directory.Exists(value))
                {
                    directory = Path.GetFullPath(value);
                    reason = $"RunspaceGetLocation:attempt={attempt + 1}";
                    return true;
                }
            }

            reason = "RunspaceCaptureTimedOut";
            return false;
        }
        catch (Exception ex)
        {
            reason = $"RunspaceCaptureException:{ex.GetType().Name}";
            return false;
        }
        finally
        {
            try
            {
                if (previousForeground != IntPtr.Zero && NativeMethods.IsWindow(previousForeground))
                    NativeMethods.SetForegroundWindow(previousForeground);
            }
            catch { }

            try
            {
                if (clipboardHadText)
                    Clipboard.SetText(previousClipboardText ?? string.Empty);
                else
                    Clipboard.Clear();
            }
            catch { }

            try { if (File.Exists(captureFile)) File.Delete(captureFile); } catch { }
        }
    }

    private static string ValidFallback(string fallback, ref string reason)
    {
        if (Directory.Exists(fallback))
        {
            reason = "RetainedFallback";
            return Path.GetFullPath(fallback);
        }
        return string.Empty;
    }

    private static bool IsShellProcess(string processName) =>
        processName.Equals("pwsh", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("powershell", StringComparison.OrdinalIgnoreCase);

    private static bool IsTerminalProcess(string processName) =>
        processName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("wt", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("OpenConsole", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("conhost", StringComparison.OrdinalIgnoreCase);

    private sealed record ProcessCandidate(int Pid, string Name, DateTime StartTime);

    private static IEnumerable<ProcessCandidate> FindPowerShellDescendants(int rootPid)
    {
        var all = new List<(int Pid, int ParentPid, string Name, DateTime StartTime)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var parent = TryGetParentProcessId(process.Id);
                    var started = process.StartTime;
                    all.Add((process.Id, parent, process.ProcessName, started));
                }
                catch { }
            }
        }

        var descendants = new HashSet<int> { rootPid };
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var item in all)
            {
                if (!descendants.Contains(item.Pid) && descendants.Contains(item.ParentPid))
                {
                    descendants.Add(item.Pid);
                    changed = true;
                }
            }
        }

        return all
            .Where(item => item.Pid != rootPid && descendants.Contains(item.Pid) && IsShellProcess(item.Name))
            .OrderByDescending(item => item.StartTime)
            .Select(item => new ProcessCandidate(item.Pid, item.Name, item.StartTime))
            .ToArray();
    }

    private static int TryGetParentProcessId(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
            return 0;
        try
        {
            var status = NtQueryInformationProcess(
                handle, 0, out var info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
            return status == 0 ? unchecked((int)info.InheritedFromUniqueProcessId.ToInt64()) : 0;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool TryReadCurrentDirectory(int processId, out string directory)
    {
        directory = string.Empty;
        if (!Environment.Is64BitProcess)
            return false;

        var handle = OpenProcess(
            PROCESS_QUERY_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ,
            false,
            unchecked((uint)processId));
        if (handle == IntPtr.Zero)
            return false;

        try
        {
            var status = NtQueryInformationProcess(
                handle, 0, out var info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
            if (status != 0 || info.PebBaseAddress == IntPtr.Zero)
                return false;

            // WinSpliter publishes as win-x64. x64 PEB.ProcessParameters is at 0x20.
            if (!TryReadIntPtr(handle, IntPtr.Add(info.PebBaseAddress, 0x20), out var processParameters) ||
                processParameters == IntPtr.Zero)
                return false;

            // x64 RTL_USER_PROCESS_PARAMETERS.CurrentDirectory.DosPath is a UNICODE_STRING at 0x38.
            var unicode = new byte[16];
            if (!ReadExact(handle, IntPtr.Add(processParameters, 0x38), unicode))
                return false;

            var lengthBytes = BitConverter.ToUInt16(unicode, 0);
            var bufferAddress = new IntPtr(BitConverter.ToInt64(unicode, 8));
            if (lengthBytes == 0 || lengthBytes > 32766 || bufferAddress == IntPtr.Zero)
                return false;

            var textBytes = new byte[lengthBytes];
            if (!ReadExact(handle, bufferAddress, textBytes))
                return false;

            var value = System.Text.Encoding.Unicode.GetString(textBytes).TrimEnd('\0').Trim();
            if (!Directory.Exists(value))
                return false;

            directory = Path.GetFullPath(value);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool TryReadIntPtr(IntPtr processHandle, IntPtr address, out IntPtr value)
    {
        value = IntPtr.Zero;
        var buffer = new byte[IntPtr.Size];
        if (!ReadExact(processHandle, address, buffer))
            return false;
        value = IntPtr.Size == 8
            ? new IntPtr(BitConverter.ToInt64(buffer, 0))
            : new IntPtr(BitConverter.ToInt32(buffer, 0));
        return true;
    }

    private static bool ReadExact(IntPtr processHandle, IntPtr address, byte[] buffer)
    {
        return ReadProcessMemory(processHandle, address, buffer, buffer.Length, out var read) &&
               read.ToInt64() == buffer.Length;
    }
}
