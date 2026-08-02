# Com.H.GraphAPI

Simplified way to use Microsoft Graph API in .NET applications. In its current form it
supports app-only authentication and sending email.

## Supported frameworks

A single package multi-targets `netstandard2.0`, `net8.0`, `net9.0` and `net10.0`, so it
covers .NET Framework 4.6.1+ (via .NET Standard 2.0) as well as .NET 8 and later.

> Earlier releases shipped as two lines — `2.0.0.x` for .NET Standard 2.0 and a separate
> one for modern .NET. From 10.0.0 there is just one package.

## Installation

### Nuget

```bash
Install-Package Com.H.GraphAPI
```

### .NET CLI

```bash
dotnet add package Com.H.GraphAPI
```

### On .NET Framework

`HttpClient` lives in a separate assembly that SDK-style .NET Framework projects don't
reference by default. Add it once:

```xml
<ItemGroup>
  <Reference Include="System.Net.Http" />
</ItemGroup>
```

## Usage

### Sample 1 — authenticate and send

```csharp
using Com.H.GraphAPI.Identity;
using Com.H.GraphAPI.Mail;

string clientId = "Your Client ID";
string clientSecret = "Your Client Secret";
string tenantId = "Your Tenant ID";

var accessToken = await GIExtensions.GetAccessTokenAsync(clientId, clientSecret, tenantId);
// Synchronous GetAccessToken(...) is also available.

var msg = new Message
{
    From = "yourName@yourCompany.com",
    Subject = "Testing MS Graph API",
    Body = "This is a test email sent via <strong>MS Graph API</strong>"
};

msg.To.Add("yourName@yourCompany.com");

// read from a file path
msg.Attachments.Add(@"c:\temp\email\test1.txt");
await msg.Attachments.AddAsync(@"c:\temp\email\test2.txt");

// add content directly
msg.Attachments.AddContent("direct content test", "test3.txt");

using var result = await msg.SendAsync(accessToken);
// Synchronous Send(...) is also available.

Console.WriteLine(result.IsSuccessStatusCode
    ? "Email sent successfully"
    : "Email failed to send");
```

### Sample 2 — re-using an access token

Tokens are valid for about an hour, so acquiring one per email is wasted round trips.
`GetAccessTokenDelegate` is called during send, letting you hand back a token you're
already holding.

```csharp
var msg = new Message
{
    From = "yourName@yourCompany.com",
    Subject = "Testing MS Graph API",
    Body = "This is a test email sent via <strong>MS Graph API</strong>"
};

msg.To.Add("yourName@yourCompany.com");

msg.GetAccessTokenAsyncDelegate = async cancellationToken =>
{
    // Return a previously issued token if it is still valid, otherwise issue a new one.
    var token = await GIExtensions.GetAccessTokenWithExpiryDateAsync(
        clientId, clientSecret, tenantId, cancellationToken);

    Console.WriteLine($"access token expires on {token.ExpiresOn}");
    return token.AccessToken;
};

// read from an IO Stream
using (var fs = new FileStream(@"c:\temp\email\test4.txt", FileMode.Open, FileAccess.Read))
{
    await msg.Attachments.AddAsync(fs, "test4.txt");
    // the stream can be safely closed here as it is read immediately.
}

using var result = await msg.SendAsync();
```

`GIExtensions` caches the underlying MSAL application per credential set, so even without
your own caching, repeated calls are served from MSAL's token cache rather than hitting
Entra ID every time. Call `GIExtensions.ClearApplicationCache()` after rotating a secret.

### Error handling

By default `SendAsync` returns Graph's response for you to inspect. Set `ThrowOnFailure`
to get a `GraphApiException` instead, carrying the status code and Graph's error body —
which is where Graph explains *why* it refused:

```csharp
msg.ThrowOnFailure = true;

try
{
    using var result = await msg.SendAsync(accessToken, cancellationToken);
}
catch (GraphApiException ex)
{
    Console.WriteLine($"{ex.StatusCode}: {ex.ResponseBody}");
}
```

### Inline images

```csharp
msg.Body = "Logo: <img src=\"cid:logo\" />";
msg.Attachments.Add(@"c:\temp\logo.png");
msg.Attachments[0].IsInline = true;
msg.Attachments[0].ContentId = "logo";
msg.Attachments[0].ContentType = "image/png";
```

### Configuring HttpClient

All messages share one `HttpClient` unless told otherwise. Replace it process-wide, or per
message:

```csharp
Message.SharedHttpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };

// or, per message / with IHttpClientFactory
msg.HttpClient = httpClientFactory.CreateClient("graph");
```

### Attachment size

Graph caps a `sendMail` request at 4 MB *including* base64-expanded attachments, which
inflates content by roughly a third. Oversized messages fail before the network with a
message naming the limit. Set `MaxRequestSizeBytes` to `0` to skip the check and let Graph
decide.

## What's new in 10.0.0

### Fixes

- **The request payload is now built with `Utf8JsonWriter` instead of string
  interpolation.** Previously any `"`, `\` or newline in the subject, body or an attachment
  name produced malformed JSON or injected arbitrary fields into the Graph request — which
  for an HTML body meant essentially any message containing a link or a styled tag. The
  payload also carried a trailing comma that strict parsers reject.
- **`HttpClient` is shared rather than constructed per send**, which used to leak a
  connection pool per message and exhaust sockets under load.
- **The bearer token goes on the request**, not on `DefaultRequestHeaders`, so concurrent
  sends can no longer overwrite each other's token.
- **`CancellationToken` is honoured.** It was previously accepted and ignored.
- **Sending no longer mutates the message.** `To`/`Cc`/`Bcc` were overwritten with their
  filtered contents and `Subject` was rewritten in place, so a second send saw different
  data than the first.
- **Guest mailboxes work.** The sender address is percent-encoded, so a UPN containing `#`
  (`user_contoso.com#EXT#@tenant.onmicrosoft.com`) is no longer truncated into a URL fragment.
- **MSAL's token cache is actually used.** A fresh confidential-client application was
  built per call, so every token request went to Entra ID.
- Attachment file-name validation no longer depends on the host OS.
- `saveToSentItems` is sent as a JSON boolean rather than a string.

### Additions

`GetAccessTokenAsyncDelegate` · `ReplyTo` · `Importance` · `ThrowOnFailure` and
`GraphApiException` · inline attachments (`IsInline`, `ContentId`, `ContentType`) ·
`MailAttachmentCollection.AddAsync` overloads and `Clear`/indexer/enumeration ·
`MaxRequestSizeBytes` · injectable `HttpClient` · custom `scopes` and `authorityHost`
(sovereign clouds) on `GIExtensions` · `GIExtensions.ClearApplicationCache()` ·
XML documentation and Source Link in the package.

### Breaking changes

- `Send`/`SendAsync` take a `CancellationToken` rather than a `CancellationToken?`.
  Passing a token still compiles; passing an explicit `null` does not.
- A missing `From` or no valid recipient throws `InvalidOperationException` instead of
  `MissingFieldException`.
- Messages over 4 MB throw locally instead of returning Graph's `413`. Set
  `MaxRequestSizeBytes = 0` for the old behaviour.
- `MailAttachment.OData` is obsolete; use `Content`, which holds the raw bytes.
- `MailAttachmentCollection.AddContent(string, string)` now accepts empty and
  whitespace-only content instead of throwing.
- `GIExtensions` methods gained optional parameters — source-compatible, but a recompile
  is needed.

## License

MIT
