using System.Globalization;
using System.Text.Json;

namespace WinSpliter;

internal enum LogLevel { Off=0, Error=1, Warning=2, Information=3, Debug=4, Trace=5 }
internal sealed class AppSettings
{
    public LogLevel LogLevel { get; set; } = LogLevel.Information;
    public string Language { get; set; } = "Auto";
    public bool StartHidden { get; set; } = false;
    public bool ShowSplash { get; set; } = true;
    public int SplashMilliseconds { get; set; } = 1200;
    public bool RestoreLastGeometry { get; set; } = true;
    public string? LastGeometry { get; set; }
    public string? DefaultWorkspaceFile { get; set; }
    public int MaxWorkspaceWindows { get; set; } = 4;
    public int NewWindowWidth { get; set; } = 2550;
    public int NewWindowHeight { get; set; } = 1440;
    public int InitialPaneColumns { get; set; } = 2;
    public int InitialPaneRows { get; set; } = 2;
    public bool EnableOwnerBinding { get; set; } = true;
    public string PythonExecutable { get; set; } = "";
    public Dictionary<string, string> ScriptToolApprovals { get; set; } = new();
}
internal static class AppPaths
{
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinSpliter");
    public static readonly string Geometries=Path.Combine(Root,"Geometries");
    public static readonly string Logs=Path.Combine(Root,"Logs");
    public static readonly string Sessions=Path.Combine(Root,"Sessions");
    public static readonly string SessionManifest=Path.Combine(Sessions,"session.json");
    public static readonly string Settings=Path.Combine(Root,"settings.json");
    public static readonly string LastSession=Path.Combine(Geometries,"LastSession.winsplit");
    public static readonly string DefaultWorkspace=Path.Combine(Geometries,"DefaultWorkspace.winsplit");
    public static void Ensure(){Directory.CreateDirectory(Root);Directory.CreateDirectory(Geometries);Directory.CreateDirectory(Logs);Directory.CreateDirectory(Sessions);}
}
internal static class SettingsStore
{
    public static AppSettings Current {get;private set;}=new();
    public static void Load()
    {
        AppPaths.Ensure();
        try
        {
            if (File.Exists(AppPaths.Settings))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings)) ?? new();
        }
        catch { Current = new(); }

        Current.MaxWorkspaceWindows = Math.Clamp(Current.MaxWorkspaceWindows, 1, 8);
        Current.NewWindowWidth = Math.Clamp(Current.NewWindowWidth, 700, 7680);
        Current.NewWindowHeight = Math.Clamp(Current.NewWindowHeight, 450, 4320);
        Current.InitialPaneColumns = Math.Clamp(Current.InitialPaneColumns, 1, 8);
        Current.InitialPaneRows = Math.Clamp(Current.InitialPaneRows, 1, 8);
        if (Current.InitialPaneColumns * Current.InitialPaneRows > 8)
        {
            // Old settings have no pane-grid keys and deserialize to the 2x2 defaults.
            // Invalid future/manual values are reduced without preventing startup.
            Current.InitialPaneRows = Math.Max(1, 8 / Current.InitialPaneColumns);
        }
        Current.ScriptToolApprovals ??= new();
        L10n.Configure(Current.Language);
    }
    public static void Save(){AppPaths.Ensure();File.WriteAllText(AppPaths.Settings,JsonSerializer.Serialize(Current,new JsonSerializerOptions{WriteIndented=true}));}
}
internal static class AppLog
{
    static readonly object Gate=new();
    public static void Write(LogLevel level,string message,Exception? ex=null,[System.Runtime.CompilerServices.CallerMemberName]string member="",[System.Runtime.CompilerServices.CallerFilePath]string file="",[System.Runtime.CompilerServices.CallerLineNumber]int line=0)
    {
        if(level==LogLevel.Off || level>SettingsStore.Current.LogLevel)return;
        try{lock(Gate){AppPaths.Ensure();var path=Path.Combine(AppPaths.Logs,$"WinSpliter_{DateTime.Now:yyyyMMdd}.log");var head=$"{DateTime.Now:yy/MM/dd HH:mm:ss} [{level}] {Path.GetFileName(file)}:{line} {member} - ";File.AppendAllText(path,head+message+(ex is null?"":Environment.NewLine+ex)+Environment.NewLine);}}catch{}
    }
}
internal static class L10n
{
    public static bool Japanese {get;private set;}=true;
    public static void Configure(string language){Japanese=language.Equals("Japanese",StringComparison.OrdinalIgnoreCase)||(language.Equals("Auto",StringComparison.OrdinalIgnoreCase)&&CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ja",StringComparison.OrdinalIgnoreCase));}
    public static string T(string ja,string en)=>Japanese?ja:en;
}
internal static class GeometryUtil
{
    private const int MinimizedSentinelThreshold = -30000;

    public static bool IsMinimizedSentinel(Rectangle bounds)
    {
        return bounds.Left <= MinimizedSentinelThreshold ||
               bounds.Top <= MinimizedSentinelThreshold ||
               bounds.Right <= MinimizedSentinelThreshold ||
               bounds.Bottom <= MinimizedSentinelThreshold;
    }

    public static bool IsValidStoredBounds(Rectangle bounds, Size minimum)
    {
        if (IsMinimizedSentinel(bounds))
            return false;
        if (bounds.Width < minimum.Width || bounds.Height < minimum.Height)
            return false;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        var virtualScreen = SystemInformation.VirtualScreen;
        var expanded = Rectangle.Inflate(virtualScreen, Math.Max(virtualScreen.Width, 1920),
            Math.Max(virtualScreen.Height, 1080));
        return expanded.IntersectsWith(bounds);
    }

    public static Rectangle CreateFallbackBounds(Size minimum)
    {
        var screen = Screen.FromPoint(Cursor.Position);
        var area = screen.WorkingArea;

        // First preference is the configured new-window size. Only if it cannot be
        // represented on this monitor do we fall back to a large (85%) work area.
        var configuredWidth = SettingsStore.Current.NewWindowWidth;
        var configuredHeight = SettingsStore.Current.NewWindowHeight;
        var width = configuredWidth >= minimum.Width && configuredWidth <= area.Width
            ? configuredWidth
            : Math.Max(minimum.Width, (int)Math.Round(area.Width * 0.85));
        var height = configuredHeight >= minimum.Height && configuredHeight <= area.Height
            ? configuredHeight
            : Math.Max(minimum.Height, (int)Math.Round(area.Height * 0.85));
        width = Math.Min(area.Width, width);
        height = Math.Min(area.Height, height);
        return new Rectangle(
            area.Left + Math.Max(0, (area.Width - width) / 2),
            area.Top + Math.Max(0, (area.Height - height) / 2),
            width, height);
    }

    public static Rectangle NormalizeForRestore(Rectangle saved, Size minimum,
        out bool usedFallback, out string reason)
    {
        if (!IsValidStoredBounds(saved, minimum))
        {
            usedFallback = true;
            var reasons = new List<string>();
            if (IsMinimizedSentinel(saved)) reasons.Add("MinimizedSentinel");
            if (saved.Width < minimum.Width || saved.Height < minimum.Height) reasons.Add("TooSmall");
            if (saved.Width <= 0 || saved.Height <= 0) reasons.Add("NonPositiveSize");
            if (!Rectangle.Inflate(SystemInformation.VirtualScreen,
                    Math.Max(SystemInformation.VirtualScreen.Width, 1920),
                    Math.Max(SystemInformation.VirtualScreen.Height, 1080)).IntersectsWith(saved))
                reasons.Add("OutsideVirtualScreen");
            reason = reasons.Count == 0 ? "InvalidRestoreBounds" : string.Join("And", reasons);
            return CreateFallbackBounds(minimum);
        }

        usedFallback = false;
        reason = "ValidSavedBounds";
        return Normalize(saved, minimum);
    }

    public static Rectangle Normalize(Rectangle saved, Size minimum)
    {
        var screens = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
        if (screens.Length == 0)
            return CreateFallbackBounds(minimum);
        var union = screens.Aggregate(Rectangle.Union);
        int w = Math.Clamp(saved.Width, minimum.Width, Math.Max(minimum.Width, union.Width));
        int h = Math.Clamp(saved.Height, minimum.Height, Math.Max(minimum.Height, union.Height));
        var r = new Rectangle(saved.X, saved.Y, w, h);
        bool visible = screens.Any(screen =>
            Rectangle.Intersect(screen, new Rectangle(r.X, r.Y, Math.Min(r.Width, 320), Math.Min(r.Height, 80))).Width >= 80);
        if (!visible)
        {
            var target = Screen.FromPoint(Cursor.Position).WorkingArea;
            r.Location = new Point(
                target.Left + Math.Max(0, (target.Width - r.Width) / 2),
                target.Top + Math.Max(0, (target.Height - r.Height) / 2));
        }
        return r;
    }
}



internal static class AppResources
{
    public static Stream? Open(string logicalName) =>
        typeof(AppResources).Assembly.GetManifestResourceStream(logicalName);

    public static Image? LoadImage(string logicalName)
    {
        try
        {
            using var stream = Open(logicalName);
            if (stream is null) return null;
            using var source = Image.FromStream(stream);
            return new Bitmap(source);
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning, $"Embedded image load failed: {logicalName}", ex);
            return null;
        }
    }

    public static Icon LoadApplicationIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null) return icon;
            }
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning, "Application icon extraction failed", ex);
        }
        return (Icon)SystemIcons.Application.Clone();
    }
}
