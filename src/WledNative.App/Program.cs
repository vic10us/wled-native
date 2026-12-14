using Avalonia;
using Velopack;

namespace WledNative.App;

internal sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: handles installer/updater hooks (install, update, uninstall) and exits when needed.
        VelopackApp.Build().Run();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Services.ErrorLog.Write("Unhandled", ex); };
        TaskScheduler.UnobservedTaskException += (_, e) => Services.ErrorLog.Write("Unobserved task", e.Exception);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
