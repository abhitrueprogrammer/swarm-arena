using Arena.Bot.Core;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;
using Arena.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Configuration;
using System.Data;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace Arena.Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private int _crashReported; // needed to avoid multiple crash reports in case of cascading failures 

    private readonly ServiceProvider _serviceProvider;
    public App()
    {
        RegisterGlobalExceptionHandlers();
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();
    }

    private static void ConfigureServices(ServiceCollection services)
    {
        var builtIns = BuiltInStrategies.All.Select(s =>
            new StrategyDescriptor(s.Id, s.DisplayName, "BuiltIn", s.Create, s.Description));

        var plugins = StrategyPluginLoader
            .LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "plugins"))
            .Select(s => new StrategyDescriptor(s.Id, s.DisplayName, "Plugin", s.Create, s.Description));

        services.AddTransient<LoginViewModel>();
        services.AddSingleton<ArenaViewModel>();
        services.AddSingleton<EntityRosterViewModel>();
        services.AddSingleton<LeaderboardViewModel>();
        services.AddSingleton<EventFeedViewModel>();

        services.AddSingleton(new StrategyRegistry(builtIns.Concat(plugins))); services.AddSingleton<BotRunnerService>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddHttpClient("ArenaAuth");
        services.AddLogging();
        _ = services.AddSingleton<IArenaConnectionService, ArenaConnectionService>();
        services.AddSingleton<IArenaAuthService>(sp => new ArenaAuthService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("ArenaAuth"),
    sp.GetRequiredService<ILogger<ArenaAuthService>>()));
        services.AddTransient<LoginDialog>();
        services.AddSingleton<MainWindow>();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Handle and log unhandled exceptions
        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _serviceProvider.DisposeAsync();
        base.OnExit(e);
    }
    private void RegisterGlobalExceptionHandlers()
    {
        // 1. Unhandled exceptions on the WPF UI thread
        DispatcherUnhandledException += (_, args) =>
        {
            // args.Handled = true; add this if don't want exception in event viewer 
            if (Interlocked.Exchange(ref _crashReported, 1) == 1)
            {
                return;
            }

            ReportCrash("DispatcherUnhandledException", args.Exception);

            // For fatal UI/state corruption (like ItemContainerGenerator errors),
            // shut down cleanly instead of continuing in a broken state.
            if (!Dispatcher.HasShutdownStarted)
            {
                Shutdown(1);
            }
        };

        // 2. Unhandled exceptions on non-UI threads (e.g. ThreadPool, raw Thread)
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (Interlocked.Exchange(ref _crashReported, 1) == 1)
            {
                return;
            }

            ReportCrash("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };
    }

    private static void ReportCrash(string source, Exception? ex)
    {
        var message = ex is null
            ? "An unknown fatal error occurred."
            : $"{source}:\n\n{ex.Message}";

        try
        {
            MessageBox.Show(message, "Arena.Desktop Crash", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // Swallow UI failures so we don't mask the original crash.
        }
    }
}

