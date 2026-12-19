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
        public string ServerUrl { get; private set; } = string.Empty;
        public string Username { get; private set; } = string.Empty;
        public int PlayerId { get; private set; }
        public LoginDialog(LoginViewModel viewModel)
        {

            InitializeComponent();
            // tell which model is bindings
            DataContext = viewModel;
            viewModel.LoginSucceeded += (_, e) =>
            {
                ServerUrl = viewModel.ServerUrl.Trim();
                Username = e.Username;
                PlayerId = e.PlayerId;
                DialogResult = true;
                Close();

            };
        }
        private void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            // DataContext check not really needed, just for convention
            if (DataContext is LoginViewModel vm)
                vm.SubmitCommand.Execute(PasswordBox.Password);
        }
    }
}
