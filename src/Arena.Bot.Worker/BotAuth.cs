using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Arena.Bot.Worker;

public sealed class BotAuth(HttpClient http, string email, string password)
{
    private string ? _serverUrl;
    private string? _token;
    private DateTimeOffset _expiresAt;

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
    public async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Auth:Email and Auth:Password must be non-empty.");

        if (_token is not null && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-60))
            return _token;

        var auth = await LoginAsync(allowRegister: true, ct);
        _token = auth.AccessToken;
        _expiresAt = DateTimeOffset.UtcNow.AddSeconds(auth.ExpiresIn);
        return _token;
    }

    public async Task<int> GetPlayerIdAsync(CancellationToken ct)
    {
        var token = await GetTokenAsync(ct)
            ?? throw new InvalidOperationException("Failed to obtain access token.");

        using var req = new HttpRequestMessage(HttpMethod.Get, "/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await http.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "GetPlayerId", ct);
        var me = await resp.Content.ReadFromJsonAsync<MeResponse>(ct);
        if (me is null || me.PlayerId <= 0)
            throw new InvalidOperationException("Server did not return a valid positive PlayerId from /me.");

        return me.PlayerId;
    }

    private async Task<LoginResponse> LoginAsync(bool allowRegister, CancellationToken ct)
    {
        using var resp = await http.PostAsJsonAsync("/login", new { email, password }, ct);
        if (allowRegister && resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            using var regResp = await http.PostAsJsonAsync("/register", new { email, password }, ct);
            await EnsureSuccessAsync(regResp, "Register", ct);
            return await LoginAsync(allowRegister: false, ct);
        }

        await EnsureSuccessAsync(resp, "Login", ct);
        var auth = await resp.Content.ReadFromJsonAsync<LoginResponse>(ct);
        if (auth is null || string.IsNullOrWhiteSpace(auth.AccessToken) || auth.ExpiresIn <= 0)
            throw new InvalidOperationException("Server returned an invalid /login payload.");

        return auth;
    }

    private sealed record LoginResponse(string AccessToken, int ExpiresIn);
    private sealed record MeResponse(int PlayerId);
}
