using Microsoft.Data.Sqlite;

namespace ModernBlog.UnitTests;

public class DependencySecurityTests
{
    [Fact]
    public void NativeSqliteEngine_IsPastCve20256965()
    {
        // CVE-2025-6965 is fixed in SQLite 3.50.2. The engine ships in SQLitePCLRaw.lib.e_sqlite3,
        // so check the loaded native library rather than the managed package version.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version()";

        var version = Version.Parse((string)command.ExecuteScalar()!);

        Assert.True(version >= new Version(3, 50, 2), $"SQLite {version} is older than 3.50.2");
    }
}
