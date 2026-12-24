# Assemble a local, allowlisted source tree and release assets. No publish or network operations.
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $app=Get-Item -LiteralPath 'dist\TOKENER.exe'
    $setup=Get-Item -LiteralPath 'dist\TOKENERSetup.exe'
    $version=[version]$app.VersionInfo.FileVersion
    $label=$version.ToString(3)
    if ($app.Length -lt 100MB -or [version]$setup.VersionInfo.FileVersion -ne $version) {
        throw 'Build matching standalone binaries with release.ps1 first.'
    }
    foreach ($file in 'README.md','dist\README.txt','src\Panel.xaml','src\Quota.cs','setup\Setup.cs','src\App.cs','app.manifest','CHANGELOG.md') {
        if (!(Select-String -LiteralPath $file -Pattern $label -SimpleMatch -Quiet -Encoding utf8)) { throw "Check version in $file" }
    }
    $inputs=Get-ChildItem src,setup -File | Where-Object Extension -In '.cs','.xaml'
    if ($inputs.Where({$_.LastWriteTimeUtc -gt $setup.LastWriteTimeUtc}).Count) { throw 'Build is older than the source.' }
    & .\tests\SetupChecks.ps1

    $base=Join-Path (Resolve-Path '.dev').Path "GitHub-TOKENER-v$label"
    if (Test-Path -LiteralPath $base) { $base+='-'+(Get-Date -Format yyyyMMdd-HHmmss) }
    $repo=Join-Path $base '01-Repository'
    $assets=Join-Path $base '02-Release'
    New-Item -ItemType Directory -Path $repo,$assets | Out-Null
    foreach ($folder in 'src','setup','tests','assets','third-party','dist') {
        New-Item -ItemType Directory -Path (Join-Path $repo $folder) | Out-Null
    }
    $files=@('.gitignore','.gitattributes','app.manifest','build.ps1','release.ps1','package.ps1',
        'PRIVACY.md','README.md','CHANGELOG.md','RELEASING.md','dist\README.txt',
        'assets\TOKENER.ico','assets\TOKENER.svg','assets\logo.png','assets\tray.png','assets\Icon.cs',
        'third-party\LICENSE-Codex.txt','third-party\NOTICE-Codex.txt','setup\Setup.cs')
    $files+=@('Alert.xaml','Alerts.cs','Analysis.cs','App.cs','AtomicFile.cs','Badge.xaml','Budget.cs',
        'GoalView.cs','Inbox.cs','Motion.cs','Navigation.cs','Panel.xaml','Preferences.cs','Privacy.cs',
        'Privacy.xaml','Quota.cs','ReportView.cs','Row.xaml','Shortcuts.cs','Sync.cs','Taskbar.cs','Theme.xaml','TokenChart.cs','Tray.cs',
        'Visuals.cs') | ForEach-Object { "src\$_" }
    $files+=@('AlertTests.cs','AnalysisTests.cs','ProductTests.cs','QuotaTests.cs','SetupChecks.ps1','Smoke.ps1','SlideProbe.cs','SlideProbe.ps1') |
        ForEach-Object { "tests\$_" }
    $files+=@('Light','Dark','Login','Analysis','Goals','Goals-Dark','Budget','Calendar','Calendar-Dark','Inbox','Sync',
        'Presentation','General','Appearance','Pro','Business','Enterprise','Free','Privacy','Settings','Selected','ResetCards') |
        ForEach-Object { "dist\Preview-$_.png" }
    foreach ($path in $inputs) {
        $relative=$path.FullName.Substring($PSScriptRoot.Length+1)
        if ($relative -notin $files) {throw "Review source not yet on package allowlist: $relative"}
    }
    foreach ($file in $files) {
        $entry=Get-Item -LiteralPath $file -Force
        if ($entry.LinkType) {throw "Unexpected link $file"}
        Copy-Item -LiteralPath $entry.FullName -Destination (Join-Path $repo $file) -Force
    }
    foreach ($file in 'dist\TOKENER.exe','dist\TOKENERSetup.exe','dist\README.txt','PRIVACY.md') {
        Copy-Item -LiteralPath $file -Destination $assets
    }
    $manifest=Get-ChildItem $assets -File | Sort-Object Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name
    }
    $manifest | Set-Content -LiteralPath "$assets\SHA256SUMS.txt" -Encoding ascii
    $manifest | Set-Content -LiteralPath "dist\SHA256SUMS.txt" -Encoding ascii
    Copy-Item -LiteralPath 'PRIVACY.md' -Destination 'dist\PRIVACY.md' -Force

    $news=Get-Content -LiteralPath 'CHANGELOG.md' -Raw -Encoding UTF8
    $latest=($news -split '(?m)^## ')[1].Trim()
    @("# TOKENER v$latest",'','Windows 11 x64 · .NET Framework 4.8+','',
        '安装版请选择 TOKENERSetup.exe。需要免安装版请选择 TOKENER.exe。两者任选其一。',
        '首次使用或从 2.x 升级需要确认隐私协议。本地会话读取默认关闭。',
        '下载后可用 SHA256SUMS.txt 核对文件，详见 README.txt。') |
        Set-Content -LiteralPath "$base\Release-notes.md" -Encoding utf8

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=Join-Path $base "TOKENER-v$label-source.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($repo,$zip)
    $check=[IO.Compression.ZipFile]::OpenRead($zip)
    try {
        if ($check.Entries.Count -ne $files.Count) { throw 'Source archive file count mismatch.' }
        foreach ($entry in $check.Entries) {
            $name=$entry.FullName.Replace('/','\')
            if ($name -notin $files) { throw "Unexpected source file $name" }
            $data=$entry.Open()
            try { $value=(Get-FileHash -InputStream $data).Hash } finally { $data.Dispose() }
            if ($value -ne (Get-FileHash -LiteralPath $name).Hash) { throw "Archive mismatch $name" }
        }
    } finally { $check.Dispose() }
    "PASS verified $($files.Count) source archive entries"
    "Staged locally at $base"
} finally { Pop-Location }
