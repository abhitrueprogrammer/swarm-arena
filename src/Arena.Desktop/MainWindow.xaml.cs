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
public partial class MainWindow: Window //can't use primary constructor
{
    private readonly IServiceProvider _provider;

    public MainWindow(IServiceProvider provider)
    {
        _provider = provider;
        InitializeComponent();  
        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var dialog = _provider.GetRequiredService<LoginDialog>();
        dialog.Owner = this;

        if (dialog.ShowDialog() != true)
        {
            Close(); // user bailed, no login, no app
            return;
        }

        // logged in, carry on
    }
}