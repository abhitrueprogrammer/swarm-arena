using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace Arena.Desktop.ViewModel
{
    public sealed class LoginSucceededEventArgs(string username, int playerId) : EventArgs
    {
        public string Username { get; } = username; public int PlayerId { get; } = playerId; }
    
    public enum PingStatus
    {
        Unknown,
        Reachable,
        Unreachable
    }
    internal partial class LoginViewModel(IArenaConnectionService arenaConnectionService, IArenaAuthService authService) : ObservableObject
    {
        public event EventHandler<LoginSucceededEventArgs>? LoginSucceeded;

        [ObservableProperty]
        string serverUrl = "http://localhost:5030";

        // Not needed for email
        [ObservableProperty]
        string email = "";

        [ObservableProperty]
        bool isRegisterMode = false;
        [ObservableProperty]
        PingStatus pingStatus = PingStatus.Unknown;

        [ObservableProperty]
        string errorMessage = "";

        [ObservableProperty]
        bool isBusy = false;

        [RelayCommand]
        async Task CheckServerCommand()
        {
            isBusy = true;
            errorMessage = "";
            pingStatus = PingStatus.Unknown;
            try
            {
                var pingResult = await authService.PingAsync(serverUrl);
                pingStatus = pingResult ? PingStatus.Reachable : PingStatus.Unreachable;
            }
            catch (Exception ex)
            {
                pingStatus = PingStatus.Unreachable;
                errorMessage = $"Error checking server: {ex.Message}";
            }
            finally
            {
                isBusy = false;
            }
        }
        [RelayCommand]
        private async Task Submit(string password, CancellationToken ct)
        {
            
                if (string.IsNullOrWhiteSpace(password))
                {
                    errorMessage = "Password cannot be empty.";
                    return;
                }
                else if (password.Length < 6)
                {
                    errorMessage = "Password must be at least 6 characters long.";
                    return;
                }

                if (isRegisterMode)
                {
                    try
                    {

                        await authService.RegisterAsync(serverUrl, email, password, ct);
                    }
                    catch (Exception ex)
                    {
                        errorMessage = $"Error registering user: {ex.Message}";
                        return;
                    }
                }
                try
                {
                    await authService.LoginAsync(serverUrl, email, password, ct);
                    var (username, playerId) = await authService.GetMeAsync(ct);
                    LoginSucceeded?.Invoke(this, new(username, playerId));                
                catch (Exception ex)
                {
                    errorMessage = $"Error logging in: {ex.Message}";
                    return;
                } 
        }
    }
}