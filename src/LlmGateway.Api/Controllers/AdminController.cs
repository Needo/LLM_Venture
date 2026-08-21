using LlmGateway.Api.Configuration;
using LlmGateway.Api.Dtos;
using LlmGateway.Domain.Entities;
using LlmGateway.Infrastructure.Auth;
using LlmGateway.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LlmGateway.Api.Controllers;

/// <summary>
/// Bootstrap-only admin surface for creating the first application and API
/// key. Protected by a shared secret (Admin:BootstrapKey), not the regular
/// API-key scheme — there is no gateway key yet the first time this runs.
/// Once real applications/keys exist, prefer building out full admin.* scoped
/// endpoints on top of the same DbContext (see plan section 7, Admin group).
/// </summary>
[ApiController]
[Route("api/admin")]
[AllowAnonymous]
public sealed class AdminController : ControllerBase
{
    private readonly GatewayDbContext _db;
    private readonly AdminOptions _adminOptions;

    public AdminController(GatewayDbContext db, IOptions<AdminOptions> adminOptions)
    {
        _db = db;
        _adminOptions = adminOptions.Value;
    }

    [HttpPost("applications")]
    public async Task<ActionResult<CreateApplicationResponseDto>> CreateApplicationAsync(
        [FromBody] CreateApplicationRequestDto dto, CancellationToken cancellationToken)
    {
        RequireBootstrapKey();

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new ArgumentException("`name` is required.");
        }

        var app = new ApplicationEntity { Name = dto.Name };
        _db.Applications.Add(app);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new CreateApplicationResponseDto { Id = app.Id, Name = app.Name });
    }

    [HttpPost("applications/{applicationId:guid}/keys")]
    public async Task<ActionResult<CreateApiKeyResponseDto>> CreateApiKeyAsync(
        Guid applicationId, [FromBody] CreateApiKeyRequestDto dto, CancellationToken cancellationToken)
    {
        RequireBootstrapKey();

        var app = await _db.Applications.FindAsync(new object[] { applicationId }, cancellationToken)
            ?? throw new ArgumentException($"No application with id '{applicationId}'.");

        var (plaintext, prefix) = ApiKeyHasher.GenerateKey();
        var scopes = (dto.Scopes.Count > 0 ? dto.Scopes : new List<string> { "llm.chat" });

        var apiKey = new ApiKey
        {
            ApplicationId = app.Id,
            KeyPrefix = prefix,
            KeyHash = ApiKeyHasher.Hash(plaintext),
            Scopes = string.Join(',', scopes),
            LocalOnly = dto.LocalOnly,
            ExpiresAt = dto.ExpiresAt,
        };

        _db.ApiKeys.Add(apiKey);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new CreateApiKeyResponseDto
        {
            Id = apiKey.Id,
            ApiKey = plaintext,
            KeyPrefix = prefix,
            Scopes = scopes,
        });
    }

    private void RequireBootstrapKey()
    {
        if (string.IsNullOrWhiteSpace(_adminOptions.BootstrapKey))
        {
            throw new UnauthorizedAccessException(
                "Admin bootstrap endpoints are disabled: set Admin:BootstrapKey (e.g. via the ADMIN__BOOTSTRAPKEY environment variable) to enable them.");
        }

        if (!Request.Headers.TryGetValue("X-Admin-Key", out var provided) ||
            provided != _adminOptions.BootstrapKey)
        {
            throw new UnauthorizedAccessException("Missing or invalid X-Admin-Key header.");
        }
    }
}
