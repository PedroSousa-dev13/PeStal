using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PeStalUI.Services;
using PeStalUI.Views;

namespace PeStalUI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // A5: paint the shell immediately, then build the engine off the UI thread. The old path created
            // EngineService before the window existed, so the desktop sat blank for >9 s on first launch.
            SplashWindow splash = new();
            desktop.MainWindow = splash;
            splash.Show();

            _ = Task.Run(() => new EngineService()).ContinueWith(task =>
            {
                if (task.IsFaulted)
                {
                    splash.SetState("Engine failed to start — " + task.Exception?.GetBaseException().Message);
                    Console.Error.WriteLine("Engine start: " + task.Exception);
                    return;
                }

                EngineService engine = task.Result;
                AudioService audio = new(engine);
                MainWindow main = new(engine, audio);

                desktop.MainWindow = main;
                main.Show();
                splash.Close();

                // The device opens on its own threads; if it can't, AudioIOSharp carries on on the clock
                _ = audio.StartAsync().ContinueWith(startTask =>
                {
                    if (startTask.Exception != null) Console.Error.WriteLine("Audio start: " + startTask.Exception);
                }, TaskScheduler.Default);

                desktop.Exit += (_, _) => audio.Stop();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        base.OnFrameworkInitializationCompleted();
    }
}