using Arena.Desktop.ViewModel;
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Arena.Desktop.Views
{
    /// <summary>
    /// Interaction logic for LoginDialog.xaml
    /// </summary>
    public partial class LoginDialog : Window
    {
        public LoginDialog(LoginViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.LoginSucceeded += (_, _) => DialogResult = true;
        }
        private void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            // DataContext check not really needed, just for convention
            if (DataContext is LoginViewModel vm)
                vm.SubmitCommand.Execute(PasswordBox.Password);
        }
    }
}
