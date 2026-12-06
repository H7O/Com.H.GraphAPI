using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Com.H.GraphAPI.Mail;

/// <summary>Graph message importance.</summary>
public enum MailImportance
{
    /// <summary>Low importance.</summary>
    Low,
    /// <summary>Normal importance. The Graph default.</summary>
    Normal,
    /// <summary>High importance.</summary>
    High
}

/// <summary>
/// An email sent through the Microsoft Graph <c>sendMail</c> endpoint.
/// </summary>
/// <remarks>
/// A <see cref="Message"/> is a mutable builder: set the properties, then call
/// <see cref="SendAsync(string?, CancellationToken)"/>. Sending does not modify the
/// message, so the same instance can be sent more than once.
/// </remarks>
public class Message
{
    /// <summary>Graph v1.0 endpoint, used when <see cref="GraphApiBaseAddress"/> is not set.</summary>
    public const string DefaultGraphApiBaseAddress = "https://graph.microsoft.com/v1.0";

    /// <summary>
    /// Graph's documented request-size ceiling for <c>sendMail</c>: 4 MB including the
    /// base64-expanded attachments.
    /// </summary>
    public const int GraphSendMailRequestSizeLimit = 4 * 1024 * 1024;

    private static readonly Lazy<HttpClient> _defaultHttpClient =
        new(() => new HttpClient(), LazyThreadSafetyMode.ExecutionAndPublication);

    private static HttpClient? _sharedHttpClientOverride;

    private static readonly JsonWriterOptions _jsonWriterOptions = new()
    {
        // The payload is an HTTP request body, never embedded in an HTML page, so there is
        // no reason to \uXXXX-escape '<', '>', '&' or non-ASCII. Relaxed escaping still
        // escapes everything JSON actually requires ('"', '\', control characters) and
        // keeps Arabic / accented text as literal UTF-8 instead of tripling its size.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false
    };

    /// <summary>
    /// The <see cref="System.Net.Http.HttpClient"/> used when a message does not supply its
    /// own via <see cref="HttpClient"/>.
    /// </summary>
    /// <remarks>
    /// One client is shared across every send, deliberately. <see cref="HttpClient"/> is
    /// designed to be long-lived; constructing one per message leaks a connection pool each
    /// time and exhausts sockets under load, because the underlying TCP connections sit in
    /// TIME_WAIT well after the object is collected. Assign your own here to configure
    /// timeouts, proxies or a custom handler process-wide.
    /// </remarks>
    public static HttpClient SharedHttpClient
    {
        get => _sharedHttpClientOverride ?? _defaultHttpClient.Value;
        set => _sharedHttpClientOverride = value ?? throw new ArgumentNullException(nameof(value));
    }

    #region properties

    /// <summary>Subject line. Carriage returns and line feeds are collapsed to spaces.</summary>
    public string? Subject { get; set; }

    /// <summary>
    /// Mailbox the message is sent from. Required, and must be a well-formed address —
    /// it identifies the mailbox in the request URL (<c>/users/{From}/sendMail</c>).
    /// </summary>
    public string? From { get; set; }

    /// <summary>Message body. HTML unless <see cref="DisableHtmlBody"/> is set.</summary>
    public string? Body { get; set; }

    /// <summary>Whether Graph keeps a copy in the sender's Sent Items. Default: <see langword="false"/>.</summary>
    public bool SaveToSentItems { get; set; }

    /// <summary>
    /// Called during send to obtain an access token, when one was not passed to
    /// <see cref="SendAsync(string?, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// Prefer <see cref="GetAccessTokenAsyncDelegate"/> when acquiring the token involves
    /// I/O — this one runs synchronously and will block the sending thread.
    /// </remarks>
    public Func<string>? GetAccessTokenDelegate { get; set; }

    /// <summary>
    /// Asynchronous counterpart to <see cref="GetAccessTokenDelegate"/>, taking precedence
    /// over it when both are set.
    /// </summary>
    public Func<CancellationToken, Task<string>>? GetAccessTokenAsyncDelegate { get; set; }

    /// <summary>Primary recipients.</summary>
    public List<string> To { get; private set; } = new();

