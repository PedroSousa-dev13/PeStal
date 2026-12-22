using Avalonia;

namespace PeStalUI;

internal static class Program
{
    // The audio engine (AudioIOSharp) and the Avalonia UI both want the main thread to be theirs; the device
    // runs on its own threads, so the UI thread stays free for the interface.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}