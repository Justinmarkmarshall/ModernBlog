# Run once per fresh, disposable namespace. Requires OpenSSL 3 and kubectl.
$ErrorActionPreference = 'Stop'
$cluster = @('--context','rancher-desktop','-n','modernblog-3d')
function Invoke-LocalKubectl {
    & kubectl @cluster @args
    if ($LASTEXITCODE) { throw "Local Kubernetes operation failed." }
}
function New-TestPassword {
    $random = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($random)
    return [Convert]::ToBase64String($random)
}
$work = Join-Path ([IO.Path]::GetTempPath()) ("mb-fixture-" + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($work)
try {
    openssl req -x509 -newkey rsa:2048 -nodes -days 7 -subj /CN=id.localhost -addext 'subjectAltName=DNS:id.localhost' -keyout "$work/key" -out "$work/cert" -quiet
    if ($LASTEXITCODE) { throw 'Certificate generation failed' }
    Invoke-LocalKubectl create secret tls test-tls "--cert=$work/cert" "--key=$work/key"
    Invoke-LocalKubectl create configmap modernblog-ca "--from-file=ca.crt=$work/cert"
    $password = New-TestPassword
    $cache = New-TestPassword
    $mappers = @(
        @{name='sub';protocol='openid-connect';protocolMapper='oidc-sub-mapper'
          config=@{'access.token.claim'='true'}}
        @{name='audience';protocol='openid-connect';protocolMapper='oidc-audience-mapper'
          config=@{'included.custom.audience'='modernblog-api';'access.token.claim'='true'}}
        @{name='email';protocol='openid-connect';protocolMapper='oidc-usermodel-property-mapper'
          config=@{'user.attribute'='email';'claim.name'='email';'jsonType.label'='String';'userinfo.token.claim'='true';'access.token.claim'='false'}}
    )
    $realm = @{
        realm='modernblog';enabled=$true;sslRequired='all';accessTokenLifespan=90
        clientScopes=@(@{name='modernblog.api';protocol='openid-connect';attributes=@{'include.in.token.scope'='true'};protocolMappers=$mappers})
        clients=@(@{
            clientId='modernblog-frontend';enabled=$true;publicClient=$true;protocol='openid-connect'
            standardFlowEnabled=$true;directAccessGrantsEnabled=$false
            redirectUris=@('http://modernblog.localhost/auth/callback');webOrigins=@('http://modernblog.localhost')
            attributes=@{'pkce.code.challenge.method'='S256';'post.logout.redirect.uris'='http://modernblog.localhost/'}
            defaultClientScopes=@();optionalClientScopes=@('modernblog.api')
        })
        users=@(foreach ($user in 'writer','reader') {
            @{id=[guid]::NewGuid().ToString();username=$user;enabled=$true;firstName='Example';lastName=$user;email="$user@example.invalid";emailVerified=$true
              credentials=@(@{type='password';value=$password;temporary=$false})}
        })
    }
    [IO.File]::WriteAllText("$work/realm.json", ($realm | ConvertTo-Json -Depth 15))
    [IO.File]::WriteAllText("$work/password",$password)
    [IO.File]::WriteAllText("$work/cache",$cache)
    [IO.File]::WriteAllText("$work/connection","test-valkey:6379,password=$cache")
    Invoke-LocalKubectl create secret generic test-realm "--from-file=modernblog-realm.json=$work/realm.json"
    Invoke-LocalKubectl create secret generic test-login "--from-file=password=$work/password"
    Invoke-LocalKubectl create secret generic modernblog-valkey "--from-file=password=$work/cache" "--from-file=connection=$work/connection"
    Invoke-LocalKubectl apply -f "$PSScriptRoot/dependencies.yaml"
} finally {
    foreach ($file in 'cert','key','realm.json','password','cache','connection') {
        Remove-Item -LiteralPath (Join-Path $work $file) -ErrorAction SilentlyContinue
    }
    [IO.Directory]::Delete($work)
}
