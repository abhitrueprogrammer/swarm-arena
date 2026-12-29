using Arena.Desktop.ViewModel;
using Arena.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace Arena.Desktop;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window //can't use primary constructor
{
    private readonly IServiceProvider _provider;
    private readonly MainWindowViewModel _viewModel;
    public MainWindow(IServiceProvider provider, MainWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(viewModel);
        _provider = provider;
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        _viewModel.LoginRequested += (s, e) => ShowLoginDialog(closeOnCancel: false);
        _viewModel.Arena.TickReceived += (_, events, _) =>
        {
            if (events.Count > 0)
                ArenaGridCanvas.AddEffects(events);

        };
        _viewModel.Arena.EffectsCleared += ArenaGridCanvas.ClearEffects;

    }
    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ShowLoginDialog(closeOnCancel: true);
    }

    private void ShowLoginDialog(bool closeOnCancel)
    {
        var dialog = _provider.GetRequiredService<LoginDialog>();
        dialog.Owner = this;

        if (dialog.ShowDialog() != true)
        {
            if (closeOnCancel)
            {
                Close(); // user bailed, no login, no app
            }

            return;
        }

        // logged in, carry on
        _viewModel.SetLoginState(dialog.ServerUrl, dialog.Username, dialog.PlayerId);
    }
}