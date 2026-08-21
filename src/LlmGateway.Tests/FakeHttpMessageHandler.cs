using System.Net;
using System.Text;

namespace LlmGateway.Tests;

/// <summary>Returns a fixed response body/status for every request, for provider unit tests.</summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _statusCode;
    private readonly string _responseBody;
    private readonly string _contentType;

    public HttpRequestMessage? LastRequest { get; private set; }

    public FakeHttpMessageHandler(string responseBody, HttpStatusCode statusCode = HttpStatusCode.OK, string contentType = "application/json")
    {
        _responseBody = responseBody;
        _statusCode = statusCode;
        _contentType = contentType;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        var response = new HttpResponseMessage(_statusCode)
        {
            Content = new StringContent(_responseBody, Encoding.UTF8, _contentType),
        };
        return Task.FromResult(response);
    }
}
