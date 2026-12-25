param([switch]$AppOnly, [switch]$Test, [switch]$Bundle, [switch]$TestOnly, [switch]$RefreshPetThumbs,
    [string]$SigningThumbprint, [uri]$TimestampUrl)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $vswhere = Join-Path "${env:ProgramFiles(x86)}" 'Microsoft Visual Studio\Installer\vswhere.exe'
    $csc = if (Test-Path $vswhere) {
        & $vswhere -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    }
    if (-not $csc) { $csc = (Get-Command csc.exe -ErrorAction Stop).Source }
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $common = @('/nologo','/langversion:7.3','/utf8output','/codepage:65001','/optimize+','/deterministic','/platform:anycpu','/noconfig','/nostdlib+',
        "/lib:$fx,$fx\WPF", '/r:mscorlib.dll,System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll')
    $wpf = @('/r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Xml.dll')
    $originals=Test-Path -LiteralPath 'assets\PetPoses.png' -PathType Leaf
    $art=if ($originals) { 'assets' } else { '.dev\PetFrames' }
    $app = @('/target:winexe',"/win32icon:$art\TOKENER.ico",'/win32manifest:src\app.manifest')
    function Invoke-MeterCompiler([string[]]$Options) {
        # Filesystem enumeration order is not stable across a checkout and a source archive.
        $ordered=foreach ($arg in $Options) {
            if ($arg -eq 'src\*.cs' -or $arg -eq 'setup\*.cs') {
                $folder=Split-Path $arg -Parent
                [string[]]$names=Get-ChildItem -Path $arg -Name
                [Array]::Sort($names,[StringComparer]::Ordinal)
                foreach ($name in $names) { "$folder\$name" }
            } else { $arg }
        }
        & $csc @common @ordered
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }
    }
    New-Item -ItemType Directory -Force -Path dist,.dev | Out-Null
    $libs = $wpf + @('/r:System.Web.Extensions.dll,UIAutomationClient.dll,UIAutomationTypes.dll')
    [string[]]$views = Get-ChildItem src\*.xaml -Name
    [Array]::Sort($views,[StringComparer]::Ordinal)
    $resources = @("/resource:$art\TOKENER.ico,TOKENER.ico")
    $resources += 'PRIVACY.md','TERMS.md','TERMS.en.md','PRIVACY.en.md' | ForEach-Object { "/resource:docs\legal\$_,$_" }
    $resources += $views | ForEach-Object { "/resource:src\$_,$_" }
    Invoke-MeterCompiler ($wpf + @('/target:exe','/out:.dev\PetFrames.exe','assets\PetFrames.cs'))
    $candidates=@()
    if (!$originals) {
        $candidates=@('.dev\artwork\TOKENERSetup.exe','..\02-Release\TOKENERSetup.exe','dist\TOKENERSetup.exe')
    }
    $petFiles = & .\.dev\PetFrames.exe @candidates
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare pet drawings' }
    $resources+=$petFiles | ForEach-Object { "/resource:.dev\PetFrames\$_,$_" }
    if ($RefreshPetThumbs) {
        Invoke-MeterCompiler ($wpf + $resources + @('/target:exe','/out:.dev\PetThumbs.exe','src\PetArt.cs','assets\PetThumbs.cs'))
        & .\.dev\PetThumbs.exe
        if ($LASTEXITCODE) { throw 'Could not render pet thumbnails' }
        Copy-Item -LiteralPath '.dev\PetThumbs.png' -Destination "$art\PetThumbs.png"
    }
    $resources+="/resource:$art\PetThumbs.png,PetThumbs.png"
    $resources+="/resource:$art\Coffee.jpg,Coffee.jpg"
    if ($Test -or $TestOnly) {
        Invoke-MeterCompiler ($libs + $resources + @('/target:exe','/main:ProductTests','/out:.dev\ProductTests.exe','src\*.cs','tests\ProductTests.cs','tests\FocusTests.cs','tests\ReplayTests.cs','tests\PetTests.cs'))
        & .\.dev\ProductTests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Product tests failed' }
        Invoke-MeterCompiler ($libs + @('/target:exe','/main:AnalysisTests','/out:.dev\AnalysisTests.exe','src\*.cs','tests\AnalysisTests.cs'))
        & .\.dev\AnalysisTests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Analysis tests failed' }
        Invoke-MeterCompiler ($libs + @('/target:exe','/main:AlertTests','/out:.dev\AlertTests.exe','src\*.cs','tests\AlertTests.cs'))
        & .\.dev\AlertTests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Alert tests failed' }
        Invoke-MeterCompiler ($libs + @('/target:exe','/out:.dev\QuotaTests.exe','src\Quota.cs','tests\QuotaTests.cs'))
        & .\.dev\QuotaTests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Quota tests failed' }
    }
    if ($TestOnly) { return }
    if ($SigningThumbprint) {
        if ($SigningThumbprint -notmatch '^[0-9A-Fa-f]{40}$' -or !$TimestampUrl -or !$TimestampUrl.IsAbsoluteUri -or $TimestampUrl.Scheme -ne 'https') {
            throw 'Supply an exact certificate thumbprint and a trusted HTTPS timestamp URL.'
        }
        $signTool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
        if (!$signTool) { throw 'Install the Windows SDK signing tools.' }
    } elseif ($TimestampUrl) { throw 'TimestampUrl requires SigningThumbprint.' }

    function Protect-TokenerArtifact([string]$File) {
        if (!$SigningThumbprint) { return }
        & $signTool sign /fd SHA256 /sha1 $SigningThumbprint /tr $TimestampUrl.AbsoluteUri /td SHA256 $File
        if ($LASTEXITCODE) { throw "Signing failed for $File" }
        $signature=Get-AuthenticodeSignature -LiteralPath $File
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $SigningThumbprint -or !$signature.TimeStamperCertificate) {
            throw "Signature or timestamp could not be verified for $File"
        }
    }

    if ($Bundle) {
        $source=[IO.File]::OpenRead((Resolve-Path '.dev\redistrib\codex.gz').Path)
        try {
            $gzip=[IO.Compression.GZipStream]::new($source,[IO.Compression.CompressionMode]::Decompress)
            try { $digest=(Get-FileHash -InputStream $gzip -Algorithm SHA256).Hash } finally { $gzip.Dispose() }
        } finally { $source.Dispose() }
        if ($digest -ne '1CED3037C27AB68BD7E53E7EF5801293FEA743EC7474B6318D2788C8D0BBF9A2' -or
            (Get-FileHash '.dev\redistrib\LICENSE-Codex.txt').Hash -ne 'D17F227E4DF5DA1600391338865CE0F3055211760A36688F816941D58232D8DC' -or
            (Get-FileHash '.dev\redistrib\NOTICE-Codex.txt').Hash -ne '9D71575ECFD9A843FC1677B0EFB08053C6BA9FD686A0DE1A6F5382FD3C220915') {
            throw 'Unexpected bundle contents. Run release.ps1 to regenerate the bundle.'
        }
        $resources += @('/resource:.dev\redistrib\codex.gz,codex.gz','/resource:.dev\redistrib\LICENSE-Codex.txt,LICENSE-Codex.txt','/resource:.dev\redistrib\NOTICE-Codex.txt,NOTICE-Codex.txt')
    }

    # Compile and optionally sign inner executables before embedding them in Setup.
    New-Item -ItemType Directory -Force -Path .dev\stage | Out-Null
    Invoke-MeterCompiler ($app + $libs + $resources + @('/out:.dev\stage\TOKENER.exe','src\*.cs'))
    Protect-TokenerArtifact '.dev\stage\TOKENER.exe'
    if (!$AppOnly) {
        Invoke-MeterCompiler ($app + @('/r:Microsoft.CSharp.dll','/out:.dev\stage\Remove.exe','setup\*.cs'))
        Protect-TokenerArtifact '.dev\stage\Remove.exe'
        $payloads=@()
        foreach ($file in 'TOKENER.exe','Remove.exe') {
            $path=".dev\stage\$file"
            (Get-FileHash -LiteralPath $path).Hash | Set-Content -LiteralPath "$path.sha256" -Encoding Ascii
            $payloads+=@("/resource:$path,$file","/resource:$path.sha256,$file.sha256")
        }
        Invoke-MeterCompiler ($app + $payloads + @('/r:Microsoft.CSharp.dll','/out:.dev\stage\TOKENERSetup.exe','setup\*.cs'))
        Protect-TokenerArtifact '.dev\stage\TOKENERSetup.exe'
    }
    # Keep the app private to the build and test workspace.
    if ($AppOnly) {
        Get-Item '.dev\stage\TOKENER.exe' | Select-Object FullName,Length,LastWriteTime
        return
    }
    Copy-Item -LiteralPath '.dev\stage\TOKENERSetup.exe' -Destination 'dist\TOKENERSetup.exe' -Force
    if ((Get-FileHash '.dev\stage\TOKENERSetup.exe').Hash -ne (Get-FileHash 'dist\TOKENERSetup.exe').Hash) {
        throw 'Installer copy failed'
    }
    Get-Item 'dist\TOKENERSetup.exe' | Select-Object Name,Length,LastWriteTime
} finally { Pop-Location }
