using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using System;
using System.Threading.Tasks;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services;
using VirtualPathCore.Views;

namespace VirtualPathCore;

public class App : Application
{
    public static SettingsService SettingsService { get; } = new();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            SettingsService.Load();
            UnitService.SetUnit(SettingsService.GetLengthUnit());
            ThemeService.Instance.InitializeFromSettings();
            LocalizationService.Instance.InitializeFromSettings();
            var startup = new StartupWindow();
            startup.Show();

            // Startup work is fire-and-forget: observe failures (e.g. window creation) instead of leaking an
            // unobserved task exception and leaving the splash window open forever.
            SafeUiAction.Run(() => InitializeAsync(startup, desktop), ex =>
            {
                System.Diagnostics.Debug.WriteLine($"[App] Startup failed: {ex}");
                try { startup.Complete(); } catch { /* window may already be closed */ }
            });
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task InitializeAsync(StartupWindow startup, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var L = LocalizationService.Instance;
        startup.ReportProgress(L["StartLoadingSettings"], 0.05);
        await YieldUI();

        startup.ReportProgress(L["StartInitServices"], 0.15);
        var sceneService = new SceneService();
        var mainWindow = new MainWindow();
        mainWindow.DataContext = new ViewModels.MainViewModel(sceneService);
        await YieldUI();

        var tcs = new TaskCompletionSource();
        mainWindow.SetRendererReadyCallback(() =>
        {
            tcs.TrySetResult();
        });

        startup.ReportProgress(L["StartEngine"], 0.30);
        mainWindow.Show();
        await YieldUI();

        if (!mainWindow.IsRendererReady())
            mainWindow.ShowLoadingOverlay();

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        if (completed != tcs.Task)
            System.Diagnostics.Debug.WriteLine("[App] Renderer initialization timed out; continuing with the window visible.");

        startup.ReportProgress(L["StartBuildingScene"], 0.80);
        await YieldUI();

        startup.ReportProgress(L["StartReady"], 1.0);
        await YieldUI();

        desktop.MainWindow = mainWindow;
        startup.Complete();
    }

    private static async Task YieldUI() =>
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
}
