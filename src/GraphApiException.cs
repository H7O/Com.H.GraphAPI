using System.Net;

namespace Com.H.GraphAPI;

/// <summary>
/// Thrown when Microsoft Graph rejects a request and the caller opted into exceptions
/// (see <c>Message.ThrowOnFailure</c>) rather than inspecting the
/// <see cref="HttpResponseMessage"/> themselves.
/// </summary>
/// <remarks>
/// Graph puts the useful part of a failure — the error code and a human-readable reason —
/// in the response body, not the status line. That body is captured in
/// <see cref="ResponseBody"/> and folded into <see cref="Exception.Message"/>, so a failed
/// send says why instead of just "BadRequest".
/// </remarks>
public class GraphApiException : Exception
{
    /// <summary>HTTP status code Graph returned.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Raw response body, which for Graph is a JSON error object.</summary>
    public string? ResponseBody { get; }

    /// <summary>The request URI that failed.</summary>
    public string? RequestUri { get; }

    /// <inheritdoc />
    public GraphApiException(string message) : base(message) { }

    /// <inheritdoc />
    public GraphApiException(string message, Exception innerException)
        : base(message, innerException) { }

    /// <summary>
    /// Creates an exception describing a failed Graph response.
    /// </summary>
    public GraphApiException(
        HttpStatusCode statusCode, string? responseBody, string? requestUri)
        : base(BuildMessage(statusCode, responseBody, requestUri))
    {
        this.StatusCode = statusCode;
        this.ResponseBody = responseBody;
        this.RequestUri = requestUri;
    }

    private static string BuildMessage(
        HttpStatusCode statusCode, string? responseBody, string? requestUri)
    {
        var message = $"Microsoft Graph returned {(int)statusCode} ({statusCode})";
        if (!string.IsNullOrWhiteSpace(requestUri)) message += $" for {requestUri}";
        if (!string.IsNullOrWhiteSpace(responseBody)) message += $". Response: {responseBody}";
        return message;
    }
}
