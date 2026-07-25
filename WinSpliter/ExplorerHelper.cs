using System.Runtime.InteropServices;

namespace WinSpliter;

internal static class ExplorerHelper
{
    public static string TryGetFolderPath(IntPtr hwnd)
    {
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return string.Empty;
            shell = Activator.CreateInstance(type);
            dynamic windows = ((dynamic)shell!).Windows();
            for (int i = 0; i < windows.Count; i++)
            {
                dynamic win = windows.Item(i);
                try
                {
                    if ((long)win.HWND != hwnd.ToInt64()) continue;
                    string url = (string)win.LocationURL;
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
                        return uri.LocalPath;
                }
                finally { if (Marshal.IsComObject(win)) Marshal.ReleaseComObject(win); }
            }
        }
        catch { }
        finally { if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell); }
        return string.Empty;
    }
}
