<#
.SYNOPSIS
  Smoke-tests ModernBlog.Api end to end against a throw-away SQLite database.

.DESCRIPTION
  Safe by construction: the database lives in a fresh temp folder, the launch profile is bypassed
  (it may point somewhere else) and the script aborts if the resolved path is not under the temp
  directory. It never reads or writes src/ModernBlog.Web/Data/app.db or any other developer database.
#>
[CmdletBinding()]
param(
    [int]$Port = 39400
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$workDir = Join-Path ([IO.Path]::GetTempPath()) "modernblog-smoke-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $workDir | Out-Null
$dbPath = Join-Path $workDir 'smoke.db'

# Hard stop if the database would not be inside the temp directory.
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
if (-not [IO.Path]::GetFullPath($dbPath).StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to run: '$dbPath' is not under '$tempRoot'."
}

$base = "http://127.0.0.1:$Port"
$failures = New-Object System.Collections.Generic.List[string]
$process = $null

function Check([string]$name, [bool]$ok) {
    if ($ok) { Write-Host "  PASS  $name" } else { Write-Host "  FAIL  $name" -ForegroundColor Red; $failures.Add($name) }
}

function Call([string]$method, [string]$path, $body = $null) {
    $params = @{ Method = $method; Uri = "$base$path"; UseBasicParsing = $true }
    if ($null -ne $body) { $params.Body = ($body | ConvertTo-Json); $params.ContentType = 'application/json' }
    try {
        $r = Invoke-WebRequest @params
        return [pscustomobject]@{ Status = [int]$r.StatusCode; Body = $r.Content }
    } catch {
        $resp = $_.Exception.Response
        $status = if ($resp) { [int]$resp.StatusCode } else { 0 }
        return [pscustomobject]@{ Status = $status; Body = "$($_.ErrorDetails.Message)" }
    }
}

try {
    Write-Host "Building ModernBlog.Api..."
    dotnet build (Join-Path $repo 'src/ModernBlog.Api/ModernBlog.Api.csproj') --nologo -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    # Environment variables are explicit and scoped to this script; the child process inherits them.
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = $base
    $env:ConnectionStrings__DefaultConnection = "Data Source=$dbPath"
    $env:Database__MigrateOnStartup = 'true'
    $env:Development__EnableCurrentUser = 'true'
    $env:Development__UserId = 'smoke-user'
    $env:Logging__Console__FormatterName = 'simple'

    Write-Host "Starting API on $base with database $dbPath"
    $process = Start-Process dotnet -PassThru -WindowStyle Hidden `
        -ArgumentList 'run', '--no-build', '--no-launch-profile', '--project', (Join-Path $repo 'src/ModernBlog.Api/ModernBlog.Api.csproj') `
        -RedirectStandardOutput (Join-Path $workDir 'api.out.log') -RedirectStandardError (Join-Path $workDir 'api.err.log')

    $ready = $false
    for ($i = 0; $i -lt 40 -and -not $ready; $i++) {
        Start-Sleep -Milliseconds 500
        $ready = (Call GET '/health').Status -eq 200
    }
    if (-not $ready) { throw "API did not become healthy. See $workDir\api.out.log" }

    $slug = "smoke-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    Check 'GET /health' ((Call GET '/health').Status -eq 200)
    Check 'GET /health/ready' ((Call GET '/health/ready').Status -eq 200)
    Check 'POST /api/posts -> 201' ((Call POST '/api/posts' @{ title = 'Smoke'; slug = $slug; markdown = "# Hi`n<script>alert(1)</script>" }).Status -eq 201)
    Check 'duplicate slug -> 409' ((Call POST '/api/posts' @{ title = 'Smoke'; slug = $slug.ToUpper(); markdown = 'x' }).Status -eq 409)
    Check 'invalid body -> 400' ((Call POST '/api/posts' @{ title = ''; slug = 'bad slug'; markdown = '' }).Status -eq 400)
    Check 'draft hidden from public list' (-not ((Call GET '/api/posts').Body -match $slug))
    Check 'POST publish -> 200' ((Call POST "/api/posts/$slug/publish").Status -eq 200)
    $post = Call GET "/api/posts/$slug"
    Check 'published post is public' ($post.Status -eq 200)
    $html = ($post.Body | ConvertFrom-Json).html
    Check 'html is sanitised' (($html -match '<h1(?:\s[^>]*)?>Hi</h1>') -and ($html -notmatch '<script'))
    Check 'DELETE -> 204' ((Call DELETE "/api/posts/$slug").Status -eq 204)
    Check 'deleted post -> 404' ((Call GET "/api/posts/$slug").Status -eq 404)
}
finally {
    if ($process -and -not $process.HasExited) {
        Get-CimInstance Win32_Process -Filter "ParentProcessId=$($process.Id)" | ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }
        Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
        $process.WaitForExit(5000) | Out-Null
    }
    Start-Sleep -Milliseconds 500
    Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) {
    Write-Host "`n$($failures.Count) smoke check(s) failed." -ForegroundColor Red
    exit 1
}
Write-Host "`nAll smoke checks passed."