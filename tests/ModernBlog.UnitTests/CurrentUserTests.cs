using Microsoft.Extensions.Configuration;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.UnitTests;

public class CurrentUserTests
{
    private static IConfiguration Config(string? userId) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(userId is null
                ? []
                : new Dictionary<string, string?> { ["Development:UserId"] = userId })
            .Build();

    [Fact]
    public void DevelopmentUser_UsesConfiguredId()
    {
        var user = new DevelopmentCurrentUser(Config("  dev-1 "));

        Assert.True(user.IsAuthenticated);
        Assert.Equal("dev-1", user.UserId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void DevelopmentUser_WithoutConfiguredId_IsNotAuthenticated(string? configured)
    {
        var user = new DevelopmentCurrentUser(Config(configured));

        Assert.False(user.IsAuthenticated);
        Assert.Null(user.UserId);
    }

    [Fact]
    public void AnonymousUser_IsNeverAuthenticated()
    {
        var user = new AnonymousCurrentUser();

        Assert.False(user.IsAuthenticated);
        Assert.Null(user.UserId);
    }
}
