using System.Net;
// Explicit rather than implicit: the SDK leaves System.Net.Http out of the implicit
// usings on .NET Framework, and this file is shared with the net481 test project.
using System.Net.Http;
using System.Text.Json;

namespace Tests;

/// <summary>
/// Stands in for Graph: records what the library sent and replies with whatever the test
/// asked for. Every assertion about the request payload goes through this, so the tests
/// never need network access or real credentials.
/// </summary>
internal sealed class CapturingHandler : HttpMessageHandler
{
    public HttpRequestMessage? Request { get; private set; }
    public string? RequestBody { get; private set; }
    public string? AuthorizationHeader { get; private set; }
    public string? RequestUri { get; private set; }
    public string? ContentType { get; private set; }
    public int CallCount { get; private set; }

    public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.Accepted;
    public string ResponseBody { get; set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        this.CallCount++;
        this.Request = request;
        this.RequestUri = request.RequestUri?.ToString();
        this.AuthorizationHeader = request.Headers.Authorization?.ToString();

        if (request.Content is not null)
        {
            // Read eagerly: Message.SendAsync disposes the request (and its content) as soon
            // as this returns. No CancellationToken overload here — this file is compiled
            // into the net481 test project too, where HttpContent has only the bare method.
            this.RequestBody = await request.Content.ReadAsStringAsync();
            this.ContentType = request.Content.Headers.ContentType?.ToString();
        }

        return new HttpResponseMessage(this.StatusCode)
        {
            Content = new StringContent(this.ResponseBody)
        };
    }

    /// <summary>The captured body, parsed. Fails the test if it is not valid JSON.</summary>
    public JsonElement Json()
    {
        Assert.NotNull(this.RequestBody);
        using var document = JsonDocument.Parse(this.RequestBody!);
        return document.RootElement.Clone();
    }

    /// <summary>The <c>message</c> object from the captured payload.</summary>
    public JsonElement GraphMessage() => Json().GetProperty("message");

    public HttpClient CreateClient() => new(this, disposeHandler: false);
}
