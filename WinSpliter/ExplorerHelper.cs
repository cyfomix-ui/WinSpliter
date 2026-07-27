using System.Runtime.InteropServices;

namespace WinSpliter;

internal static class ExplorerHelper
{
    private sealed record ShellWindowMatch(
        object Window,
        IntPtr ShellHwnd,
        IntPtr ShellRoot,
        int Score,
        string Reason,
        string Title,
        Rectangle Bounds);

    public static string TryGetFolderPath(IntPtr hwnd)
        => TryGetFolderPath(hwnd, attempts: 1, delayMilliseconds: 0);

    public static string TryGetFolderPath(IntPtr hwnd, int attempts, int delayMilliseconds)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return string.Empty;

        attempts = Math.Clamp(attempts, 1, 10);
        delayMilliseconds = Math.Clamp(delayMilliseconds, 0, 250);

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var path = TryGetFolderPathOnce(hwnd, out var diagnostic);
            if (!string.IsNullOrWhiteSpace(path))
            {
                AppLog.Write(LogLevel.Information,
                    $"Explorer path resolved: hwnd=0x{hwnd.ToInt64():X}, attempt={attempt}, path={path}, {diagnostic}");
                return path;
            }

            if (attempt == attempts)
            {
                AppLog.Write(LogLevel.Warning,
                    $"Explorer path unresolved: hwnd=0x{hwnd.ToInt64():X}, attempts={attempts}, {diagnostic}");
            }

