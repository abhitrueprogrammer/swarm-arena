using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
public class ArenaAuthService(HttpClient httpClient, ILogger<ArenaAuthService> logger) : IArenaAuthService
{
    private string? _serverUrl;
    private AuthSession? _session;
    private sealed record RefreshRequest(string RefreshToken);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private sealed record RegisterRequest(string Email, string Password);
    private sealed record LoginResponse(string AccessToken, string RefreshToken, int ExpiresIn);
    private sealed record MeResponse(string? Username, int PlayerId);
    private sealed record ProblemResponse(string? Detail, Dictionary<string, string[]>? Errors);

    private static string? TryExtractProblemMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;

        try
        {
            var problem = JsonSerializer.Deserialize<ProblemResponse>(body, JsonSerializerOptions.Web);
            if (problem?.Errors is { Count: > 0 })
            {
                var messages = problem.Errors.Values
                    .Where(e => e is not null)
                    .SelectMany(e => e)
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .ToArray();
                if (messages.Length > 0)
                    return string.Join(Environment.NewLine, messages);
            }

            if (!string.IsNullOrWhiteSpace(problem?.Detail))
            {
                if (string.Equals(problem.Detail, "Failed", StringComparison.OrdinalIgnoreCase))
                    return "Invalid email or password.";
                if (string.Equals(problem.Detail, "LockedOut", StringComparison.OrdinalIgnoreCase))
                    return "Account is locked out. Please try again later.";
                return problem.Detail;
            }
        }
        catch (JsonException) { }

        return null;
    }

    private async Task EnsureSuccessAsync(
        HttpResponseMessage resp, string action, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;

        var body = await resp.Content.ReadAsStringAsync(ct);
        logger.LogWarning(
            "{Action} failed with status {StatusCode} ({Reason}). Response body: {Body}",
            action,
            (int)resp.StatusCode,
            resp.StatusCode,
            body);

        var message = TryExtractProblemMessage(body)
            ?? $"{action} failed ({(int)resp.StatusCode} {resp.StatusCode}).";

        throw new HttpRequestException(
            message,
            inner: null,
            statusCode: resp.StatusCode);
    }
    public async Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct)
    {
        serverUrl = serverUrl.TrimEnd('/');
        using var resp = await httpClient.PostAsJsonAsync($"{serverUrl}/register", new RegisterRequest(email, password), ct);
        if (resp.StatusCode == HttpStatusCode.Conflict)
            throw new InvalidOperationException($"Email '{email}' is already registered.");
        await EnsureSuccessAsync(resp, "Register", ct);
    }




    public async Task LogoutAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            _session = null;
            _serverUrl = null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }
    async public Task<bool> PingAsync(string serverUrl, CancellationToken ct = default)
    {
        serverUrl = serverUrl.TrimEnd('/');
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{serverUrl}/ping");
        using var resp = await httpClient.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    private static async Task<AuthSession> ReadSessionAsync(
        HttpResponseMessage resp, string endpoint, CancellationToken ct)
    {
        var auth = await resp.Content.ReadFromJsonAsync<LoginResponse>(ct);
        if (auth is null ||
            string.IsNullOrEmpty(auth.AccessToken) ||
            string.IsNullOrEmpty(auth.RefreshToken) ||
            auth.ExpiresIn <= 0)
        {
            throw new InvalidOperationException(
                $"Server did not return a valid session payload from {endpoint}.");
        }

        return new AuthSession(
            auth.AccessToken,
            auth.RefreshToken,
            DateTimeOffset.UtcNow.AddSeconds(auth.ExpiresIn));
    }

    private async Task<AuthSession> RefreshSessionAsync(AuthSession current, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(current.RefreshToken))
        {
            _session = null;
            throw new InvalidOperationException("No refresh token available. Please log in again.");
        }

        var serverUrl = _serverUrl
            ?? throw new InvalidOperationException("Server URL is not set.");

        using var resp = await httpClient.PostAsJsonAsync(
            $"{serverUrl}/refresh",
            new RefreshRequest(current.RefreshToken),
            ct);

        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            _session = null;
        }

        await EnsureSuccessAsync(resp, "Refresh", ct);
        _session = await ReadSessionAsync(resp, "/refresh", ct);
        return _session;
    }

    async public Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct = default)
    {
        serverUrl = serverUrl.TrimEnd('/');
        using var resp = await httpClient.PostAsJsonAsync($"{serverUrl}/login", new { email, password }, ct);
        if (resp.StatusCode == HttpStatusCode.Locked)
            throw new HttpRequestException(
                "Account is locked out. Please try again later.",
                inner: null,
                statusCode: resp.StatusCode);
        await EnsureSuccessAsync(resp, "Login", ct);
        var session = await ReadSessionAsync(resp, "/login", ct);
        await _refreshLock.WaitAsync(ct);
        try
        {
            _serverUrl = serverUrl;
            _session = session;
            return session;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        static bool IsUsable(AuthSession session) =>
            !string.IsNullOrEmpty(session.AccessToken) &&
            DateTimeOffset.UtcNow < session.ExpiresAtUtc.AddSeconds(-60);

        var session = _session;
        if (session is null)
            throw new InvalidOperationException("Not logged in.");
        if (IsUsable(session))
            return session.AccessToken;

        await _refreshLock.WaitAsync(ct);
        try
        {
            session = _session;
            if (session is null)
                throw new InvalidOperationException("Not logged in.");
            if (IsUsable(session))
                return session.AccessToken;

            var refreshed = await RefreshSessionAsync(session, ct);
            return refreshed.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    async public Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(ct);
        var serverUrl = _serverUrl ?? throw new InvalidOperationException("Server URL is not set.");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{serverUrl}/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? string.Empty);
        using var resp = await httpClient.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "GetMe", ct);
        var me = await resp.Content.ReadFromJsonAsync<MeResponse>(ct);
        if (me is null || me.PlayerId <= 0)
            throw new InvalidOperationException("Server did not return a valid positive PlayerId from /me.");
        return new(me.Username ?? string.Empty, me.PlayerId);
    }
    }

