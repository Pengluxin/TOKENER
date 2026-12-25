# Verify actual binary resources, then test installer logic with isolated locations and named events.
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
$owned=$false
try {
    $mark='TOKENER-QA-'+[guid]::NewGuid().ToString('N')
    $base=(Resolve-Path '.dev').Path
    $stage=(Resolve-Path '.dev\stage').Path
    $dir=(New-Item -ItemType Directory -Path (Join-Path $base $mark)).FullName
    $key="Software\$mark"
    $reg="HKCU:\$key"
    if (Test-Path -LiteralPath $reg) { throw 'Unexpected existing test key' }
    $owned=$true
    $root=Join-Path $dir 'Profile'
    $app=Join-Path $root 'Programs\TOKENER\TOKENER.exe'
    $remover=Join-Path (Split-Path $app) 'Uninstall.exe'
    $link=Join-Path $dir 'Start\TOKENER.lnk'
    $fixture=Join-Path $dir 'SetupCorruptQA.exe'
    $source=Join-Path $dir 'SetupQA.cs'
    function Assert-Setup([bool]$Condition,[string]$Title) {
        if (!$Condition) {throw $Title}
        "PASS $Title"
    }
    function Test-SetupExit([string[]]$Options,[int]$Expected,[string]$Label) {
        if (!(Resolve-Path $fixture).Path.StartsWith($dir+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected test path' }
        $p=Start-Process -FilePath $fixture -ArgumentList $Options -PassThru -WindowStyle Hidden -WorkingDirectory $dir
        try {
            if (!$p.WaitForExit(60000)) {throw "Installer timed out for $Label"}
            Assert-Setup ($p.ExitCode -eq $Expected) "$Label (exit $($p.ExitCode))"
        } finally { $p.Dispose() }
    }
    function Get-ResourceHash($Assembly,[string]$Name) {
        $data=$Assembly.GetManifestResourceStream($Name)
        try { (Get-FileHash -InputStream $data).Hash } finally { $data.Dispose() }
    }
    $bundle=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path 'dist\TOKENERSetup.exe').Path))
    foreach ($name in 'TOKENER.exe','Remove.exe') {
        $sha=Get-ResourceHash $bundle $name
        $reader=[IO.StreamReader]::new($bundle.GetManifestResourceStream("$name.sha256"))
        try { $stored=$reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
        Assert-Setup ($sha -eq $stored -and $sha -eq (Get-FileHash "$stage\$name").Hash) "$name digest and embedded binary"
    }
    $binary=Get-ResourceHash $bundle 'TOKENER.exe'
    $appAssembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$stage\TOKENER.exe"))
    Assert-Setup ($appAssembly.GetName().Version -eq $bundle.GetName().Version) 'matching product versions'
    foreach ($document in 'TERMS.md','TERMS.en.md','PRIVACY.md','PRIVACY.en.md') {
        Assert-Setup ((Get-ResourceHash $appAssembly $document) -eq (Get-FileHash "docs\legal\$document").Hash) "embedded $document matches source"
    }
    $art=if (Test-Path -LiteralPath 'assets\PetPoses.png' -PathType Leaf) { 'assets' } else { '.dev\PetFrames' }
    Assert-Setup ((Get-ResourceHash $appAssembly 'PetThumbs.png') -eq (Get-FileHash "$art\PetThumbs.png").Hash) 'pet thumbnails match source'
    Assert-Setup ((Get-ResourceHash $appAssembly 'Coffee.jpg') -eq (Get-FileHash "$art\Coffee.jpg").Hash) 'embedded Coffee image matches source'
    $drawings=@('PetBounds.bin') + @(0..115 | ForEach-Object { "PetFrame$_.png" })
    foreach ($asset in $drawings) {
        Assert-Setup ((Get-ResourceHash $appAssembly $asset) -eq (Get-FileHash ".dev\PetFrames\$asset").Hash) "embedded $asset matches build output"
    }
    Assert-Setup ((Get-ResourceHash $appAssembly 'TOKENER.ico') -eq (Get-FileHash "$art\TOKENER.ico").Hash) 'tray icon matches the application artwork'
    if ($appAssembly.GetManifestResourceInfo('codex.gz')) {
        $compressed=$appAssembly.GetManifestResourceStream('codex.gz')
        $gz=[IO.Compression.GZipStream]::new($compressed,[IO.Compression.CompressionMode]::Decompress)
        try { $hash=(Get-FileHash -InputStream $gz).Hash } finally { $gz.Dispose() }
        Assert-Setup ($hash -eq '1CED3037C27AB68BD7E53E7EF5801293FEA743EC7474B6318D2788C8D0BBF9A2') 'embedded Codex payload'
    }
    $vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $csc=& $vswhere -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $code=Get-Content 'setup\Setup.cs' -Raw -Encoding UTF8
    function Set-FixtureString([string]$From,[string]$To) {
        if (!$script:code.Contains($From)) { throw "Installer changed. Inspect isolation token $From" }
        $script:code=$script:code.Replace($From,$To)
    }
    Set-FixtureString 'Software\Microsoft\Windows\CurrentVersion\Uninstall\TOKENER' "$key\Install"
    Set-FixtureString 'Software\Microsoft\Windows\CurrentVersion\Run' "$key\Run"
    Set-FixtureString 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)' ('@"'+$root+'"')
    Set-FixtureString 'Environment.GetFolderPath(Environment.SpecialFolder.Programs)' ('@"'+(Split-Path $link)+'"')
    Set-FixtureString 'Local\TOKENER.' "Local\$mark."
    if ($code.Contains('Environment.GetFolderPath') -or $code.Contains('Software\Microsoft') -or $code.Contains('Local\TOKENER.')) {
        throw 'Failed to isolate paths'
    }
    Set-Content -LiteralPath $source -Value $code -Encoding UTF8
    function New-SetupFixture([string]$HashPath) {
        $resources=@("/resource:$stage\TOKENER.exe,TOKENER.exe","/resource:$HashPath,TOKENER.exe.sha256",
            "/resource:$stage\Remove.exe,Remove.exe","/resource:$stage\Remove.exe.sha256,Remove.exe.sha256")
        $libs='/r:mscorlib.dll,System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,Microsoft.CSharp.dll'
        & $csc /nologo /noconfig /nostdlib+ /target:winexe /codepage:65001 "/lib:$fx" /win32manifest:src\app.manifest $libs @resources "/out:$fixture" $source
        if ($LASTEXITCODE) { throw 'Failed to build isolated installer' }
    }
    Set-Content -LiteralPath "$dir\wrong.txt" -Value ('0'*64) -Encoding Ascii
    New-SetupFixture "$dir\wrong.txt"
    Test-SetupExit @('/silent') 1 'reject corrupted payload'
    Assert-Setup (!(Test-Path $app) -and !(Test-Path "$reg\Install")) 'failed verification leaves no registered install'
    # Keep the verified fixture separate from the just-executed negative control.
    # A scanner or the Windows loader may still hold the first executable.
    $fixture=Join-Path $dir 'SetupQA.exe'
    New-SetupFixture "$stage\TOKENER.exe.sha256"
    Set-Content -LiteralPath $app 'foreign-file'
    Test-SetupExit @('/silent') 1 'foreign file blocks installation'
    Assert-Setup ((Get-Content $app) -eq 'foreign-file') 'foreign file preserved'
    Remove-Item -LiteralPath $app
    Test-SetupExit @('/silent') 0 'silent install'
    Assert-Setup ((Get-FileHash $app).Hash -eq $binary -and (Test-Path $remover)) 'installed payload and uninstaller'
    $shortcut=(New-Object -ComObject WScript.Shell).CreateShortcut($link)
    Assert-Setup ($shortcut.TargetPath -eq $app -and $shortcut.Arguments -eq '/open') 'shortcut points to the installed program'
    $version=Get-ItemPropertyValue "$reg\Install" -Name DisplayVersion
    Assert-Setup ($version -eq $bundle.GetName().Version.ToString(3)) 'installed version in registry'
    $prefs=Join-Path $root 'TOKENER\settings.json'
    Assert-Setup (!(Test-Path $prefs)) 'setup does not imply consent'
    New-Item -ItemType Directory -Path (Split-Path $prefs) -Force | Out-Null
    Set-Content -LiteralPath $prefs -Value 'test-prefs'
    Set-Content -LiteralPath $app -Value 'previous-version'
    $blocked=[IO.File]::OpenRead($remover)
    try { Test-SetupExit @('/silent') 1 'blocked second file fails upgrade' }
    finally { $blocked.Dispose() }
    Assert-Setup ((Get-FileHash $app).Hash -ne $binary -and (Get-Content $app -First 1) -eq 'previous-version') 'original app restored on failure'
    Test-SetupExit @('/silent') 0 'upgrade after unlocking files'
    Assert-Setup ((Get-FileHash $app).Hash -eq $binary -and (Get-Content $prefs) -eq 'test-prefs') 'preferences survive upgrade'
    $extra=Join-Path (Split-Path $app) 'unrelated.txt'
    Set-Content -LiteralPath $extra 'preserve'
    New-Item -Path "$reg\Run" -Force | Out-Null
    New-ItemProperty -LiteralPath "$reg\Run" -Name TOKENER -Value ('"'+$app+'"') | Out-Null
    $custom=Join-Path $dir '应用 目录'
    $destination=Join-Path $custom 'TOKENER'
    $moved=Join-Path $destination 'TOKENER.exe'
    $switch='/dir="'+$custom+'"'
    Test-SetupExit @('/silent','/dir=relative') 1 'reject relative path'
    New-Item -ItemType Directory -Path $destination | Out-Null
    Set-Content -LiteralPath $moved -Value 'unrelated'
    Test-SetupExit @('/silent',$switch) 1 'refuse occupied migration target'
    Assert-Setup ((Get-Content $moved) -eq 'unrelated' -and (Test-Path $app)) 'existing files preserved'
    Remove-Item -LiteralPath $moved
    $blocked=[IO.File]::OpenRead($remover)
    try { Test-SetupExit @('/silent',$switch) 1 'rollback migration if old uninstaller is locked' }
    finally { $blocked.Dispose() }
    Assert-Setup ((Get-FileHash $app).Hash -eq $binary -and !(Test-Path $moved)) 'migration rollback restores original app'
    Test-SetupExit @('/silent',$switch) 0 'move to custom folder with spaces and Chinese characters'
    Assert-Setup ((Get-FileHash $moved).Hash -eq $binary -and !(Test-Path $app) -and !(Test-Path $remover)) 'move app and uninstaller'
    Assert-Setup ((Get-ItemPropertyValue "$reg\Install" InstallLocation) -eq $destination -and
        (Get-ItemPropertyValue "$reg\Run" TOKENER) -eq ('"'+$moved+'"') -and
        (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -eq $moved) 'all launch paths updated'
    Test-SetupExit @('/silent') 0 'upgrade remembers custom location'
    $runtime=Join-Path $destination 'runtime-0.180.0-x64'
    New-Item -ItemType Directory -Path $runtime | Out-Null
    Set-Content -LiteralPath "$runtime\codex.exe" -Value 'fixture'
    Test-SetupExit @('/silent','/uninstall') 0 'silent uninstall'
    Assert-Setup (!(Test-Path $destination)) 'custom uninstall removes empty program directory'
    Assert-Setup (!(Test-Path $link) -and !(Test-Path "$reg\Install") -and !(Test-Path $app) -and !(Test-Path $remover)) 'remove only managed app files and shortcut'
    Assert-Setup ((Test-Path $extra) -and (Get-Content $prefs) -eq 'test-prefs') 'preserve unrelated files and preferences'
    Assert-Setup ($null -eq (Get-ItemProperty "$reg\Run").TOKENER) 'remove owned startup entry'
    Test-SetupExit @('/silent','/uninstall') 0 'uninstall is idempotent'
    Test-SetupExit @('/silent',('/dir="'+$destination+'"')) 0 'new custom install'
    Assert-Setup ((Test-Path $moved) -and !(Test-Path "$destination\TOKENER")) 'no duplicate product subfolder'
    Test-SetupExit @('/silent','/uninstall') 0 'custom cleanup'
} finally {
    if ($owned -and $mark -match '^TOKENER-QA-[0-9a-f]{32}$' -and $dir -eq (Join-Path $base $mark) -and
        (Test-Path $dir) -and (Resolve-Path -LiteralPath $dir).Path -eq $dir -and !(Get-Item $dir).LinkType) {
        foreach ($relative in 'SetupQA.exe','SetupCorruptQA.exe','SetupQA.cs','wrong.txt','Start\TOKENER.lnk','Profile\TOKENER\settings.json',
                 '应用 目录\TOKENER\TOKENER.exe','应用 目录\TOKENER\Uninstall.exe','应用 目录\TOKENER\runtime-0.180.0-x64\codex.exe',
                 'Profile\Programs\TOKENER\unrelated.txt','Profile\Programs\TOKENER\TOKENER.exe','Profile\Programs\TOKENER\Uninstall.exe') {
            $file=Join-Path $dir $relative
            if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
            # A just-exited installer can still be locked briefly by Windows.
            for ($attempt=0; ; $attempt++) {
                try { [IO.File]::Delete($file); break }
                catch [IO.IOException],[UnauthorizedAccessException] {
                    if ($attempt -ge 10) { throw }
                    Start-Sleep -Milliseconds 250
                }
            }
        }
        foreach ($name in '应用 目录\TOKENER\runtime-0.180.0-x64','应用 目录\TOKENER','应用 目录','Start','Profile\Programs\TOKENER','Profile\Programs','Profile\TOKENER','Profile') {
            $folder=Join-Path $dir $name
            if (Test-Path -LiteralPath $folder) { [IO.Directory]::Delete($folder,$false) }
        }
        [IO.Directory]::Delete($dir,$false)
    }
    if ($owned -and $key -eq "Software\$mark" -and $mark -match '^TOKENER-QA-[0-9a-f]{32}$') {
        foreach ($sub in "$key\Install","$key\Run",$key) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($sub,$false) }
    }
    Pop-Location
}