            if (attempt < attempts && delayMilliseconds > 0)
                Thread.Sleep(delayMilliseconds);
        }

        return string.Empty;
    }

    private static string TryGetFolderPathOnce(IntPtr hwnd, out string diagnostic)
    {
        diagnostic = "reason=NoShellMatch";
        object? shell = null;
        object? windowsObject = null;
        var requestedRoot = GetRoot(hwnd);
        NativeMethods.GetWindowThreadProcessId(hwnd, out var requestedPid);
        NativeMethods.GetWindowRect(hwnd, out var requestedNativeRect);
        var requestedRect = ToRectangle(requestedNativeRect);
        var requestedTitle = NativeMethods.WindowTitle(hwnd);
        var matches = new List<ShellWindowMatch>();

        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
            {
                diagnostic = "reason=ShellApplicationUnavailable";
                return string.Empty;
            }

            shell = Activator.CreateInstance(type);
            dynamic windows = ((dynamic)shell!).Windows();
            windowsObject = windows;
            for (int i = 0; i < windows.Count; i++)
            {
                object? winObject = null;
                try
                {
                    winObject = windows.Item(i);
                    if (winObject is null) continue;
                    dynamic win = winObject;
                    var shellHwnd = new IntPtr(Convert.ToInt64(win.HWND));
                    if (shellHwnd == IntPtr.Zero || !NativeMethods.IsWindow(shellHwnd))
                        continue;

                    var shellRoot = GetRoot(shellHwnd);
                    NativeMethods.GetWindowThreadProcessId(shellHwnd, out var shellPid);
                    NativeMethods.GetWindowRect(shellHwnd, out var shellNativeRect);
                    var shellRect = ToRectangle(shellNativeRect);
                    var shellTitle = NativeMethods.WindowTitle(shellHwnd);

                    var score = 0;
                    var reason = "None";
                    if (shellHwnd == hwnd)
                    {
                        score = 1000;
                        reason = "ExactHwnd";
                    }
                    else if (shellRoot == requestedRoot)
                    {
                        score = 950;
                        reason = "RootHwnd";
                    }
                    else if (shellPid != 0 && shellPid == requestedPid && RectanglesNearlyEqual(shellRect, requestedRect, 8))
                    {
                        score = 800;
                        reason = "PidAndBounds";
                    }
                    else if (shellPid != 0 && shellPid == requestedPid && IntersectionRatio(shellRect, requestedRect) >= 0.90)
                    {
                        score = 760;
                        reason = "PidAndIntersection";
                    }
                    else if (shellPid != 0 && shellPid == requestedPid &&
                             !string.IsNullOrWhiteSpace(requestedTitle) &&
                             string.Equals(shellTitle, requestedTitle, StringComparison.OrdinalIgnoreCase))
                    {
                        score = 650;
                        reason = "PidAndTitle";
                    }

                    if (score <= 0)
                        continue;

                    matches.Add(new ShellWindowMatch(winObject, shellHwnd, shellRoot, score, reason, shellTitle, shellRect));
                    winObject = null; // ownership transferred to matches
                }
                catch { }
                finally
                {
                    ReleaseCom(winObject);
                }
            }

            foreach (var match in matches.OrderByDescending(m => m.Score))
            {
                var path = TryReadPath(match.Window);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    diagnostic =
                        $"reason={match.Reason}, score={match.Score}, shellHwnd=0x{match.ShellHwnd.ToInt64():X}, " +
                        $"requestedRoot=0x{requestedRoot.ToInt64():X}, shellRoot=0x{match.ShellRoot.ToInt64():X}, " +
                        $"requestedPid={requestedPid}, requestedRect={requestedRect}, shellRect={match.Bounds}, shellTitle={match.Title}";
                    return path;
                }
            }

            diagnostic =
                $"reason=MatchedShellWithoutFilePath, matchCount={matches.Count}, requestedRoot=0x{requestedRoot.ToInt64():X}, " +
                $"requestedPid={requestedPid}, requestedRect={requestedRect}, requestedTitle={requestedTitle}";
        }
        catch (Exception ex)
        {
            diagnostic = $"reason=Exception, type={ex.GetType().Name}, message={ex.Message}";
        }
        finally
        {
            foreach (var match in matches)
                ReleaseCom(match.Window);
            ReleaseCom(windowsObject);
            ReleaseCom(shell);
        }

        return string.Empty;
    }

    private static string TryReadPath(object window)
    {
        dynamic win = window;
        try
        {
            string url = Convert.ToString(win.LocationURL) ?? string.Empty;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                var path = NormalizeExistingFolder(Uri.UnescapeDataString(uri.LocalPath));
                if (!string.IsNullOrWhiteSpace(path))
                    return path;
            }
        }
        catch { }

        object? document = null;
        object? folder = null;
        object? self = null;
        try
        {
            document = win.Document;
            dynamic dynamicDocument = document;
            folder = dynamicDocument.Folder;
            dynamic dynamicFolder = folder;
            self = dynamicFolder.Self;
            dynamic dynamicSelf = self;
            var path = NormalizeExistingFolder(Convert.ToString(dynamicSelf.Path));
            if (!string.IsNullOrWhiteSpace(path))
                return path;
        }
        catch { }
        finally
        {
            ReleaseCom(self);
            ReleaseCom(folder);
            ReleaseCom(document);
        }

        return string.Empty;
    }

    public static bool TryNavigateToFolder(IntPtr hwnd, string folderPath)
    {
        if (hwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return false;

        object? shell = null;
        object? windowsObject = null;
        var requestedRoot = GetRoot(hwnd);
        NativeMethods.GetWindowThreadProcessId(hwnd, out var requestedPid);
        NativeMethods.GetWindowRect(hwnd, out var requestedNativeRect);
        var requestedRect = ToRectangle(requestedNativeRect);

        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return false;
            shell = Activator.CreateInstance(type);
            dynamic windows = ((dynamic)shell!).Windows();
            windowsObject = windows;

            object? bestWindow = null;
            var bestScore = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                object? winObject = null;
                try
                {
                    winObject = windows.Item(i);
                    if (winObject is null) continue;
                    dynamic win = winObject;
                    var shellHwnd = new IntPtr(Convert.ToInt64(win.HWND));
                    var shellRoot = GetRoot(shellHwnd);
                    NativeMethods.GetWindowThreadProcessId(shellHwnd, out var shellPid);
                    NativeMethods.GetWindowRect(shellHwnd, out var shellNativeRect);
                    var shellRect = ToRectangle(shellNativeRect);

                    var score = shellHwnd == hwnd ? 1000 :
                        shellRoot == requestedRoot ? 950 :
                        shellPid == requestedPid && RectanglesNearlyEqual(shellRect, requestedRect, 8) ? 800 :
                        shellPid == requestedPid && IntersectionRatio(shellRect, requestedRect) >= 0.90 ? 760 : 0;
                    if (score <= bestScore) continue;
                    ReleaseCom(bestWindow);
                    bestWindow = winObject;
                    winObject = null;
                    bestScore = score;
                }
                catch { }
                finally { ReleaseCom(winObject); }
            }

            if (bestWindow is null) return false;
            try
            {
                dynamic best = bestWindow;
                best.Navigate2(NormalizeFolderPath(folderPath));
                AppLog.Write(LogLevel.Information,
                    $"Explorer navigate dispatched: hwnd=0x{hwnd.ToInt64():X}, score={bestScore}, path={folderPath}");
                return true;
            }
            finally { ReleaseCom(bestWindow); }
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning,
                $"Explorer navigate failed: hwnd=0x{hwnd.ToInt64():X}, path={folderPath}, error={ex.Message}");
        }
        finally
        {
            ReleaseCom(windowsObject);
            ReleaseCom(shell);
        }
        return false;
    }

    public static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        try
        {
            return string.Equals(NormalizeFolderPath(left), NormalizeFolderPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static IntPtr GetRoot(IntPtr hwnd)
    {
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        return root == IntPtr.Zero ? hwnd : root;
    }

    private static Rectangle ToRectangle(NativeMethods.RECT rect) =>
        Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);

    private static bool RectanglesNearlyEqual(Rectangle left, Rectangle right, int tolerance) =>
        Math.Abs(left.Left - right.Left) <= tolerance &&
        Math.Abs(left.Top - right.Top) <= tolerance &&
        Math.Abs(left.Right - right.Right) <= tolerance &&
        Math.Abs(left.Bottom - right.Bottom) <= tolerance;

    private static double IntersectionRatio(Rectangle left, Rectangle right)
    {
        if (left.Width <= 0 || left.Height <= 0 || right.Width <= 0 || right.Height <= 0)
            return 0;
        var intersection = Rectangle.Intersect(left, right);
        if (intersection.Width <= 0 || intersection.Height <= 0)
            return 0;
        var smallerArea = Math.Min((long)left.Width * left.Height, (long)right.Width * right.Height);
        return smallerArea <= 0 ? 0 : (double)((long)intersection.Width * intersection.Height) / smallerArea;
    }

    private static string NormalizeExistingFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        if (path.StartsWith("::", StringComparison.Ordinal) ||
            path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        try
        {
            var normalized = NormalizeFolderPath(path);
            return Directory.Exists(normalized) ? normalized : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string NormalizeFolderPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
            ? full
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static void ReleaseCom(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            try { Marshal.ReleaseComObject(value); }
            catch { }
        }
    }
}
