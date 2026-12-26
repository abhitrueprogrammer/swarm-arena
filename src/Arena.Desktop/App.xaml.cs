using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;
using Arena.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Configuration;
using System.Data;
using System.Net.Http;
using System.Windows;

namespace Arena.Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private readonly ServiceProvider _serviceProvider;
    public App()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();
    }

    private static void ConfigureServices(ServiceCollection services)
    {
        services.AddTransient<LoginViewModel>();
        services.AddSingleton<ArenaViewModel>();
        services.AddSingleton<EntityRosterViewModel>();
        services.AddSingleton<LeaderboardViewModel>();
        services.AddSingleton(new StrategyRegistry(
        [
            new StrategyDescriptor("hunter", "Hunter", "BuiltIn", () => new HunterStrategy()),
            new StrategyDescriptor("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())
        ]));
        services.AddSingleton<BotRunnerService>();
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
        DispatcherUnhandledException += (sender, args) =>
        {
            MessageBox.Show($"An unhandled exception occurred: {args.Exception.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        };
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
}

