using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ModernBlog.Core.Identity;
using ModernBlog.Core.Persistence;

namespace ModernBlog.Api.Infrastructure;

// Offline operator tool. Never exposed as a controller, configuration switch or login fallback.
internal static class LegacyAuthor
{
    internal sealed record Verification(string Issuer, string Subject, string LegacyAuthorId, bool Verified);

    public static async Task<int> RunAsync(string[] args)
    {
        var migrate = args[0] == "migrate-existing";
        var apply = args is ["legacy-author", _, "--apply"];
        if ((!apply && args.Length != 2) || !File.Exists(args[1]))
        {
            Console.Error.WriteLine("Expected migrate-existing <database> or legacy-author <database> [--apply].");
            return 2;
        }

        try
        {
            var connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.GetFullPath(args[1]),
                Mode = migrate || apply ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
                .UseSqlite(connection.ToString()).Options);
            if (migrate)
            {
                if (!(await db.Database.GetAppliedMigrationsAsync()).Contains("20260801113048_CreateBlogSchema"))
                    throw new InvalidDataException("Expected the existing blog schema.");
                await db.Database.MigrateAsync();
                Console.WriteLine("Blog migrations complete.");
                return 0;
            }

            var verified = await JsonSerializer.DeserializeAsync<Verification>(Console.OpenStandardInput(),
                new JsonSerializerOptions { AllowDuplicateProperties = false,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
            if (verified == null) throw new InvalidDataException("Verification required.");
            Console.WriteLine(await LinkAsync(db, verified, apply));
            return 0;
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine(error.Message);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Operation failed. Check the verification JSON, database schema, lock and permissions.");
        }
        return 1;
    }

    internal static string Validate(Verification input)
    {
        if (!input.Verified || input.LegacyAuthorId is null || !Guid.TryParse(input.LegacyAuthorId, out _) ||
            input.LegacyAuthorId != input.LegacyAuthorId.Trim() ||
            !Uri.TryCreate(input.Issuer, UriKind.Absolute, out var issuer) || issuer.Scheme != "https" ||
            issuer.UserInfo.Length + issuer.Fragment.Length + issuer.Query.Length != 0 ||
            input.Issuer.Any(char.IsWhiteSpace) || string.IsNullOrWhiteSpace(input.Subject) ||
            input.Subject != input.Subject.Trim() || input.Subject.Any(char.IsControl))
            throw new InvalidDataException("Require a verified HTTPS issuer, exact subject and legacy author GUID.");

        // The GUID is a text key. Preserve its original spelling for every lookup and insert.
        return input.LegacyAuthorId;
    }

    internal static async Task<string> LinkAsync(BlogDbContext db, Verification input, bool apply)
    {
        var authorId = Validate(input);

        await using var transaction = await db.Database.BeginTransactionAsync();
        var legacy = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS Value FROM AspNetUsers WHERE Id = {authorId} COLLATE BINARY").SingleAsync();
        if (legacy != 1) throw new InvalidDataException("Legacy account missing or ambiguous.");
        var posts = await db.Posts.CountAsync(x => x.AuthorId == authorId);
        var links = await db.ExternalIdentities.AsNoTracking().Where(x =>
            x.ApplicationUserId == authorId || (x.Issuer == input.Issuer && x.Subject == input.Subject)).ToListAsync();
        var exists = await db.ApplicationUsers.AnyAsync(x => x.Id == authorId);
        if (exists && links.Count == 1 && links[0].ApplicationUserId == authorId &&
            links[0].Issuer == input.Issuer && links[0].Subject == input.Subject)
            return $"Already linked. {posts} posts unchanged.";
        if (exists || links.Count != 0)
            throw new InvalidDataException("Conflict on the target account or external identity. No changes made.");
        if (!apply) return $"Dry run passed. Would link one identity, preserving {posts} posts.";

        var now = DateTime.UtcNow;
        db.ExternalIdentities.Add(new ExternalIdentity
        {
            Issuer = input.Issuer, Subject = input.Subject, CreatedAtUtc = now, LastSeenAtUtc = now,
            User = new ApplicationIdentity { Id = authorId, CreatedAtUtc = now, LastSeenAtUtc = now }
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return $"Linked one identity. {posts} posts unchanged.";
    }
}