    /// <summary>Carbon-copy recipients.</summary>
    public List<string> Cc { get; private set; } = new();

    /// <summary>Blind carbon-copy recipients.</summary>
    public List<string> Bcc { get; private set; } = new();

    /// <summary>Addresses replies should go to. Optional.</summary>
    public List<string> ReplyTo { get; private set; } = new();

    /// <summary>Graph endpoint root. Defaults to <see cref="DefaultGraphApiBaseAddress"/>.</summary>
    public string GraphApiBaseAddress { get; set; } = DefaultGraphApiBaseAddress;

    /// <summary>Message importance. Only sent when it differs from <see cref="MailImportance.Normal"/>.</summary>
    public MailImportance Importance { get; set; } = MailImportance.Normal;

    /// <summary>
    /// Sends the body as plain text rather than HTML. Default: <see langword="false"/>.
    /// </summary>
    public bool DisableHtmlBody { get; set; }

    /// <summary>
    /// When <see langword="true"/>, a non-success response throws
    /// <see cref="GraphApiException"/> (carrying Graph's error body) instead of being
    /// returned for the caller to inspect. Default: <see langword="false"/>.
    /// </summary>
    public bool ThrowOnFailure { get; set; }

    /// <summary>
    /// Payload size above which sending fails locally rather than at the server. Defaults
    /// to <see cref="GraphSendMailRequestSizeLimit"/>; set to 0 to send regardless of size
    /// and let Graph decide.
    /// </summary>
    /// <remarks>
    /// Graph caps a <c>sendMail</c> request at 4 MB. Larger mail needs the draft +
    /// upload-session flow, which this type does not implement. Checking locally turns an
    /// opaque <c>413</c> into a message that says which limit was hit and by how much.
    /// </remarks>
    public int MaxRequestSizeBytes { get; set; } = GraphSendMailRequestSizeLimit;

    /// <summary>
    /// Client used for this message, overriding <see cref="SharedHttpClient"/>. Mainly a
    /// seam for tests and for callers using <c>IHttpClientFactory</c>.
    /// </summary>
    public HttpClient? HttpClient { get; set; }

    /// <summary>Files attached to the message.</summary>
    public MailAttachmentCollection Attachments { get; set; } = new();

    #endregion

    #region send

    /// <summary>
    /// Sends the message.
    /// </summary>
    /// <param name="accessToken">
    /// Bearer token. When null or blank, <see cref="GetAccessTokenAsyncDelegate"/> or
    /// <see cref="GetAccessTokenDelegate"/> is called to supply one.
    /// </param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Graph's response. Check <see cref="HttpResponseMessage.IsSuccessStatusCode"/>
    /// unless <see cref="ThrowOnFailure"/> is set.</returns>
    /// <exception cref="InvalidOperationException">
    /// <see cref="From"/> is missing, no valid recipient was supplied, or the payload
    /// exceeds <see cref="MaxRequestSizeBytes"/>.
    /// </exception>
    /// <exception cref="FormatException"><see cref="From"/> is not a well-formed address.</exception>
    /// <exception cref="ArgumentNullException">No access token could be obtained.</exception>
    /// <exception cref="GraphApiException">
    /// Graph rejected the request and <see cref="ThrowOnFailure"/> is set.
    /// </exception>
    public async Task<HttpResponseMessage> SendAsync(
        string? accessToken = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(this.From))
            throw new InvalidOperationException($"{nameof(this.From)} must be set.");

        if (!this.From.IsEmail())
            throw new FormatException($"{this.From} is not a well formed email");

        // Filter into locals. The previous version wrote the filtered lists back over To/Cc/Bcc
        // and rewrote Subject in place, which meant sending mutated the caller's message and a
        // second send saw different data than the first.
        var to = ValidRecipients(this.To);
        var cc = ValidRecipients(this.Cc);
        var bcc = ValidRecipients(this.Bcc);
        var replyTo = ValidRecipients(this.ReplyTo);

        if (to.Count == 0 && cc.Count == 0 && bcc.Count == 0)
            throw new InvalidOperationException(
                "At least one valid email should be set for either To, Cc, or Bcc");

