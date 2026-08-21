using LlmGateway.Api.Dtos;
using LlmGateway.Application.Routing;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.AspNetCore.Http.Extensions;

namespace LlmGateway.Api.Middleware;

/// <summary>
/// Converts unhandled exceptions into the standard gateway error envelope
/// (section 23 of the plan) instead of leaking stack traces or provider
/// internals to the client.
/// </summary>
public sealed class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var requestId = context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? Guid.NewGuid().ToString("n");
            var (status, code, message) = Classify(ex);

            _logger.LogError(ex, "Unhandled exception for {Method} {Path} [{RequestId}]",
                context.Request.Method, context.Request.GetEncodedPathAndQuery(), requestId);

            if (context.Response.HasStarted)
            {
                // Streaming response already began; nothing more we can do but close it.
                return;
            }

            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";

            await context.Response.WriteAsJsonAsync(new GatewayErrorResponseDto
            {
                Error = new GatewayErrorDto { Code = code, Message = message, RequestId = requestId },
            });
        }
    }

    private static (int Status, string Code, string Message) Classify(Exception ex) => ex switch
    {
        RoutingException routingEx => (StatusCodes.Status404NotFound, "model_not_found", routingEx.Message),
        ProviderHttpException { StatusCode: 401 or 403 } => (StatusCodes.Status502BadGateway, "provider_unavailable", "The upstream provider rejected the gateway's credentials."),
        ProviderHttpException { StatusCode: 404 } => (StatusCodes.Status404NotFound, "model_not_found", "The upstream provider does not recognize the requested model."),
        ProviderHttpException providerEx => (StatusCodes.Status502BadGateway, "provider_unavailable", $"Upstream provider '{providerEx.Provider}' returned an error."),
        TaskCanceledException or OperationCanceledException => (StatusCodes.Status504GatewayTimeout, "provider_timeout", "The upstream provider did not respond in time."),
        HttpRequestException => (StatusCodes.Status502BadGateway, "provider_unavailable", "The upstream provider could not be reached."),
        UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "forbidden", ex.Message),
        ArgumentException => (StatusCodes.Status400BadRequest, "invalid_request", ex.Message),
        _ => (StatusCodes.Status500InternalServerError, "internal_error", "An unexpected error occurred."),
    };
}
