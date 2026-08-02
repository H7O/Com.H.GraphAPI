# Com.H.GraphAPI

Simplified way to use Microsoft Graph API in .NET applications. In its current form it
supports app-only authentication and sending email.

Kindly visit the project's github page for documentation
[https://github.com/H7O/Com.H.GraphAPI](https://github.com/H7O/Com.H.GraphAPI)

A single package multi-targets `netstandard2.0`, `net8.0`, `net9.0` and `net10.0`, so it
covers .NET Framework 4.6.1+ (via .NET Standard 2.0) as well as .NET 8 and later. Earlier
releases shipped as two separate lines; from 10.0.0 there is just one package.

## Installation

### Nuget

```bash
Install-Package Com.H.GraphAPI
```

### .NET CLI

```bash
dotnet add package Com.H.GraphAPI
```

On .NET Framework, also reference the `System.Net.Http` assembly — SDK-style projects
don't do it by default:

```xml
<ItemGroup>
  <Reference Include="System.Net.Http" />
</ItemGroup>
```

## Usage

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

// add content directly
msg.Attachments.AddContent("direct content test", "test2.txt");

// read from an IO Stream
using (var fs = new FileStream(@"c:\temp\email\test3.txt", FileMode.Open, FileAccess.Read))
{
    await msg.Attachments.AddAsync(fs, "test3.txt");
    // the stream can be safely closed here as it is read immediately.
}

using var result = await msg.SendAsync(accessToken);
// Synchronous Send(...) is also available.

Console.WriteLine(result.IsSuccessStatusCode
    ? "Email sent successfully"
    : "Email failed to send");
```

To re-use an access token across messages, set `GetAccessTokenAsyncDelegate` (or the
synchronous `GetAccessTokenDelegate`) and return a token you're already holding — it is
called during send only when no token was passed in.

For failure details, set `msg.ThrowOnFailure = true` and catch `GraphApiException`, which
carries Graph's status code and error body.

## Upgrading from 2.0.0.x

10.0.0 fixes payload corruption when a subject, body or attachment name contained a quote,
backslash or newline; adds `CancellationToken` support; shares one `HttpClient` instead of
creating one per send; and stops mutating the message while sending. See the GitHub page
for the full list, including the handful of breaking changes.
