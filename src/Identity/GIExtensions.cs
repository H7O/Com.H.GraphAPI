using System.Collections.Concurrent;
using Microsoft.Identity.Client;

namespace Com.H.GraphAPI.Identity;

/// <summary>
/// Acquires Microsoft Graph access tokens using the OAuth 2.0 client-credentials flow
/// (app-only, no signed-in user).
/// </summary>
public static class GIExtensions
{
    /// <summary>Scope requesting every application permission granted to the app registration.</summary>
    public const string DefaultScope = "https://graph.microsoft.com/.default";

    /// <summary>Authority host for the Azure public cloud.</summary>
    public const string DefaultAuthorityHost = "https://login.microsoftonline.com";

    private static readonly string[] _defaultScopes = { DefaultScope };

    /// <summary>
    /// Confidential client applications, keyed by the credentials that built them.
    /// </summary>
    /// <remarks>
    /// This cache is the point. MSAL keeps its token cache on the application instance, so
    /// the previous code — which built a fresh <see cref="IConfidentialClientApplication"/>
    /// on every call — started from an empty cache each time and made a network round trip
    /// to Entra ID for every single token request. Reusing the instance lets
    /// <c>AcquireTokenForClient</c> serve from cache until the token is close to expiry, so
    /// a loop sending a hundred emails authenticates once instead of a hundred times.
    /// </remarks>
    private static readonly ConcurrentDictionary<AppCacheKey, IConfidentialClientApplication> _applications = new();

    private readonly struct AppCacheKey : IEquatable<AppCacheKey>
    {
        public AppCacheKey(string clientId, string clientSecret, string tenantId, string authorityHost)
        {
            this.ClientId = clientId;
            this.ClientSecret = clientSecret;
            this.TenantId = tenantId;
            this.AuthorityHost = authorityHost;
        }

        public string ClientId { get; }
        public string ClientSecret { get; }
        public string TenantId { get; }
        public string AuthorityHost { get; }

        public bool Equals(AppCacheKey other)
            => string.Equals(this.ClientId, other.ClientId, StringComparison.Ordinal)
            && string.Equals(this.ClientSecret, other.ClientSecret, StringComparison.Ordinal)
            && string.Equals(this.TenantId, other.TenantId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.AuthorityHost, other.AuthorityHost, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is AppCacheKey other && this.Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(this.ClientId);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(this.ClientSecret);
                hash = (hash * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(this.TenantId);
                hash = (hash * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(this.AuthorityHost);
                return hash;
            }
        }
    }

    /// <summary>
    /// Drops every cached confidential client application, and with it every cached token.
    /// </summary>
    /// <remarks>
    /// Worth calling after rotating a client secret: the entry built from the old secret is
    /// keyed by that secret and would otherwise linger unused for the life of the process.
    /// </remarks>
    public static void ClearApplicationCache() => _applications.Clear();

    private static IConfidentialClientApplication GetApplication(
        string clientId, string clientSecret, string tenantId, string authorityHost)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("Client ID is required.", nameof(clientId));
        if (string.IsNullOrWhiteSpace(clientSecret))
            throw new ArgumentException("Client secret is required.", nameof(clientSecret));
        if (string.IsNullOrWhiteSpace(tenantId))
            throw new ArgumentException("Tenant ID is required.", nameof(tenantId));

        var key = new AppCacheKey(clientId, clientSecret, tenantId, authorityHost);

        return _applications.GetOrAdd(key, static k =>
            ConfidentialClientApplicationBuilder.Create(k.ClientId)
                .WithAuthority($"{k.AuthorityHost.TrimEnd('/')}/{k.TenantId}/v2.0")
                .WithClientSecret(k.ClientSecret)
                .Build());
    }

    /// <summary>
    /// Acquires a token for Graph and returns MSAL's full result.
    /// </summary>
    /// <param name="clientId">Application (client) ID of the app registration.</param>
    /// <param name="clientSecret">Client secret of the app registration.</param>
    /// <param name="tenantId">Directory (tenant) ID.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="scopes">Scopes to request. Defaults to <see cref="DefaultScope"/>.</param>
    /// <param name="authorityHost">
    /// Authority host, for sovereign clouds. Defaults to <see cref="DefaultAuthorityHost"/>.
    /// </param>
    public static async Task<AuthenticationResult> RequestAccessTokenAsync(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
    {
        var application = GetApplication(clientId, clientSecret, tenantId, authorityHost);

        return await application
            .AcquireTokenForClient(scopes ?? _defaultScopes)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Blocking wrapper over
    /// <see cref="RequestAccessTokenAsync(string, string, string, CancellationToken, IEnumerable{string}, string)"/>.
    /// </summary>
    public static AuthenticationResult RequestAccessToken(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
        => RequestAccessTokenAsync(
                clientId, clientSecret, tenantId, cancellationToken, scopes, authorityHost)
            .GetAwaiter().GetResult();

    /// <summary>Acquires a token for Graph and returns just the bearer string.</summary>
    public static async Task<string> GetAccessTokenAsync(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
    {
        var authResult = await RequestAccessTokenAsync(
                clientId, clientSecret, tenantId, cancellationToken, scopes, authorityHost)
            .ConfigureAwait(false);

        return authResult.AccessToken;
    }

    /// <summary>
    /// Blocking wrapper over
    /// <see cref="GetAccessTokenAsync(string, string, string, CancellationToken, IEnumerable{string}, string)"/>.
    /// </summary>
    public static string GetAccessToken(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
        => GetAccessTokenAsync(
                clientId, clientSecret, tenantId, cancellationToken, scopes, authorityHost)
            .GetAwaiter().GetResult();

    /// <summary>
    /// Acquires a token for Graph and returns it alongside its expiry, so a caller can
    /// hold on to it and re-use it until it is close to expiring.
    /// </summary>
    public static async Task<(string AccessToken, DateTimeOffset ExpiresOn)> GetAccessTokenWithExpiryDateAsync(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
    {
        var authResult = await RequestAccessTokenAsync(
                clientId, clientSecret, tenantId, cancellationToken, scopes, authorityHost)
            .ConfigureAwait(false);

        return (authResult.AccessToken, authResult.ExpiresOn);
    }

    /// <summary>
    /// Blocking wrapper over
    /// <see cref="GetAccessTokenWithExpiryDateAsync(string, string, string, CancellationToken, IEnumerable{string}, string)"/>.
    /// </summary>
    public static (string AccessToken, DateTimeOffset ExpiresOn) GetAccessTokenWithExpiryDate(
        string clientId,
        string clientSecret,
        string tenantId,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? scopes = null,
        string authorityHost = DefaultAuthorityHost)
        => GetAccessTokenWithExpiryDateAsync(
                clientId, clientSecret, tenantId, cancellationToken, scopes, authorityHost)
            .GetAwaiter().GetResult();
}
