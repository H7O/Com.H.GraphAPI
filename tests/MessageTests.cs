using System.Net;
using System.Text;
using System.Text.Json;
using Com.H.GraphAPI;
using Com.H.GraphAPI.Mail;

namespace Tests;

public class MessageTests
{
    private const string Token = "test-access-token";

    private static Message CreateMessage(CapturingHandler handler)
    {
        var message = new Message
        {
            From = "sender@example.com",
            Subject = "subject",
            Body = "body",
            HttpClient = handler.CreateClient()
        };
        message.To.Add("recipient@example.com");
        return message;
    }

    // ---------------------------------------------------------------------------------
    // Payload correctness. The previous implementation pasted values straight into a JSON
    // string literal, so any of these produced a malformed request or let the value inject
    // its own payload fields.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Payload_IsValidJson_WhenSubjectContainsQuotesAndBackslashes()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Subject = @"Q3 ""final"" report \ revision";

        await message.SendAsync(Token);

        // Parsing is itself the assertion: the old string-interpolated payload was not
        // parseable at all once a quote appeared.
        Assert.Equal(
            @"Q3 ""final"" report \ revision",
            handler.GraphMessage().GetProperty("subject").GetString());
    }

    [Fact]
    public async Task Payload_RoundTripsHtmlBodyWithQuotedAttributes()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Body = "<a href=\"https://example.com/?a=1&b=2\" class='x'>click</a>";

        await message.SendAsync(Token);

        var body = handler.GraphMessage().GetProperty("body");
        Assert.Equal("html", body.GetProperty("contentType").GetString());
        Assert.Equal(
            "<a href=\"https://example.com/?a=1&b=2\" class='x'>click</a>",
            body.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Payload_CannotBeInjectedThroughSubject()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        // Under the old implementation this closed the subject string and appended a real
        // payload field, letting caller data become part of the Graph request.
        message.Subject = @""",""saveToSentItems"":""true"",""x"":""";
        message.SaveToSentItems = false;

        await message.SendAsync(Token);

        Assert.False(handler.Json().GetProperty("saveToSentItems").GetBoolean());
        Assert.Equal(
            @""",""saveToSentItems"":""true"",""x"":""",
            handler.GraphMessage().GetProperty("subject").GetString());
    }

    [Fact]
    public async Task Payload_RoundTripsNonAsciiText()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Subject = "تقرير الربع الثالث — café";

        await message.SendAsync(Token);

        Assert.Equal(
            "تقرير الربع الثالث — café",
            handler.GraphMessage().GetProperty("subject").GetString());
        Assert.Equal("application/json; charset=utf-8", handler.ContentType);
    }

    [Fact]
    public async Task SaveToSentItems_IsSerialisedAsJsonBoolean()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.SaveToSentItems = true;

        await message.SendAsync(Token);

        var property = handler.Json().GetProperty("saveToSentItems");
        Assert.Equal(JsonValueKind.True, property.ValueKind);
    }

    [Fact]
    public async Task Payload_OmitsEmptyRecipientCollections()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);

        await message.SendAsync(Token);

        var graphMessage = handler.GraphMessage();
        Assert.True(graphMessage.TryGetProperty("toRecipients", out _));
        Assert.False(graphMessage.TryGetProperty("ccRecipients", out _));
        Assert.False(graphMessage.TryGetProperty("bccRecipients", out _));
        Assert.False(graphMessage.TryGetProperty("replyTo", out _));
        Assert.False(graphMessage.TryGetProperty("attachments", out _));
    }

    [Fact]
    public async Task Payload_WritesEveryRecipientCollection()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.To.Add("second@example.com");
        message.Cc.Add("cc@example.com");
        message.Bcc.Add("bcc@example.com");
        message.ReplyTo.Add("reply@example.com");

        await message.SendAsync(Token);

        var graphMessage = handler.GraphMessage();
        Assert.Equal(
            new[] { "recipient@example.com", "second@example.com" }, Addresses(graphMessage, "toRecipients"));
        Assert.Equal(new[] { "cc@example.com" }, Addresses(graphMessage, "ccRecipients"));
        Assert.Equal(new[] { "bcc@example.com" }, Addresses(graphMessage, "bccRecipients"));
        Assert.Equal(new[] { "reply@example.com" }, Addresses(graphMessage, "replyTo"));
    }

    [Fact]
    public async Task Body_IsSentAsTextWhenHtmlDisabled()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.DisableHtmlBody = true;

        await message.SendAsync(Token);

        Assert.Equal("text", handler.GraphMessage().GetProperty("body").GetProperty("contentType").GetString());
    }

    [Theory]
    [InlineData(MailImportance.High, "high")]
    [InlineData(MailImportance.Low, "low")]
    public async Task Importance_IsWrittenWhenNotNormal(MailImportance importance, string expected)
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Importance = importance;

        await message.SendAsync(Token);

        Assert.Equal(expected, handler.GraphMessage().GetProperty("importance").GetString());
    }

    [Fact]
    public async Task Importance_IsOmittedWhenNormal()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);

        await message.SendAsync(Token);

        Assert.False(handler.GraphMessage().TryGetProperty("importance", out _));
    }

    [Fact]
    public async Task Subject_CollapsesEachRunOfNewLinesIntoOneSpace()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Subject = "line one\r\nline two\nline three";

        await message.SendAsync(Token);

        Assert.Equal(
            "line one line two line three",
            handler.GraphMessage().GetProperty("subject").GetString());
    }

    // ---------------------------------------------------------------------------------
    // Attachments
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Attachment_ContentRoundTripsThroughBase64()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        var bytes = new byte[] { 0x00, 0x01, 0xFE, 0xFF, 0x42 };
        message.Attachments.AddContent(bytes, "payload.bin");

        await message.SendAsync(Token);

        var attachment = handler.GraphMessage().GetProperty("attachments")[0];
        Assert.Equal("#microsoft.graph.fileAttachment", attachment.GetProperty("@odata.type").GetString());
        Assert.Equal("payload.bin", attachment.GetProperty("name").GetString());
        Assert.Equal(bytes, Convert.FromBase64String(attachment.GetProperty("contentBytes").GetString()!));
    }

    [Fact]
    public async Task Attachment_FileNameWithQuotesIsEscapedNotCorrupting()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Attachments.AddContent("hello", "placeholder.txt");
        // Add-time validation rejects quotes, but FileName is settable, so the serialiser
        // still has to escape whatever ends up here rather than trusting the guard upstream.
        message.Attachments[0].FileName = @"report ""final"".txt";

        await message.SendAsync(Token);

        var attachment = handler.GraphMessage().GetProperty("attachments")[0];
        Assert.Equal(@"report ""final"".txt", attachment.GetProperty("name").GetString());
        Assert.Equal("hello", Encoding.UTF8.GetString(
            Convert.FromBase64String(attachment.GetProperty("contentBytes").GetString()!)));
    }

    [Fact]
    public async Task Attachment_FileNameRoundTripsApostrophesAndNonAscii()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Attachments.AddContent("hello", "rapport 'final' — café.txt");

        await message.SendAsync(Token);

        Assert.Equal(
            "rapport 'final' — café.txt",
            handler.GraphMessage().GetProperty("attachments")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Attachment_InlineWritesContentIdAndFlag()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.Attachments.AddContent("img", "logo.png");
        message.Attachments[0].IsInline = true;
        message.Attachments[0].ContentId = "logo";
        message.Attachments[0].ContentType = "image/png";

        await message.SendAsync(Token);

        var attachment = handler.GraphMessage().GetProperty("attachments")[0];
        Assert.True(attachment.GetProperty("isInline").GetBoolean());
        Assert.Equal("logo", attachment.GetProperty("contentId").GetString());
        Assert.Equal("image/png", attachment.GetProperty("contentType").GetString());
    }

    // ---------------------------------------------------------------------------------
    // The message is a builder, not a one-shot: sending must leave it untouched.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Send_DoesNotMutateTheMessage()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.To.Add("not-an-email");
        message.Subject = "line one\r\nline two";

        await message.SendAsync(Token);

        // The old implementation overwrote To with the filtered list and rewrote Subject in
        // place, so the caller's message quietly changed shape as a side effect of sending.
        Assert.Equal(2, message.To.Count);
        Assert.Contains("not-an-email", message.To);
        Assert.Equal("line one\r\nline two", message.Subject);
    }

    [Fact]
    public async Task Send_IsRepeatableWithAnIdenticalPayload()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.To.Add("not-an-email");

        await message.SendAsync(Token);
        var first = handler.RequestBody;

        await message.SendAsync(Token);
        var second = handler.RequestBody;

        Assert.Equal(first, second);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Send_DropsMalformedRecipientsFromThePayload()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.To.Add("not-an-email");

        await message.SendAsync(Token);

        Assert.Equal(new[] { "recipient@example.com" }, Addresses(handler.GraphMessage(), "toRecipients"));
    }

    // ---------------------------------------------------------------------------------
    // Request shape
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task RequestUri_PercentEncodesGuestUserPrincipalNames()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        // A B2B guest's UPN contains '#'. Unencoded, everything from there on is a URL
        // fragment and never reaches the server.
        message.From = "user_contoso.com#EXT#@tenant.onmicrosoft.com";

        await message.SendAsync(Token);

        Assert.Equal(
            "https://graph.microsoft.com/v1.0/users/" +
            "user_contoso.com%23EXT%23%40tenant.onmicrosoft.com/sendMail",
            handler.RequestUri);
    }

    [Fact]
    public async Task RequestUri_TrimsTrailingSlashFromBaseAddress()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.GraphApiBaseAddress = "https://graph.microsoft.com/beta/";

        await message.SendAsync(Token);

        Assert.Equal(
            "https://graph.microsoft.com/beta/users/sender%40example.com/sendMail",
            handler.RequestUri);
    }

    [Fact]
    public async Task Authorization_IsSetPerRequestNotOnTheSharedClient()
    {
        var handler = new CapturingHandler();
        var client = handler.CreateClient();
        var message = CreateMessage(handler);
        message.HttpClient = client;

        await message.SendAsync(Token);

        Assert.Equal($"Bearer {Token}", handler.AuthorizationHeader);
        // Putting the token on DefaultRequestHeaders — as the previous version did — races
        // between concurrent sends sharing one client.
        Assert.Null(client.DefaultRequestHeaders.Authorization);
    }

    // ---------------------------------------------------------------------------------
    // Token acquisition
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task AccessToken_FallsBackToTheSynchronousDelegate()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.GetAccessTokenDelegate = () => "from-sync-delegate";

        await message.SendAsync();

        Assert.Equal("Bearer from-sync-delegate", handler.AuthorizationHeader);
    }

    [Fact]
    public async Task AccessToken_PrefersTheAsynchronousDelegate()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.GetAccessTokenDelegate = () => "from-sync-delegate";
        message.GetAccessTokenAsyncDelegate = _ => Task.FromResult("from-async-delegate");

        await message.SendAsync();

        Assert.Equal("Bearer from-async-delegate", handler.AuthorizationHeader);
    }

    [Fact]
    public async Task AccessToken_ExplicitArgumentWinsOverAnyDelegate()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.GetAccessTokenDelegate = () => "from-delegate";

        await message.SendAsync("explicit");

        Assert.Equal("Bearer explicit", handler.AuthorizationHeader);
    }

    [Fact]
    public async Task AccessToken_ThrowsWhenNoneCanBeObtained()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);

        await Assert.ThrowsAsync<ArgumentNullException>(() => message.SendAsync());
        Assert.Equal(0, handler.CallCount);
    }

    // ---------------------------------------------------------------------------------
    // Validation and failure handling
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Send_ThrowsWhenFromIsMissing()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.From = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => message.SendAsync(Token));
    }

    [Fact]
    public async Task Send_ThrowsWhenFromIsMalformed()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.From = "not-an-email";

        await Assert.ThrowsAsync<FormatException>(() => message.SendAsync(Token));
    }

    [Fact]
    public async Task Send_ThrowsWhenNoRecipientIsValid()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.To.Clear();
        message.To.Add("not-an-email");

        await Assert.ThrowsAsync<InvalidOperationException>(() => message.SendAsync(Token));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Send_ThrowsBeforeTheNetworkWhenPayloadExceedsTheLimit()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.MaxRequestSizeBytes = 512;
        message.Attachments.AddContent(new byte[4096], "big.bin");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => message.SendAsync(Token));

        Assert.Contains("512", exception.Message);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Send_SkipsTheSizeCheckWhenTheLimitIsZero()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        message.MaxRequestSizeBytes = 0;
        message.Attachments.AddContent(new byte[4096], "big.bin");

        var response = await message.SendAsync(Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Send_DefaultLimitMatchesTheDocumentedGraphCeiling()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);

        Assert.Equal(4 * 1024 * 1024, message.MaxRequestSizeBytes);
        Assert.Equal(Message.GraphSendMailRequestSizeLimit, message.MaxRequestSizeBytes);

        await message.SendAsync(Token);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Send_ReturnsTheFailureResponseByDefault()
    {
        var handler = new CapturingHandler
        {
            StatusCode = HttpStatusCode.BadRequest,
            ResponseBody = """{"error":{"code":"ErrorInvalidUser"}}"""
        };
        var message = CreateMessage(handler);

        var response = await message.SendAsync(Token);

        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Send_ThrowsWithGraphsErrorBodyWhenThrowOnFailureIsSet()
    {
        var handler = new CapturingHandler
        {
            StatusCode = HttpStatusCode.Forbidden,
            ResponseBody = """{"error":{"code":"ErrorAccessDenied","message":"Access is denied."}}"""
        };
        var message = CreateMessage(handler);
        message.ThrowOnFailure = true;

        var exception = await Assert.ThrowsAsync<GraphApiException>(() => message.SendAsync(Token));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
        Assert.Contains("ErrorAccessDenied", exception.ResponseBody);
        // The reason Graph rejected the send belongs in the message, not just the status line.
        Assert.Contains("Access is denied.", exception.Message);
        Assert.Contains("sendMail", exception.RequestUri);
    }

    [Fact]
    public async Task Send_HonoursCancellation()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => message.SendAsync(Token, cts.Token));
    }

    [Fact]
    public void Send_SynchronousWrapperCompletesWithoutDeadlocking()
    {
        var handler = new CapturingHandler();
        var message = CreateMessage(handler);

        using var response = message.Send(Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static string[] Addresses(JsonElement graphMessage, string propertyName)
        => graphMessage.GetProperty(propertyName)
            .EnumerateArray()
            .Select(x => x.GetProperty("emailAddress").GetProperty("address").GetString()!)
            .ToArray();
}
