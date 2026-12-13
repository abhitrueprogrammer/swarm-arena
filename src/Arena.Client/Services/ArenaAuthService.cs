using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
public class ArenaAuthService(HttpClient httpClient, ILogger<ArenaAuthService> logger) : IArenaAuthService
{
    private AuthSession? _session;
    private sealed record RegisterRequest(string Email, string Password);
    private sealed record LoginResponse(string AccessToken, string RefreshToken, int ExpiresIn);
    private sealed record MeResponse(string? Username, int PlayerId);

    private static async Task EnsureSuccessAsync(
    HttpResponseMessage resp, string action, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;

        var body = await resp.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException(
            $"{action} failed: {(int)resp.StatusCode} {resp.StatusCode}. Body: {body}",
            inner: null,
            statusCode: resp.StatusCode);
    }
    public async Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct)
    {
        using var resp = await httpClient.PostAsJsonAsync("/register", new RegisterRequest(email, password), ct);
        if (resp.StatusCode == HttpStatusCode.Conflict)
            throw new InvalidOperationException($"Email '{email}' is already registered.");
        await EnsureSuccessAsync(resp, "Register", ct);
    }




    public void Logout()
    {
        _session = null;
    }

    async public Task<bool> PingAsync(string serverUrl, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/ping");
        using var resp = await httpClient.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    async public Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct = default)
    {
        using var resp = await httpClient.PostAsJsonAsync("/login", new { email, password }, ct);
        await EnsureSuccessAsync(resp, "Login", ct);
        var auth = await resp.Content.ReadFromJsonAsync<LoginResponse>(ct);
        _session = new AuthSession(auth.AccessToken, auth.RefreshToken, DateTimeOffset.UtcNow.AddSeconds(auth.ExpiresIn));
        return _session;
    }

    public Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    async public Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _session?.AccessToken ?? string.Empty);
        using var resp = await httpClient.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "GetTask", ct);
        var me = await resp.Content.ReadFromJsonAsync<MeResponse>(ct);
        if (me is null || me.PlayerId <= 0)
            throw new InvalidOperationException("Server did not return a valid positive PlayerId from /me.");
        return new(me.Username ?? string.Empty, me.PlayerId);
    }
}

