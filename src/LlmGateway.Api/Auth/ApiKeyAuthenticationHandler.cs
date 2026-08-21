using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using LlmGateway.Infrastructure.Auth;
using LlmGateway.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LlmGateway.Api.Auth;

/// <summary>
/// Authenticates requests using a gateway API key, accepted either as
/// "Authorization: Bearer &lt;key&gt;" or "X-API-Key: &lt;key&gt;".
/// Looks the key up by its SHA-256 hash — plaintext keys are never stored.
/// </summary>
public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<ApiKeyAuthenticationOptions>
{
    private readonly GatewayDbContext _db;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<ApiKeyAuthenticationOptions> options,
        ILoggerFactory loggerFactory,
        UrlEncoder encoder,
        GatewayDbContext db)
        : base(options, loggerFactory, encoder)
    {
        _db = db;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var rawKey = ExtractKey();
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return AuthenticateResult.NoResult();
        }

        var hash = ApiKeyHasher.Hash(rawKey);

        var apiKey = await _db.ApiKeys
            .Include(k => k.Application)
            .FirstOrDefaultAsync(k => k.KeyHash == hash);

        if (apiKey is null)
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        if (!apiKey.IsUsable(DateTimeOffset.UtcNow))
        {
            return AuthenticateResult.Fail("API key is disabled, revoked, or expired.");
        }

        if (apiKey.Application is null || !apiKey.Application.Enabled)
        {
            return AuthenticateResult.Fail("Application is disabled.");
        }

        if (!string.IsNullOrWhiteSpace(apiKey.IpAllowlist) && !IsIpAllowed(apiKey.IpAllowlist))
        {
            return AuthenticateResult.Fail("Caller IP is not on the allowlist for this API key.");
        }

        // Best-effort last-used stamp; never block the request on this.
        apiKey.LastUsedAt = DateTimeOffset.UtcNow;
        _ = _db.SaveChangesAsync(Context.RequestAborted);

        var claims = new List<Claim>
        {
            new(GatewayClaimTypes.ApplicationId, apiKey.ApplicationId.ToString()),
            new(GatewayClaimTypes.LocalOnly, apiKey.LocalOnly.ToString()),
        };
        claims.AddRange(apiKey.Scopes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => new Claim(GatewayClaimTypes.Scope, s)));

        var identity = new ClaimsIdentity(claims, ApiKeyAuthenticationOptions.SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, ApiKeyAuthenticationOptions.SchemeName);

        return AuthenticateResult.Success(ticket);
    }

    private string? ExtractKey()
    {
        if (Request.Headers.TryGetValue("X-API-Key", out var apiKeyHeader) &&
            !string.IsNullOrWhiteSpace(apiKeyHeader))
        {
            return apiKeyHeader.ToString();
        }

        if (Request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            var value = authHeader.ToString();
            if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return value["Bearer ".Length..].Trim();
            }
        }

        return null;
    }

    private bool IsIpAllowed(string allowlistCsv)
    {
        var remoteIp = Context.Connection.RemoteIpAddress;
        if (remoteIp is null) return false;

        var allowed = allowlistCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return allowed.Any(entry => IPAddress.TryParse(entry, out var ip) && ip.Equals(remoteIp));
    }
}
