# Com.H.GraphAPI

Simplified way to use Microsoft Graph API in .NET applications. In its current form it
supports app-only authentication and sending email.

- **Authentication** — `Com.H.GraphAPI.Identity.GIExtensions`, OAuth 2.0 client credentials
  (app-only, no signed-in user), wrapping MSAL.
- **Email** — `Com.H.GraphAPI.Mail.Message`, posting to the Graph `sendMail` endpoint.

## Supported frameworks

A single package multi-targets `netstandard2.0`, `net8.0`, `net9.0`, `net10.0` and
`net11.0`. That covers .NET 8 and later, and — through .NET Standard 2.0 — .NET Framework
**4.6.2+**, which is the oldest .NET Framework target the MSAL and `System.Text.Json`
dependencies ship assemblies for. 4.7.2 or later is recommended: that is where .NET
Standard 2.0 support is complete without binding-redirect friction.

> Earlier releases of this package shipped as two lines — version `2.0.0.x`, built for
> .NET Standard 2.0, and a separate one for modern .NET. From version 10.0.0 there is just
> one package, and it still carries the .NET Standard 2.0 build. Its major version follows
> the .NET generation: version 11.0.0 is the release that added the .NET 11 build.

## Azure setup

Sending requires an app registration with the **`Mail.Send` application permission**
(not the delegated one) and admin consent granted. You will need its Application (client)
ID, a client secret, and the Directory (tenant) ID.

