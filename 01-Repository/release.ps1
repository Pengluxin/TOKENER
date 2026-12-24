# Build an independent x64 release with the unmodified official CLI.
param([string]$SigningThumbprint, [uri]$TimestampUrl)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $cache = New-Item -ItemType Directory -Path '.dev\redistrib' -Force
    Push-Location $cache.FullName
    try {
        function Get-ReleaseInput([string]$Name, [string]$Uri, [string]$Digest) {
            if (!(Test-Path -LiteralPath $Name)) {
                & curl.exe -fLsS --retry 2 $Uri -o $Name
                if ($LASTEXITCODE) { throw "Download failed for $Name" }
            }
            if ($Name -eq 'codex.tgz') {
                $hash = [Convert]::ToBase64String([Convert]::FromHexString((Get-FileHash $Name -Algorithm SHA512).Hash))
            } else { $hash = (Get-FileHash $Name).Hash }
            if ($hash -cne $Digest) { throw "Unexpected digest for $Name" }
        }
        $repo = 'https://raw.githubusercontent.com/openai/codex/rust-v0.180.0'
        Get-ReleaseInput 'LICENSE-Codex.txt' "$repo/LICENSE" 'D17F227E4DF5DA1600391338865CE0F3055211760A36688F816941D58232D8DC'
        Get-ReleaseInput 'NOTICE-Codex.txt' "$repo/NOTICE" '9D71575ECFD9A843FC1677B0EFB08053C6BA9FD686A0DE1A6F5382FD3C220915'
        Get-ReleaseInput 'codex.tgz' 'https://registry.npmjs.org/@openai/codex/-/codex-0.180.0-win32-x64.tgz' 'd2lvL89PG2IqUOoF66EeGOUP9swhXcXDrjcEUqf0oEwa6jUWbGGpi6pnZWugr4UsqsHNcPgMlA5JnHINRH6g0Q=='
        & tar.exe -xzf codex.tgz --strip-components 4 package/vendor/x86_64-pc-windows-msvc/bin/codex.exe
        if ($LASTEXITCODE -or (Get-FileHash codex.exe).Hash -ne '1CED3037C27AB68BD7E53E7EF5801293FEA743EC7474B6318D2788C8D0BBF9A2') { throw 'Codex binary verification failed' }
        $source = [IO.File]::OpenRead((Join-Path $cache.FullName 'codex.exe'))
        try {
            $target = [IO.File]::Create((Join-Path $cache.FullName 'codex.gz'))
            $gzip = [IO.Compression.GZipStream]::new($target,[IO.Compression.CompressionMode]::Compress)
            try { $source.CopyTo($gzip) } finally { $gzip.Dispose() }
        } finally { $source.Dispose() }
    } finally { Pop-Location }
    & .\build.ps1 -Bundle -Test -SigningThumbprint $SigningThumbprint -TimestampUrl $TimestampUrl
} finally { Pop-Location }
