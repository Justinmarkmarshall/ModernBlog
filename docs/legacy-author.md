# Offline author migration

This runbook is for an approved cutover or rehearsal on an isolated copy. It never uses email.
Supply the approved account's exact `AspNetUsers.Id` as `LegacyAuthorId` in the JSON on stdin.
It must be a GUID matching exactly one row. Preserve case and formatting. Any matching
account can be selected, so verify ownership independently of post counts.
The tool reuses it as the internal application ID. Posts and the legacy Identity tables are
never updated. Other authors and development-owned posts retain their original IDs.

## Verify and isolate

1. Independently verify control of the old account and the target OIDC account. Confirm the
   exact HTTPS issuer and case-sensitive subject through a validated login to a separate
   trusted test application with the same subject mapping. Check the IdP's account record.
   Pairwise subjects can differ by client. Never trust an unverified token, a display name
   or an email match. Require explicit operator approval for the pair. The tool checks an
   operator attestation and database constraints. It does not authenticate the operator
   or establish ownership.
2. Rehearse first. For cutover, quiesce every writer, including Blazor. Take a protected
   volume snapshot and a consistent SQLite backup. Keep the original volume intact.
   Never mount the same writable file into the old and new applications. Use SQLite
   `.backup` so committed WAL contents are included. Restore the backup onto a separate
   volume with write access for UID/GID 1654. Validate integrity and post counts.
3. **Link before any sign-in against the new store**, including ReportOnly. An already
   provisioned subject will conflict. Stop and reconcile manually if this happens.
   No existing identity is moved. Ensure the legacy database has the Web Identity
   schema and Core CreateBlogSchema migration.

## Rehearsal

PowerShell from the repository root with .NET 10 and sqlite3. Use a restricted, encrypted
working directory outside the repository for any real backup. The sample uses a synthetic
pair on a disposable copy. Never submit tokens or client secrets as input.

```powershell
dotnet build src/ModernBlog.Api -c Release
$dll = 'src/ModernBlog.Api/bin/Release/net10.0/ModernBlog.Api.dll'
$copy = Join-Path $env:TEMP ("rehearsal-" + [guid]::NewGuid() + ".db")
sqlite3 -readonly src/ModernBlog.Web/Data/app.db ".backup '$($copy.Replace('\','/'))'"
if ($LASTEXITCODE) { throw 'Backup failed' }
sqlite3 -readonly $copy 'PRAGMA integrity_check; SELECT COUNT(*) FROM posts;'
dotnet $dll migrate-existing $copy
if ($LASTEXITCODE) { throw 'Schema upgrade failed' }
sqlite3 -readonly $copy 'SELECT Id FROM AspNetUsers; SELECT AuthorId, COUNT(*) FROM posts GROUP BY AuthorId;'
if ($LASTEXITCODE) { throw 'Account inventory failed' }
$authorId = Read-Host 'Enter the independently verified AspNetUsers.Id exactly as stored'
$pair = @{
  Issuer = 'https://fixture.invalid/realms/modernblog'
  Subject = 'test-subject'
  LegacyAuthorId = $authorId
  Verified = $true
} | ConvertTo-Json -Compress
$pair | dotnet $dll legacy-author $copy
if ($LASTEXITCODE) { throw 'Dry run failed' }
# Confirm the dry-run count matches the selected author before continuing.
if ((Read-Host 'Type APPLY to link on this rehearsal copy') -cne 'APPLY') { throw 'Stopped' }
$pair | dotnet $dll legacy-author $copy --apply
if ($LASTEXITCODE) { throw 'Apply failed' }
$pair | dotnet $dll legacy-author $copy --apply
sqlite3 -readonly $copy 'PRAGMA integrity_check; SELECT COUNT(*) FROM posts; SELECT COUNT(*) FROM posts p JOIN application_users u ON p.AuthorId=u.Id;'
```

The schema step writes pending Core migrations including AddExternalIdentities. The separate
link dry run opens an existing database read-only. Apply rechecks the pair and legacy account
inside a SQLite transaction and commits both rows together. Repeating the exact pair reports
already linked. A missing or malformed ID, unverified input, unknown legacy account, pre-existing target
user without that link, or conflicting issuer/subject fails without reassignment. Exit codes
are 0 for success, 1 for a failed check or operation, 2 for usage or missing file.

For a controlled cutover run the same commands in a one-off offline container with the
approved image digest and destination claim mounted at `/app/Data`. The API entrypoint
accepts `migrate-existing /app/Data/app.db` or `legacy-author /app/Data/app.db [--apply]`.
Supply a protected UTF-8 JSON document on stdin with the independently verified real values.
Do not put these values in Helm, logs, shell history or Git. Review dry-run counts before apply.
Verify that the owner and another user have the intended visibility before admitting traffic.
Securely retire rehearsal data per local policy.

## Production handover checklist

Use the approved namespace, release versions and claim names from the change record.
Record the Blazor replica count, route, release revision, image digest and PVC before starting.

1. Put the public site in maintenance mode. Suspend any reconciler that would restore
   replicas. Scale Blazor to zero, wait for its pods to terminate and confirm all jobs and
   other writers are stopped. Keep the new API at zero replicas throughout data preparation.
2. Mount the source claim offline. Take the snapshot and SQLite backup described above.
   Check integrity, record post counts by author and confirm a restore succeeds on a
   separate claim. Retain the untouched source as the rollback point.
3. Mount only the destination claim in the offline migration container. Apply
   `migrate-existing` and verify that `AddExternalIdentities` is recorded. No sign-ins yet.
4. Use the independently approved **production** legacy ID, Keycloak issuer and subject. Run the
   read-only check, review the count, then apply once and confirm the identical repeat
   reports already linked. Stop on any conflict. Check post IDs and ownership again.
5. Terminate the migration container and unmount its volume. Start one API replica with
   the destination claim, Production, Enforced and automatic migration off. Keep Blazor
   stopped. Verify readiness, trusted discovery and login through the staged frontend.
   Confirm owner edit access, other-user isolation and anonymous reads before routing traffic.
6. Record the cutover revision and monitor failures. Keep the old claim offline and retain
   the backup until rollback is no longer required. Never run both writers during handover.

## Rollback

Before accepting writes, put the site back into maintenance mode. Scale the new API to zero
and wait for termination. Restore the recorded Blazor revision, image and original claim,
then restore its replica count, confirm health and post counts and restore the original
route. Resume the appropriate reconciler. To undo the operation on the destination, restore
the pre-migration snapshot to a fresh claim and verify integrity. Never mix sidecar WAL/SHM
files with a restored database. If writes have resumed, first isolate the store, take a new
backup, and reconcile new posts and identities before switching. Helm rollback alone cannot
restore SQLite and reverting the schema would discard identity records.