        var payload = BuildPayload(to, cc, bcc, replyTo);

        if (this.MaxRequestSizeBytes > 0 && payload.Count > this.MaxRequestSizeBytes)
            throw new InvalidOperationException(
                $"The message payload is {payload.Count:N0} bytes, over the " +
                $"{this.MaxRequestSizeBytes:N0} byte limit. Graph caps a sendMail request at " +
                $"{GraphSendMailRequestSizeLimit:N0} bytes including base64-expanded " +
                $"attachments, which inflates attachment content by roughly a third. Attach " +
                $"less, or raise/disable {nameof(this.MaxRequestSizeBytes)} to send anyway.");

        accessToken = await ResolveAccessTokenAsync(accessToken, cancellationToken)
            .ConfigureAwait(false);

        var requestUri = BuildRequestUri();

        using var content = new ByteArrayContent(payload.Array!, payload.Offset, payload.Count);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = content
        };
        // The Authorization header goes on the request, not on the client's DefaultRequestHeaders
        // as it used to. A shared client with a per-message default header is a data race: two
        // concurrent sends would overwrite each other's token.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var client = this.HttpClient ?? SharedHttpClient;

        // Left on the default ResponseContentRead rather than ResponseHeadersRead: sendMail
        // answers with an empty 202 or a small JSON error, so buffering costs nothing, and a
        // caller who only checks IsSuccessStatusCode without disposing the response — which
        // the previous fully-buffered behaviour let them get away with — would otherwise hold
        // a connection open until the finalizer ran.
        var response = await client
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        if (this.ThrowOnFailure && !response.IsSuccessStatusCode)
        {
            string? body = null;
            try
            {
                body = await response.Content.ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The status code is the useful part; never let reading the body for a nicer
                // error message replace the error itself.
            }

            var statusCode = response.StatusCode;
            response.Dispose();
            throw new GraphApiException(statusCode, body, requestUri);
        }

        return response;
    }

    /// <summary>
    /// Blocking wrapper over <see cref="SendAsync(string?, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// Prefer the async overload. This one is safe to call from a UI or classic ASP.NET
    /// thread — the whole async path uses <c>ConfigureAwait(false)</c>, so no continuation
    /// needs the captured synchronization context — but it still ties up a thread for the
    /// duration of a network round trip.
    /// </remarks>
    public HttpResponseMessage Send(
        string? accessToken = null, CancellationToken cancellationToken = default)
        => this.SendAsync(accessToken, cancellationToken).GetAwaiter().GetResult();

    #endregion

    #region payload

    /// <summary>
    /// Serialises the message into the Graph <c>sendMail</c> request body.
    /// </summary>
    /// <remarks>
    /// Written through <see cref="Utf8JsonWriter"/> rather than string interpolation. The
    /// old hand-built JSON broke on any quote, backslash or newline in the subject, body or
    /// an attachment name — which for an HTML body meant essentially every message
    /// containing a link or a styled tag — and let those values inject arbitrary payload
    /// fields. Writing UTF-8 directly also skips the UTF-16 intermediate string, which for
    /// base64 attachments was the largest allocation in the send path.
    /// </remarks>
    private ArraySegment<byte> BuildPayload(
        List<string> to, List<string> cc, List<string> bcc, List<string> replyTo)
    {
        var buffer = new MemoryStream();

        using (var writer = new Utf8JsonWriter(buffer, _jsonWriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("message");

            writer.WriteString("subject", CollapseNewLines(this.Subject) ?? string.Empty);

            writer.WriteStartObject("body");
            writer.WriteString("contentType", this.DisableHtmlBody ? "text" : "html");
            writer.WriteString("content", this.Body ?? string.Empty);
            writer.WriteEndObject();

            WriteRecipients(writer, "toRecipients", to);
            WriteRecipients(writer, "ccRecipients", cc);
            WriteRecipients(writer, "bccRecipients", bcc);
            WriteRecipients(writer, "replyTo", replyTo);

            if (this.Importance != MailImportance.Normal)
            {
                writer.WriteString(
                    "importance", this.Importance == MailImportance.High ? "high" : "low");
            }

            WriteAttachments(writer);

            writer.WriteEndObject(); // message

            // A real boolean. The old payload sent the string "true"/"false", which Graph
            // tolerates but is not what the schema asks for.
            writer.WriteBoolean("saveToSentItems", this.SaveToSentItems);

            writer.WriteEndObject();
        }

        return buffer.TryGetBuffer(out var segment)
            ? segment
            : new ArraySegment<byte>(buffer.ToArray());
    }

    private static void WriteRecipients(
        Utf8JsonWriter writer, string propertyName, List<string> addresses)
    {
        if (addresses.Count == 0) return;

        writer.WriteStartArray(propertyName);
        foreach (var address in addresses)
        {
            writer.WriteStartObject();
            writer.WriteStartObject("emailAddress");
            writer.WriteString("address", address);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private void WriteAttachments(Utf8JsonWriter writer)
    {
        if (this.Attachments is null || this.Attachments.Count == 0) return;

        writer.WriteStartArray("attachments");
        foreach (var attachment in this.Attachments)
        {
            writer.WriteStartObject();
            writer.WriteString("@odata.type", "#microsoft.graph.fileAttachment");
            writer.WriteString("name", attachment.FileName);

            if (!string.IsNullOrWhiteSpace(attachment.ContentType))
                writer.WriteString("contentType", attachment.ContentType);

            if (attachment.IsInline)
            {
                writer.WriteBoolean("isInline", true);
                if (!string.IsNullOrWhiteSpace(attachment.ContentId))
                    writer.WriteString("contentId", attachment.ContentId);
            }

            // Base64-encodes straight into the UTF-8 output buffer — no intermediate
            // base64 string, and no UTF-16 copy of it.
            writer.WriteBase64String("contentBytes", attachment.Content);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    #endregion

    #region helpers

    private string BuildRequestUri()
    {
        var baseAddress = string.IsNullOrWhiteSpace(this.GraphApiBaseAddress)
            ? DefaultGraphApiBaseAddress
            : this.GraphApiBaseAddress.TrimEnd('/');

        // Percent-encode the mailbox. Guest UPNs contain '#' (user_contoso.com#EXT#@tenant
        // .onmicrosoft.com); unencoded, everything from the '#' onwards is treated as a URL
        // fragment and never reaches the server, so sending as a guest silently hit the
        // wrong mailbox.
        return $"{baseAddress}/users/{Uri.EscapeDataString(this.From!)}/sendMail";
    }

    private async Task<string> ResolveAccessTokenAsync(
        string? accessToken, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(accessToken)) return accessToken!;

        if (this.GetAccessTokenAsyncDelegate is not null)
        {
            accessToken = await this.GetAccessTokenAsyncDelegate(cancellationToken)
                .ConfigureAwait(false);
        }
        else if (this.GetAccessTokenDelegate is not null)
        {
            accessToken = this.GetAccessTokenDelegate();
        }

        if (string.IsNullOrWhiteSpace(accessToken))
            throw new ArgumentNullException(
                nameof(accessToken),
                "accessToken is null or empty. Please provide a valid access token.");

        return accessToken!;
    }

    /// <summary>
    /// Keeps only well-formed addresses. Malformed entries are dropped rather than
    /// throwing, matching long-standing behaviour — but the caller's list is left alone.
    /// </summary>
    private static List<string> ValidRecipients(List<string>? source)
    {
        if (source is null || source.Count == 0) return new List<string>();

        var result = new List<string>(source.Count);
        foreach (var address in source)
            if (address.IsEmail()) result.Add(address);

        return result;
    }

    /// <summary>
    /// Collapses each run of CR/LF into a single space. A raw newline in a subject is both
    /// invalid in a mail header and a header-injection vector.
    /// </summary>
    private static string? CollapseNewLines(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (value!.IndexOf('\r') < 0 && value.IndexOf('\n') < 0) return value;

        var sb = new StringBuilder(value.Length);
        bool inNewLineRun = false;
        foreach (var ch in value)
        {
            if (ch is '\r' or '\n')
            {
                if (!inNewLineRun) sb.Append(' ');
                inNewLineRun = true;
                continue;
            }
            inNewLineRun = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    #endregion
}
