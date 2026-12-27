using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Arena.Desktop.ViewModel
{
    public sealed class LoginSucceededEventArgs(string username, int playerId) : EventArgs
    {
        public string Username { get; } = username; public int PlayerId { get; } = playerId;
    }

    public enum PingStatus
    {
        Unknown,
        Reachable,
        Unreachable
    }
    public partial class LoginViewModel(IArenaConnectionService arenaConnectionService, IArenaAuthService authService) : ObservableObject
    {
        public event EventHandler<LoginSucceededEventArgs>? LoginSucceeded;
        const int passwordLength = 8;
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
        async Task CheckServer()
        {
            IsBusy = true;
            ErrorMessage = "";
            PingStatus = PingStatus.Unknown;
            try
            {
                var pingResult = await authService.PingAsync(ServerUrl);
                PingStatus = pingResult ? PingStatus.Reachable : PingStatus.Unreachable;
            }
            catch (Exception ex)
            {
                PingStatus = PingStatus.Unreachable;
                ErrorMessage = $"Error checking server: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
        [RelayCommand]
        private async Task Submit(string password, CancellationToken ct)
        {
            ErrorMessage = "";
            if (string.IsNullOrWhiteSpace(password))
            {
                ErrorMessage = "Password cannot be empty.";
                return;
            }
            else if (password.Length < passwordLength)
            {
                ErrorMessage = $"Password must be at least {passwordLength} characters long.";
                return;
            }
            IsBusy = true;

            if (IsRegisterMode)
            {
                try
                {

                    await authService.RegisterAsync(ServerUrl, Email, password, ct);
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"Error registering user: {ex.Message}";
                    IsBusy = false;
                    return;
                }
            }
            try
            {
                await authService.LoginAsync(ServerUrl, Email, password, ct);
                var (username, playerId) = await authService.GetMeAsync(ct);
                await arenaConnectionService.ConnectAsync(ServerUrl, ct);
                LoginSucceeded?.Invoke(this, new(username, playerId));
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Error logging in: {ex.Message}";
                return;
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}