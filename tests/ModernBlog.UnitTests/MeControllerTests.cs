using System.Text.Json;
using ModernBlog.Api.Controllers;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.UnitTests;

public class MeControllerTests
{
    private sealed class FakeUser(string? id) : ICurrentUser
    {
        public string? UserId { get; } = id;

        public bool IsAuthenticated => UserId is not null;
    }

    [Fact]
    public void AuthenticatedUser_CanAuthor()
    {
        var me = new MeController(new FakeUser("someone")).Get();

        Assert.True(me.IsAuthenticated);
        Assert.True(me.CanAuthor);
    }

    [Fact]
    public void AnonymousUser_CannotAuthor()
    {
        var me = new MeController(new AnonymousCurrentUser()).Get();

        Assert.False(me.IsAuthenticated);
        Assert.False(me.CanAuthor);
    }

    [Fact]
    public void Response_ExposesOnlyCapabilityFlags_NeverAnIdentity()
    {
        var json = JsonSerializer.Serialize(new MeController(new FakeUser("secret-user-id")).Get());

        Assert.DoesNotContain("secret-user-id", json);
        Assert.Equal(2, JsonDocument.Parse(json).RootElement.EnumerateObject().Count());
    }
}
