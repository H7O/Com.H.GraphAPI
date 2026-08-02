using System.Globalization;
using System.Text.RegularExpressions;

namespace Com.H.GraphAPI.Mail;

/// <summary>
/// Email address validation, following the approach documented at
/// https://docs.microsoft.com/en-us/dotnet/standard/base-types/how-to-verify-that-strings-are-in-valid-email-format
/// </summary>
public static partial class MailExtensions
{
#if NET8_0_OR_GREATER
    // Source-generated on the modern targets: the matcher is emitted at compile time, so
    // there is no pattern parsing or Reflection.Emit at run time, and it survives trimming.
    [GeneratedRegex(@"(@)(.+)$", RegexOptions.None, 200)]
    private static partial Regex DomainRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.IgnoreCase, 250)]
    private static partial Regex EmailRegex();
#else
    // netstandard2.0 has no regex source generator, so build the two instances once and
    // reuse them rather than re-parsing the pattern on every call, as the static
    // Regex helpers effectively did before.
    private static readonly Regex _domainRegex =
        new Regex(@"(@)(.+)$", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    private static readonly Regex _emailRegex =
        new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    private static Regex DomainRegex() => _domainRegex;
    private static Regex EmailRegex() => _emailRegex;
#endif

    private static string DomainMapper(Match match)
    {
        // Use IdnMapping to convert Unicode domain names to their ASCII (punycode) form.
        // Throws ArgumentException on an invalid domain, which IsEmail treats as "not an email".
        var idn = new IdnMapping();
        string domainName = idn.GetAscii(match.Groups[2].Value);
        return match.Groups[1].Value + domainName;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="email"/> is a well-formed email
    /// address. Internationalised domain names are normalised to punycode before matching,
    /// so <c>user@münchen.de</c> is accepted.
    /// </summary>
    /// <remarks>
    /// This is a shape check, not a deliverability check — it cannot tell you whether the
    /// mailbox exists.
    /// </remarks>
    public static bool IsEmail(this string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;

        string normalised;
        try
        {
            // Normalise the domain part.
            normalised = DomainRegex().Replace(email!, DomainMapper);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        try
        {
            return EmailRegex().IsMatch(normalised);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
