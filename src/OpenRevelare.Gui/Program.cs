using Avalonia;

namespace OpenRevelare.Gui;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // macOS .ips reports lose managed method names. Keep only the most recent
        // exception type and stack, without photo paths, messages or source filenames.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is not Exception exception) return;
            try
            {
                var error = exception.GetBaseException();
                Directory.CreateDirectory(Services.Settings.DataDir);
                File.WriteAllText(Path.Combine(Services.Settings.DataDir, "last-crash.txt"),
                    $"{DateTimeOffset.Now:O} {error.GetType().FullName}\n{new System.Diagnostics.StackTrace(error, false)}");
            }
            catch { /* Diagnostics must never mask the original failure. */ }
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
