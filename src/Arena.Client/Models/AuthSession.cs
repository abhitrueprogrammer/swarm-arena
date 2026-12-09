public record AuthSession(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAtUtc)
{
    public bool IsExpired => DateTime.UtcNow >= ExpiresAtUtc;
}