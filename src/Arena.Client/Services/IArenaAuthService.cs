    
    public interface IArenaAuthService
    {
        Task<bool> PingAsync(string serverUrl, CancellationToken ct = default);
    
        Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct = default);
    
        Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct = default);
    
        Task<string?> GetAccessTokenAsync(CancellationToken ct = default);
    
        Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct = default);
    
        Task LogoutAsync(CancellationToken ct = default);
    }
