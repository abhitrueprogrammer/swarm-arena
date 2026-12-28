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
            {
                var password = ShowPasswordToggle.IsChecked == true
            ? PasswordTextBox.Text
            : PasswordBox.Password;
                vm.SubmitCommand.Execute(password);
            }
        }

        private void ShowPasswordToggle_Checked(object sender, RoutedEventArgs e)
        {
            PasswordTextBox.Text = PasswordBox.Password;
            PasswordBox.Visibility = Visibility.Collapsed;
            PasswordTextBox.Visibility = Visibility.Visible;
            ShowPasswordToggle.Content = "\uED1A";
            ShowPasswordToggle.ToolTip = "Hide password";
            PasswordTextBox.Focus();
            PasswordTextBox.CaretIndex = PasswordTextBox.Text.Length;
        }

        private void ShowPasswordToggle_Unchecked(object sender, RoutedEventArgs e)
        {
            PasswordBox.Password = PasswordTextBox.Text;
            PasswordTextBox.Clear();
            PasswordTextBox.Visibility = Visibility.Collapsed;
            PasswordBox.Visibility = Visibility.Visible;
            ShowPasswordToggle.Content = "\uE7B3";
            ShowPasswordToggle.ToolTip = "Show password";
            PasswordBox.Focus();
        }
    }
}
