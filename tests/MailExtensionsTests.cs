using Com.H.GraphAPI.Mail;

namespace Tests;

public class MailExtensionsTests
{
    [Theory]
    [InlineData("user@example.com")]
    [InlineData("first.last+tag@sub.example.co.uk")]
    [InlineData("USER@EXAMPLE.COM")]
    [InlineData("user_contoso.com#EXT#@tenant.onmicrosoft.com")]
    [InlineData("user@münchen.de")]
    public void IsEmail_AcceptsWellFormedAddresses(string email)
        => Assert.True(email.IsEmail());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("no@domain")]
    [InlineData("two@at@example.com")]
    [InlineData("has space@example.com")]
    [InlineData("@example.com")]
    public void IsEmail_RejectsMalformedAddresses(string? email)
        => Assert.False(email.IsEmail());
}
