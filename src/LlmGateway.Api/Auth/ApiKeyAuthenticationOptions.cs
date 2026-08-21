using Microsoft.AspNetCore.Authentication;

namespace LlmGateway.Api.Auth;

public sealed class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    public const string SchemeName = "ApiKey";
}
