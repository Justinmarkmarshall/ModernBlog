using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Api.Posts;

namespace ModernBlog.UnitTests;

public class ApiExceptionHandlerTests
{
    private static async Task<(bool Handled, int Status, JsonElement Body)> HandleAsync(Exception exception)
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Response.Body = new MemoryStream();
        var handler = new ApiExceptionHandler(
            provider.GetRequiredService<IProblemDetailsService>(),
            NullLogger<ApiExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        context.Response.Body.Position = 0;
        var body = context.Response.Body.Length == 0
            ? default
            : JsonDocument.Parse(context.Response.Body).RootElement.Clone();
        return (handled, context.Response.StatusCode, body);
    }

    [Theory]
    [MemberData(nameof(KnownExceptions))]
    public async Task KnownExceptions_MapToProblemDetails(Exception exception, int expectedStatus)
    {
        var (handled, status, body) = await HandleAsync(exception);

        Assert.True(handled);
        Assert.Equal(expectedStatus, status);
        Assert.Equal(expectedStatus, body.GetProperty("status").GetInt32());
        Assert.Equal(exception.Message, body.GetProperty("detail").GetString());
    }

    public static TheoryData<Exception, int> KnownExceptions => new()
    {
        { new PostNotFoundException("missing"), 404 },
        { new SlugConflictException("taken"), 409 },
        { new PostForbiddenException("not-yours"), 403 }
    };

    [Fact]
    public async Task ReservedSlug_IsAValidationProblemOnTheSlugField()
    {
        var (handled, status, body) = await HandleAsync(new ReservedSlugException("new"));

        Assert.True(handled);
        Assert.Equal(400, status);
        Assert.Contains("reserved", body.GetProperty("errors").GetProperty("Slug")[0].GetString());
    }

    [Fact]
    public async Task SlugConflict_ExposesTheSlug()
    {
        var (_, _, body) = await HandleAsync(new SlugConflictException("taken"));

        Assert.Equal("taken", body.GetProperty("slug").GetString());
    }

    [Fact]
    public async Task UnexpectedExceptions_Return500WithoutLeakingDetails()
    {
        var (handled, status, body) = await HandleAsync(new InvalidOperationException("secret connection string"));

        Assert.True(handled);
        Assert.Equal(500, status);
        Assert.DoesNotContain("secret", body.GetRawText());
        Assert.False(body.TryGetProperty("detail", out _));
    }

    [Fact]
    public async Task ClientAbort_IsHandledSilently()
    {
        await using var provider = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        using var cts = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestServices = provider, RequestAborted = cts.Token };
        context.Response.Body = new MemoryStream();
        await cts.CancelAsync();
        var handler = new ApiExceptionHandler(
            provider.GetRequiredService<IProblemDetailsService>(),
            NullLogger<ApiExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(context, new OperationCanceledException(), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(0, context.Response.Body.Length);
    }
}