> That permission lets the app send as *any* mailbox in the tenant. Scope it down with an
> [application access policy](https://learn.microsoft.com/en-us/graph/auth-limit-mailbox-access)
> if that is broader than you want.

## Installation

### Nuget

```bash
Install-Package Com.H.GraphAPI
```

### .NET CLI

```bash
dotnet add package Com.H.GraphAPI
```

That's all — there is nothing to add to your project file, on any framework.

## Quick start

```csharp
using Com.H.GraphAPI.Identity;
using Com.H.GraphAPI.Mail;

string clientId = "Your Client ID";
string clientSecret = "Your Client Secret";
string tenantId = "Your Tenant ID";

var accessToken = await GIExtensions.GetAccessTokenAsync(clientId, clientSecret, tenantId);

var msg = new Message
{
    From = "yourName@yourCompany.com",
    Subject = "Testing MS Graph API",
    Body = "This is a test email sent via <strong>MS Graph API</strong>"
};

msg.To.Add("yourName@yourCompany.com");

using var result = await msg.SendAsync(accessToken);

Console.WriteLine(result.IsSuccessStatusCode
    ? "Email sent successfully"
    : "Email failed to send");
```

Every async method has a synchronous counterpart — `GetAccessToken`, `Send` — if you
need one:

```csharp
var accessToken = GIExtensions.GetAccessToken(clientId, clientSecret, tenantId);
using var result = msg.Send(accessToken);
```

## Recipients

`To`, `Cc`, `Bcc` and `ReplyTo` are plain lists. At least one of `To`/`Cc`/`Bcc` must hold
a valid address; `From` is required and identifies the sending mailbox.

```csharp
msg.From = "sender@yourCompany.com";
msg.To.Add("first@example.com");
msg.To.Add("second@example.com");
msg.Cc.Add("manager@example.com");
msg.Bcc.Add("archive@example.com");
msg.ReplyTo.Add("no-reply@yourCompany.com");
```

Malformed addresses are dropped from the outgoing payload rather than throwing. To check
one yourself:

```csharp
if (!address.IsEmail()) { /* Com.H.GraphAPI.Mail.MailExtensions */ }
```

## Body, importance, sent items

```csharp
msg.Body = "<h1>Report</h1><p>See attached.</p>";   // HTML by default
msg.DisableHtmlBody = true;                          // ...or send as plain text
msg.Importance = MailImportance.High;                // Low | Normal (default) | High
msg.SaveToSentItems = true;                          // default is false
```

## Attachments

```csharp
// from a file path — the recipient sees the file's own name
msg.Attachments.Add(@"c:\temp\email\report.pdf");

// ...or under a different name
msg.Attachments.Add(@"c:\temp\email\report.pdf", "Q3 Report.pdf");

// from text, or from raw bytes
msg.Attachments.AddContent("direct content test", "notes.txt");
msg.Attachments.AddContent(File.ReadAllBytes(@"c:\temp\logo.png"), "logo.png");

// from a stream — read immediately, so the stream can be closed straight after
using (var fs = new FileStream(@"c:\temp\data.csv", FileMode.Open, FileAccess.Read))
{
    msg.Attachments.Add(fs, "data.csv");
}

// async variants avoid blocking a thread on file I/O
await msg.Attachments.AddAsync(@"c:\temp\email\large.pdf");
await msg.Attachments.AddAsync(stream, "data.csv", cancellationToken);

// the collection is enumerable, indexable and countable
foreach (var attachment in msg.Attachments) Console.WriteLine(attachment.FileName);
Console.WriteLine(msg.Attachments.Count);
msg.Attachments.Remove("notes.txt");   // by file name or original path, ignoring case
msg.Attachments.Clear();
```

### Inline images

```csharp
msg.Body = "Logo: <img src=\"cid:logo\" />";
msg.Attachments.Add(@"c:\temp\logo.png");
msg.Attachments[0].IsInline = true;
msg.Attachments[0].ContentId = "logo";      // matches the cid: in the body
msg.Attachments[0].ContentType = "image/png";
```

### Size

Graph caps a `sendMail` request at 4 MB *including* base64-expanded attachments, which
inflates content by roughly a third. Oversized messages throw `InvalidOperationException`
before the network, naming the limit:

```csharp
Console.WriteLine(msg.Attachments.TotalContentLength);   // raw bytes, pre-base64
msg.MaxRequestSizeBytes = 0;                             // skip the check, let Graph decide
```

Anything larger needs Graph's draft + upload-session flow, which this library does not
implement.

## Access tokens

Tokens last about an hour, so acquiring one per email is wasted round trips. Set a
delegate and it is called during send — only when no token was passed to `SendAsync`:

```csharp
msg.GetAccessTokenAsyncDelegate = async cancellationToken =>
{
    var token = await GIExtensions.GetAccessTokenWithExpiryDateAsync(
        clientId, clientSecret, tenantId, cancellationToken);

    Console.WriteLine($"access token expires on {token.ExpiresOn}");
    return token.AccessToken;
};

using var result = await msg.SendAsync();   // no token argument
```

A synchronous `GetAccessTokenDelegate` also exists; the async one wins if both are set.

You often don't need your own cache: `GIExtensions` keeps one MSAL application per
credential set, so repeated calls are served from MSAL's token cache instead of hitting
Entra ID each time. After rotating a secret, call `GIExtensions.ClearApplicationCache()`.

`RequestAccessTokenAsync` returns MSAL's full `AuthenticationResult` if you need more than
the token string.

## Error handling

By default `SendAsync` hands back Graph's response for you to inspect:

```csharp
using var result = await msg.SendAsync(accessToken);
if (!result.IsSuccessStatusCode)
    Console.WriteLine(await result.Content.ReadAsStringAsync());
```

Set `ThrowOnFailure` to get a `GraphApiException` instead, carrying the status code and
Graph's error body — which is where Graph explains *why* it refused:

```csharp
msg.ThrowOnFailure = true;

try
{
    using var result = await msg.SendAsync(accessToken, cancellationToken);
}
catch (GraphApiException ex)      // Com.H.GraphAPI
{
    Console.WriteLine($"{ex.StatusCode}: {ex.ResponseBody}");
}
```

Validation failures throw before any network call: `InvalidOperationException` for a
missing `From`, no valid recipient, or an oversized payload; `FormatException` for a
malformed `From`; `ArgumentNullException` when no access token could be obtained.

## Cancellation

```csharp
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
using var result = await msg.SendAsync(accessToken, cts.Token);
```

## Supplying your own HttpClient

You don't have to do anything here — the library creates one `HttpClient` and reuses it for
every message, which is what you want in almost every app.

Swap in your own if you need a different timeout, a proxy, or `IHttpClientFactory`:

```csharp
// used by every message from now on
Message.SharedHttpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };

// ...or just by this one message
msg.HttpClient = httpClientFactory.CreateClient("graph");
```

### One thing to know if you're on .NET Framework

If you mention `HttpClient` or `HttpResponseMessage` by name anywhere in your own code,
add this line to the top of that file:

```csharp
using System.Net.Http;
```

.NET 8 and later add that line for you behind the scenes; .NET Framework doesn't. If the
compiler says it can't find the type `HttpClient`, that's why. And if you let `var` figure
out the types for you — as the examples above do — you won't need it at all.

## Other endpoints and clouds

```csharp
msg.GraphApiBaseAddress = "https://graph.microsoft.com/beta";   // default is /v1.0

// sovereign clouds and custom scopes
var token = await GIExtensions.GetAccessTokenAsync(
    clientId, clientSecret, tenantId,
    cancellationToken: default,
    scopes: new[] { "https://graph.microsoft.us/.default" },
    authorityHost: "https://login.microsoftonline.us");
```

## API reference

### `Com.H.GraphAPI.Mail.Message`

| Member | Type | Notes |
| --- | --- | --- |
| `From` | `string?` | **Required.** Sending mailbox; must be a well-formed address. |
| `To` / `Cc` / `Bcc` | `List<string>` | At least one must hold a valid address. |
| `ReplyTo` | `List<string>` | Optional. |
| `Subject` | `string?` | CR/LF runs are collapsed to a single space. |
| `Body` | `string?` | HTML unless `DisableHtmlBody` is set. |
| `DisableHtmlBody` | `bool` | Default `false`. |
| `Importance` | `MailImportance` | `Low` / `Normal` (default) / `High`. |
| `SaveToSentItems` | `bool` | Default `false`. |
| `Attachments` | `MailAttachmentCollection` | |
| `GetAccessTokenDelegate` | `Func<string>?` | Called during send when no token is passed. |
| `GetAccessTokenAsyncDelegate` | `Func<CancellationToken, Task<string>>?` | Takes precedence over the above. |
| `ThrowOnFailure` | `bool` | Default `false`. Throws `GraphApiException` on a non-success response. |
| `MaxRequestSizeBytes` | `int` | Default 4 MB. `0` disables the pre-flight check. |
| `GraphApiBaseAddress` | `string` | Default `https://graph.microsoft.com/v1.0`. |
| `HttpClient` | `HttpClient?` | Per-message override of `SharedHttpClient`. |
| `SharedHttpClient` | `static HttpClient` | Process-wide client used when the above is null. |
| `SendAsync(string?, CancellationToken)` | `Task<HttpResponseMessage>` | Both parameters optional. |
| `Send(string?, CancellationToken)` | `HttpResponseMessage` | Blocking wrapper. |
| `DefaultGraphApiBaseAddress` | `const string` | |
| `GraphSendMailRequestSizeLimit` | `const int` | `4 * 1024 * 1024`. |

### `Com.H.GraphAPI.Mail.MailAttachmentCollection` — `IReadOnlyList<MailAttachment>`

| Member | Notes |
| --- | --- |
| `Add(string filePath, string? fileName = null)` | Reads the file immediately. |
| `AddAsync(string filePath, string? fileName = null, CancellationToken = default)` | |
| `Add(Stream stream, string fileName)` | Reads the stream immediately. |
| `AddAsync(Stream stream, string fileName, CancellationToken = default)` | |
| `AddContent(string content, string fileName)` | UTF-8 encoded. |
| `AddContent(byte[] content, string fileName)` | |
| `Remove(string fileNameOrFilePath)` | Case-insensitive; no-op when nothing matches. |
| `Clear()` / `Count` / `this[int]` | |
| `TotalContentLength` | `long`, raw bytes before base64 expansion. |
| `List` | `List<MailAttachment>`, the underlying storage. |

### `Com.H.GraphAPI.Mail.MailAttachment`

`FileName` (`string`) · `FilePath` (`string?`) · `Content` (`byte[]`) ·
`ContentType` (`string?`) · `IsInline` (`bool`) · `ContentId` (`string?`).
`OData` is obsolete — use `Content`.

### `Com.H.GraphAPI.Identity.GIExtensions`

All methods take `(string clientId, string clientSecret, string tenantId,
CancellationToken cancellationToken = default, IEnumerable<string>? scopes = null,
string authorityHost = DefaultAuthorityHost)`.

| Method | Returns |
| --- | --- |
| `GetAccessTokenAsync` / `GetAccessToken` | `string` |
| `GetAccessTokenWithExpiryDateAsync` / `GetAccessTokenWithExpiryDate` | `(string AccessToken, DateTimeOffset ExpiresOn)` |
| `RequestAccessTokenAsync` / `RequestAccessToken` | MSAL `AuthenticationResult` |
| `ClearApplicationCache()` | `void` |

Constants: `DefaultScope` (`https://graph.microsoft.com/.default`), `DefaultAuthorityHost`
(`https://login.microsoftonline.com`).

### `Com.H.GraphAPI.GraphApiException`

`StatusCode` (`HttpStatusCode`) · `ResponseBody` (`string?`) · `RequestUri` (`string?`).

### `Com.H.GraphAPI.Mail.MailExtensions`

`bool IsEmail(this string? email)` — shape check with punycode normalisation of
internationalised domains. It cannot tell you whether the mailbox exists.

## Behaviour notes

- A `Message` is a builder, not a one-shot. Sending does not modify it, so the same
  instance can be sent repeatedly.
- Malformed recipient addresses are dropped from the payload; the message's own lists are
  left untouched.
- Newlines in `Subject` are collapsed to spaces — they are invalid in a mail header and a
  header-injection vector.
- Streams and files passed to `Attachments` are read at `Add` time, not at send time.
- Empty recipient collections are omitted from the payload rather than sent as `[]`.
- The bearer token is set per request, so one `HttpClient` can safely serve concurrent
  sends with different tokens.

## Generated request payload

For reference, this is what gets `POST`ed to
`{GraphApiBaseAddress}/users/{From}/sendMail` (the mailbox is percent-encoded):

```json
{
  "message": {
    "subject": "Testing MS Graph API",
    "body": { "contentType": "html", "content": "<strong>hello</strong>" },
    "toRecipients": [ { "emailAddress": { "address": "someone@example.com" } } ],
    "ccRecipients": [ ],
    "bccRecipients": [ ],
    "replyTo": [ ],
    "importance": "high",
    "attachments": [
      {
        "@odata.type": "#microsoft.graph.fileAttachment",
        "name": "notes.txt",
        "contentType": "text/plain",
        "isInline": false,
        "contentBytes": "aGVsbG8="
      }
    ]
  },
  "saveToSentItems": false
}
```

`ccRecipients`, `bccRecipients`, `replyTo`, `attachments` and `importance` are omitted
entirely when empty or at their default.

## What's new in version 11.0.0

You don't need to change any code to upgrade from version 10.0.0. No API was added,
changed or removed, so a project that builds against 10.0.0 builds against 11.0.0 as it is.

- **A build for .NET 11.** The package now carries a `net11.0` build next to the
  `netstandard2.0`, `net8.0`, `net9.0` and `net10.0` ones, which all stay. A project on an
  earlier .NET, or on .NET Framework, gets the same build it got before. The package's
  major version is 11 because it follows the .NET generation, as version 10.0.0 did for
  .NET 10.
- **Newer minimum versions of the packages this library depends on.** MSAL
  (`Microsoft.Identity.Client`) moves from 4.87.0 to 4.93.0 on every framework. On the
  .NET Standard 2.0 build only — the one .NET Framework uses — `System.Text.Json` moves
  from 10.0.10 to 11.0.0. NuGet installs both for you, so there is normally nothing to do.

  The one case where you would notice is when your own project file asks for an older
  version of one of them. The restore then stops with
  `NU1605: Detected package downgrade`, naming the package. Raise that version in your
  project file, or remove the line and let this package bring it in.
- **Stepping into the library from a debugger no longer needs GitHub.** The source of
  every file now travels inside the package's debug symbols, so it works offline too.

## What's new in version 10.0.0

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
