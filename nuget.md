# Com.H.GraphAPI

Simplified way to use Microsoft Graph API in .NET applications. In its current form it
supports app-only authentication and sending email.

- **Authentication** — `Com.H.GraphAPI.Identity.GIExtensions`, OAuth 2.0 client credentials
  (app-only, no signed-in user), wrapping MSAL.
- **Email** — `Com.H.GraphAPI.Mail.Message`, posting to the Graph `sendMail` endpoint.

Kindly visit the project's github page for full documentation
[https://github.com/H7O/Com.H.GraphAPI](https://github.com/H7O/Com.H.GraphAPI)

A single package multi-targets `netstandard2.0`, `net8.0`, `net9.0`, `net10.0` and
`net11.0`. That covers .NET 8 and later, and — through .NET Standard 2.0 — .NET Framework
4.6.2+ (4.7.2 or later recommended). Earlier releases of this package shipped as two
separate lines; from version 10.0.0 there is just one package, and its major version
follows the .NET generation.

Sending requires an app registration with the **`Mail.Send` application permission** and
admin consent granted.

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

// read from a file path
msg.Attachments.Add(@"c:\temp\email\test1.txt");

// add content directly
msg.Attachments.AddContent("direct content test", "test2.txt");

// read from an IO Stream
using (var fs = new FileStream(@"c:\temp\email\test3.txt", FileMode.Open, FileAccess.Read))
{
    await msg.Attachments.AddAsync(fs, "test3.txt");
    // the stream can be safely closed here as it is read immediately.
}

using var result = await msg.SendAsync(accessToken);

Console.WriteLine(result.IsSuccessStatusCode
    ? "Email sent successfully"
    : "Email failed to send");
```

Every async method has a synchronous counterpart — `GetAccessToken`, `Send`.

## Re-using an access token

Tokens last about an hour. Set a delegate and it is called during send, but only when no
token was passed to `SendAsync`:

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

`GIExtensions` also keeps one MSAL application per credential set, so repeated calls are
served from MSAL's token cache rather than hitting Entra ID every time.

## Error handling

```csharp
msg.ThrowOnFailure = true;   // default is false: SendAsync returns the response instead

try
{
    using var result = await msg.SendAsync(accessToken, cancellationToken);
}
catch (GraphApiException ex)      // Com.H.GraphAPI
{
    // Graph explains *why* it refused in the body, not the status line.
    Console.WriteLine($"{ex.StatusCode}: {ex.ResponseBody}");
}
```

## Supplying your own HttpClient

You don't have to do anything here — the library creates one `HttpClient` and reuses it for
every message. Swap in your own if you need a different timeout, a proxy, or
`IHttpClientFactory`:

```csharp
// used by every message from now on
Message.SharedHttpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };

// ...or just by this one message
msg.HttpClient = httpClientFactory.CreateClient("graph");
```

**If you're on .NET Framework:** mentioning `HttpClient` or `HttpResponseMessage` by name
in your own code means adding `using System.Net.Http;` to the top of that file. .NET 8 and
later add that line for you behind the scenes; .NET Framework doesn't. If the compiler says
it can't find the type `HttpClient`, that's why — and letting `var` figure out the types
avoids it entirely.

## API at a glance

**`Message`** — `From` (required) · `To` / `Cc` / `Bcc` / `ReplyTo` (`List<string>`) ·
`Subject` · `Body` · `DisableHtmlBody` · `Importance` (`Low`/`Normal`/`High`) ·
`SaveToSentItems` · `Attachments` · `GetAccessTokenDelegate` ·
`GetAccessTokenAsyncDelegate` · `ThrowOnFailure` · `MaxRequestSizeBytes` (default 4 MB,
`0` disables) · `GraphApiBaseAddress` · `HttpClient` and `static SharedHttpClient` ·
`SendAsync(accessToken?, cancellationToken?)` · `Send(accessToken?, cancellationToken?)`.

**`Message.Attachments`** (`MailAttachmentCollection`, an `IReadOnlyList<MailAttachment>`) —
`Add(filePath, fileName?)` · `Add(stream, fileName)` · `AddContent(string|byte[], fileName)` ·
`AddAsync(...)` variants of each · `Remove(fileNameOrFilePath)` · `Clear()` · `Count` ·
indexer · `TotalContentLength`. Each `MailAttachment` has `FileName`, `FilePath`,
`Content` (`byte[]`), `ContentType`, `IsInline` and `ContentId` for `cid:` inline images.

**`GIExtensions`** — `GetAccessTokenAsync` · `GetAccessTokenWithExpiryDateAsync`
(returns `(AccessToken, ExpiresOn)`) · `RequestAccessTokenAsync` (MSAL
`AuthenticationResult`) · `ClearApplicationCache()`, each with a synchronous counterpart.
All take `(clientId, clientSecret, tenantId, cancellationToken = default,
scopes = null, authorityHost = "https://login.microsoftonline.com")`.

**`MailExtensions`** — `bool IsEmail(this string?)`.

**Notes** — a `Message` is a builder, not a one-shot: sending doesn't modify it, so the
same instance can be sent repeatedly. Malformed recipients are dropped from the payload.
Graph caps `sendMail` at 4 MB including base64-expanded attachments.

## Upgrading from version 10.0.0

You don't need to change any code. Version 11.0.0 adds a build for .NET 11, and no API was
added, changed or removed.

It also asks for newer minimum versions of its dependencies: MSAL
(`Microsoft.Identity.Client`) 4.93.0, and on .NET Framework `System.Text.Json` 11.0.0.
NuGet installs both for you. If your own project file asks for an older version of one of
them, the restore stops with `NU1605: Detected package downgrade` — raise that version, or
remove the line.

## Upgrading from version 2.0.0.x

Nothing was dropped: .NET Standard 2.0 and .NET Framework 4.6.2+ are still supported.

Most of what changed for you came in version 10.0.0 of this package, the release before
this one. It fixes payload corruption when a subject, body or attachment name contained a
quote, backslash or newline; adds `CancellationToken` support; shares one `HttpClient`
instead of creating one per send; and stops mutating the message while sending. See the
GitHub page for the full list, including the handful of breaking changes.
