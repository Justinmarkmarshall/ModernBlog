using System.Net;
using Microsoft.Data.Sqlite;

namespace ModernBlog.IntegrationTests.Api;

/// <summary>Guards against automated tests ever reading or writing a developer's real database.</summary>
public class TestIsolationTests
{
    [Theory]
    [InlineData("Data Source=Data/app.db")]
    [InlineData("Data Source=../ModernBlog.Web/Data/app.db")]
    [InlineData(@"Data Source=C:\Dev\ModernBlog\src\ModernBlog.Web\Data\app.db")]
    [InlineData("DataSource=/app/Data/app.db;Cache=Shared")]
    [InlineData("Data Source=:memory:")]
    [InlineData("")]
    [InlineData(null)]
    public void EnsureIsolated_RejectsAnythingOutsideTheTempDirectory(string? connectionString) =>
        Assert.Throws<InvalidOperationException>(() => ApiFactory.EnsureIsolated(connectionString));

    [Fact]
    public void EnsureIsolated_AcceptsFilesUnderTemp() =>
        ApiFactory.EnsureIsolated($"Data Source={Path.Combine(Path.GetTempPath(), "anything.db")}");

    [Fact]
    public async Task AmbientConnectionStringEnvironmentVariable_DoesNotRedirectTheTestHost()
    {
        const string variable = "ConnectionStrings__DefaultConnection";
        var poisoned = Path.Combine(Path.GetTempPath(), $"modernblog-poisoned-{Guid.NewGuid():N}.db");
        var original = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, $"Data Source={poisoned}");
        try
        {
            await using var factory = new ApiFactory();

            var response = await factory.CreateClient().GetAsync("/health/ready");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(File.Exists(poisoned), "the host used the ambient connection string instead of its own database");
            Assert.True(File.Exists(factory.ConnectionString["Data Source=".Length..]));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { poisoned, poisoned + "-wal", poisoned + "-shm" })
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
