using System.Security.Claims;
using LlmGateway.Contracts.Abstractions;

namespace LlmGateway.Api.Auth;

public static class ClientContextFactory
{
    public static ClientContext FromPrincipal(ClaimsPrincipal principal)
    {
        var applicationId = principal.FindFirstValue(GatewayClaimTypes.ApplicationId)
                             ?? throw new InvalidOperationException("Authenticated principal is missing application id claim.");

        var localOnly = bool.TryParse(principal.FindFirstValue(GatewayClaimTypes.LocalOnly), out var lo) && lo;
        var scopes = principal.FindAll(GatewayClaimTypes.Scope).Select(c => c.Value).ToArray();

        return new ClientContext
        {
            ApplicationId = applicationId,
            Scopes = scopes,
            LocalOnly = localOnly,
        };
    }
}
