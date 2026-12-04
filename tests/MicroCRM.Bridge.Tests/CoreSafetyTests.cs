using MicroCRM.Bridge;
using System.Text.Json;
using Xunit;

namespace MicroCRM.Bridge.Tests;

public sealed class CoreSafetyTests
{
    [Theory]
    [InlineData("+1 (555) 123-4567", "15551234567")]
    [InlineData("0044 20 1234 5678", "00442012345678")]
    [InlineData("(555) 123-4567", "5551234567")]
    public void Normalize_removes_non_digits(string input, string expected)
    {
        Assert.Equal(expected, PhoneTools.Normalize(input));
    }

    [Theory]
    [InlineData("15551234567", "5551234567", true)]
    [InlineData("15551234567", "5551234568", false)]
    [InlineData("12345", "12345", true)]
    [InlineData("12345", "912345", false)]
    public void Equivalent_uses_exact_or_last_ten_digits(string left, string right, bool expected)
    {
        Assert.Equal(expected, PhoneTools.Equivalent(left, right));
    }

    [Theory]
    [InlineData("https://acme.amocrm.ru", "acme.amocrm.ru")]
    [InlineData("acme.amocrm.com/", "acme.amocrm.com")]
    [InlineData("https://acme.kommo.com/", "acme.kommo.com")]
    public void Normalize_accepts_supported_account_hosts(string input, string expected)
    {
        Assert.Equal(expected, AmoHost.Normalize(input));
    }

    [Theory]
    [InlineData("http://acme.amocrm.ru")]
    [InlineData("https://acme.amocrm.ru.evil.test")]
    [InlineData("https://acme.amocrm.ru:8443")]
    [InlineData("https://acme.amocrm.ru/api/v4")]
    [InlineData("https://user@acme.amocrm.ru")]
    [InlineData("https://acme.amocrm.ru/?redirect=evil")]
    public void Normalize_rejects_unsafe_account_hosts(string input)
    {
        Assert.Null(AmoHost.Normalize(input));
    }

    [Fact]
    public void HasNextPage_detects_next_link_without_assuming_first_page_is_complete()
    {
        using var withNext = JsonDocument.Parse("""{"_links":{"next":{"href":"https://example.test/api?page=2"}}}""");
        using var lastPage = JsonDocument.Parse("""{"_links":{"self":{"href":"https://example.test/api?page=2"}}}""");

        Assert.True(AmoApi.HasNextPage(withNext.RootElement));
        Assert.False(AmoApi.HasNextPage(lastPage.RootElement));
    }

    [Fact]
    public void Redactor_removes_bearer_and_oauth_secret_values()
    {
        var input = "Authorization: Bearer abc123 access_token=access123 refresh_token=refresh123 client_secret=secret123 authorization_code=code123";
        var result = SecretRedactor.Redact(input);

        Assert.DoesNotContain("abc123", result);
        Assert.DoesNotContain("access123", result);
        Assert.DoesNotContain("refresh123", result);
        Assert.DoesNotContain("secret123", result);
        Assert.DoesNotContain("code123", result);
    }
}
