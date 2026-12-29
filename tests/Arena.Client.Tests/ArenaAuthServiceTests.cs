using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arena.Client.Tests;

public sealed class ArenaAuthServiceTests
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content is not null)
            {
                body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri,
                request.Headers.Authorization,
                body));

            return await handler(request, cancellationToken);
        }
    }

    private sealed record RecordedRequest(
        HttpMethod Method,
        Uri? RequestUri,
        AuthenticationHeaderValue? Authorization,
        string? Body);

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static ArenaAuthService CreateService(
        StubHttpMessageHandler handler,
        out HttpClient httpClient)
    {
        httpClient = new HttpClient(handler);
        return new ArenaAuthService(httpClient, NullLogger<ArenaAuthService>.Instance);
    }

    [Fact]
    public async Task PingAsync_SuccessStatus_ReturnsTrueAndHitsPingEndpoint()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("pong")
            }));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var result = await sut.PingAsync("http://localhost:5000", CancellationToken.None);

        Assert.True(result);
        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("http://localhost:5000/ping", req.RequestUri?.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task PingAsync_NonSuccessStatus_ReturnsFalse(HttpStatusCode statusCode)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var result = await sut.PingAsync("http://localhost:5000", CancellationToken.None);

        Assert.False(result);
    }

    [Fact]
    public async Task RegisterAsync_Created_PostsCredentialsToRegisterEndpoint()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.RegisterAsync("http://localhost:5000", "player@arena.test", "Secret123!", CancellationToken.None);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://localhost:5000/register", req.RequestUri?.ToString());
        using var doc = JsonDocument.Parse(req.Body!);
        Assert.Equal("player@arena.test", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("Secret123!", doc.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task RegisterAsync_Conflict_ThrowsInvalidOperationException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.RegisterAsync("http://localhost:5000", "dup@arena.test", "Secret123!", CancellationToken.None));

        Assert.Contains("dup@arena.test", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegisterAsync_ServerError_ThrowsHttpRequestExceptionWithStatusOnly()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("Password too short")
            }));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.RegisterAsync("http://localhost:5000", "p@arena.test", "123", CancellationToken.None));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("Register failed (400 BadRequest).", ex.Message);
    }

    [Fact]
    public async Task RegisterAsync_BadRequestWithValidationProblemDetails_JoinsErrorMessagesWithNewlines()
    {
        const string json = """
            {
              "title": "One or more validation errors occurred.",
              "status": 400,
              "errors": {
                "DuplicateEmail": ["Email 'dup@arena.test' is already taken."],
                "PasswordTooShort": ["Passwords must be at least 6 characters."]
              }
            }
            """;
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, json)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.RegisterAsync("http://localhost:5000", "dup@arena.test", "123", CancellationToken.None));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal(
            $"Email 'dup@arena.test' is already taken.{Environment.NewLine}Passwords must be at least 6 characters.",
            ex.Message);
    }

    [Fact]
    public async Task RegisterAsync_BadRequestWithoutErrors_FallsBackToEnsureSuccessMessage()
    {
        const string json = """{"title":"Bad Request","status":400}""";
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, json)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.RegisterAsync("http://localhost:5000", "p@arena.test", "123", CancellationToken.None));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("Register failed (400 BadRequest).", ex.Message);
    }

    [Fact]
    public async Task LoginAsync_LockedStatus_ThrowsLockoutMessage()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Locked)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "wrong", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Locked, ex.StatusCode);
        Assert.Contains("locked out", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoginAsync_UnauthorizedWithLockedOutDetail_ThrowsLockoutMessage()
    {
        const string json = """{"type":"about:blank","title":"Unauthorized","status":401,"detail":"LockedOut"}""";
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, json)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "wrong", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Contains("locked out", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoginAsync_ValidResponse_ReturnsSessionAndStoresAccessToken()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """{"accessToken":"acc-123","refreshToken":"ref-456","expiresIn":3600}""")));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var before = DateTimeOffset.UtcNow;
        var session = await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);
        var after = DateTimeOffset.UtcNow;

        Assert.Equal("acc-123", session.AccessToken);
        Assert.Equal("ref-456", session.RefreshToken);
        Assert.False(session.IsExpired);
        Assert.InRange(session.ExpiresAtUtc, before.AddSeconds(3595), after.AddSeconds(3605));

        var token = await sut.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal("acc-123", token);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://localhost:5000/login", req.RequestUri?.ToString());
        using var doc = JsonDocument.Parse(req.Body!);
        Assert.Equal("u@arena.test", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("Pass123!", doc.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task LoginAsync_Unauthorized_ThrowsHttpRequestExceptionWithStatusCode()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("Invalid credentials")
            }));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "wrong", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal("Login failed (401 Unauthorized).", ex.Message);
    }

    [Fact]
    public async Task LoginAsync_UnauthorizedWithFailedDetail_ThrowsFriendlyInvalidCredentialsMessage()
    {
        const string json = """{"type":"about:blank","title":"Unauthorized","status":401,"detail":"Failed"}""";
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, json)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "wrong", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal("Invalid email or password.", ex.Message);
    }

    [Fact]
    public async Task LoginAsync_UnauthorizedWithCustomDetail_PassesDetailThroughVerbatim()
    {
        const string json = """{"type":"about:blank","title":"Unauthorized","status":401,"detail":"Some new server message"}""";
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, json)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "wrong", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal("Some new server message", ex.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"accessToken":"","refreshToken":"ref","expiresIn":3600}""")]
    [InlineData("""{"accessToken":"acc","refreshToken":"","expiresIn":3600}""")]
    public async Task LoginAsync_MissingTokensOrNullPayload_ThrowsInvalidOperationException(string payload)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, payload)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None));
    }

    [Fact]
    public async Task GetAccessTokenAsync_NotLoggedIn_ThrowsInvalidOperationException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.GetAccessTokenAsync(CancellationToken.None));

        Assert.Contains("Not logged in", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetAccessTokenAsync_ExpiringSession_RefreshesTokensAndReusesNewToken()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/login")
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"accessToken":"acc-123","refreshToken":"ref-456","expiresIn":30}"""));
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """{"accessToken":"acc-new","refreshToken":"ref-new","expiresIn":3600}"""));
        });
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);

        var refreshed = await sut.GetAccessTokenAsync(CancellationToken.None);
        var cached = await sut.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal("acc-new", refreshed);
        Assert.Equal("acc-new", cached);
        Assert.Equal(2, handler.Requests.Count);
        var refreshReq = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, refreshReq.Method);
        Assert.Equal("http://localhost:5000/refresh", refreshReq.RequestUri?.ToString());
        using var doc = JsonDocument.Parse(refreshReq.Body!);
        Assert.Equal("ref-456", doc.RootElement.GetProperty("refreshToken").GetString());
    }

    [Fact]
    public async Task GetMeAsync_AfterLogin_SendsBearerTokenAndParsesUsernameAndPlayerId()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/login")
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"accessToken":"jwt-token","refreshToken":"ref","expiresIn":3600}"""));
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """{"username":"bot_alpha","playerId":42}"""));
        });
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);
        var (username, playerId) = await sut.GetMeAsync(CancellationToken.None);

        Assert.Equal("bot_alpha", username);
        Assert.Equal(42, playerId);

        Assert.Equal(2, handler.Requests.Count);
        var meReq = handler.Requests[1];
        Assert.Equal(HttpMethod.Get, meReq.Method);
        Assert.Equal("http://localhost:5000/me", meReq.RequestUri?.ToString());
        Assert.Equal("Bearer", meReq.Authorization?.Scheme);
        Assert.Equal("jwt-token", meReq.Authorization?.Parameter);
    }

    [Fact]
    public async Task GetMeAsync_NullUsernameWithPositivePlayerId_ReturnsEmptyUsername()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/login")
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"accessToken":"jwt-token","refreshToken":"ref","expiresIn":3600}"""));
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """{"username":null,"playerId":7}"""));
        });
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);
        var (username, playerId) = await sut.GetMeAsync(CancellationToken.None);

        Assert.Equal(string.Empty, username);
        Assert.Equal(7, playerId);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"username":"bot","playerId":0}""")]
    [InlineData("""{"username":"bot","playerId":-1}""")]
    public async Task GetMeAsync_InvalidPayloadOrNonPositivePlayerId_ThrowsInvalidOperationException(string payload)
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/login")
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"accessToken":"jwt-token","refreshToken":"ref","expiresIn":3600}"""));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, payload));
        });
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.GetMeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetMeAsync_ServerUnauthorized_ThrowsHttpRequestException()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/login")
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"accessToken":"jwt-token","refreshToken":"ref","expiresIn":3600}"""));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.GetMeAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task Logout_ClearsSessionAndServerUrl()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """{"accessToken":"jwt-token","refreshToken":"ref","expiresIn":3600}""")));
        var sut = CreateService(handler, out var client);
        using var _ = client;

        await sut.LoginAsync("http://localhost:5000", "u@arena.test", "Pass123!", CancellationToken.None);
        await sut.LogoutAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.GetAccessTokenAsync(CancellationToken.None));

        // _serverUrl is also cleared, so HttpClient rejects relative "/me" without sending a request.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.GetMeAsync(CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void AuthSession_IsExpired_ReflectsUtcExpiry()
    {
        var active = new AuthSession("a", "r", DateTimeOffset.UtcNow.AddMinutes(5));
        var expired = new AuthSession("a", "r", DateTimeOffset.UtcNow.AddMinutes(-1));

        Assert.False(active.IsExpired);
        Assert.True(expired.IsExpired);
    }
}
