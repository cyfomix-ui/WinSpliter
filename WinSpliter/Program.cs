using System.Diagnostics;

namespace WinSpliter;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\cyfomix-ui.WinSpliter.SingleInstance";

    [STAThread]
    private static void Main()
    {
        LogRuntimeIdentity();

        // WinSpliter is a tray-resident application. A second process would create
        // a duplicate tray icon and could compete for the same managed windows.
        // Keep the mutex alive for the complete lifetime of the message loop.
        using var singleInstanceMutex = new Mutex(
            initiallyOwned: true,
            name: SingleInstanceMutexName,
            createdNew: out var isFirstInstance);

        if (!isFirstInstance)
        {
            // Requested behavior: suppress duplicate startup without activating,
            // notifying, or changing the already-running instance.
            return;
        }

        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                AppLog.Write(LogLevel.Error,
                    $"Application.ThreadException: type={e.Exception.GetType().FullName}, " +
                    $"message={e.Exception.Message}, stackTrace={e.Exception.StackTrace}");
                HandleFatal("UI thread exception", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                HandleFatal("Unhandled application exception", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));

            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApplicationContext());
        }
        catch (Exception ex)
        {
            HandleFatal("Startup failed", ex);
        }
        finally
        {
            try
            {
                singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was no longer owned; process shutdown can continue.
            }
        }
    }

    private static void LogRuntimeIdentity()
    {
        try
        {
            var assembly = typeof(Program).Assembly;
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            var info = File.Exists(exe) ? new FileInfo(exe) : null;
            var productVersion = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion ?? assembly.GetName().Version?.ToString() ?? "unknown";
            var fileVersion = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : "unknown";
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            AppLog.Write(LogLevel.Information,
                $"Runtime identity: productVersion={productVersion}, fileVersion={fileVersion}, " +
                $"assemblyVersion={assembly.GetName().Version}, exe={exe}, baseDirectory={AppContext.BaseDirectory}, " +
                $"lastWrite={info?.LastWriteTime:O}, size={info?.Length ?? 0}, mainFormVersion=v1.03, " +
                $"configuration={configuration}, pid={Environment.ProcessId}");
        }
        catch (Exception ex)
        {
            try { AppLog.Write(LogLevel.Error, "Runtime identity logging failed", ex); } catch { }
        }
    }

    private static void HandleFatal(string message, Exception ex)
    {
        try
        {
            AppPaths.Ensure();
            AppLog.Write(LogLevel.Error, message, ex);
            File.AppendAllText(Path.Combine(AppPaths.Logs, "StartupError.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }

        try
        {
            MessageBox.Show($"{message}\n\n{ex.Message}\n\nLog: {Path.Combine(AppPaths.Logs, "StartupError.log")}",
                "WinSpliter", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { }
    }
}
