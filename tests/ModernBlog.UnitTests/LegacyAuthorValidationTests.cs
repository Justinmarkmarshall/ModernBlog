using System.Text.Json;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.UnitTests;

public sealed class LegacyAuthorValidationTests
{
    private static readonly LegacyAuthor.Verification Pair =
        new("https://issuer.example", "Subject", "ABCD1234-1234-4567-89AB-0123456789AB", true);

    [Fact]
    public void PreservesGuidText() => Assert.Equal(Pair.LegacyAuthorId, LegacyAuthor.Validate(Pair));

    [Fact]
    public void RejectsMissingId()
    {
        var input = JsonSerializer.Deserialize<LegacyAuthor.Verification>(
            """{"Issuer":"https://issuer.example","Subject":"Subject","Verified":true}""");
        Assert.Throws<InvalidDataException>(() => LegacyAuthor.Validate(input!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("invalid")]
    [InlineData(" ABCD1234-1234-4567-89AB-0123456789AB")]
    public void RejectsInvalidId(string id) =>
        Assert.Throws<InvalidDataException>(() => LegacyAuthor.Validate(Pair with { LegacyAuthorId = id }));
}
