# Assemble a local, allowlisted source tree and release assets. No publish or network operations.
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $app=Get-Item -LiteralPath '.dev\stage\TOKENER.exe'
    $setup=Get-Item -LiteralPath 'dist\TOKENERSetup.exe'
    $version=[version]$app.VersionInfo.FileVersion
    $label=$version.ToString(3)
    if ($app.Length -lt 100MB -or [version]$setup.VersionInfo.FileVersion -ne $version) {
        throw 'Build the bundled installer with release.ps1 first.'
    }
    foreach ($file in 'README.md','README.en.md','docs\README.txt','docs\guide.md','src\Panel.xaml','src\Quota.cs','setup\Setup.cs','src\App.cs','src\app.manifest','CHANGELOG.md') {
        if (!(Select-String -LiteralPath $file -Pattern $label -SimpleMatch -Quiet -Encoding utf8)) { throw "Check version in $file" }
    }
    $inputs=Get-ChildItem src,setup -File | Where-Object Extension -In '.cs','.xaml'
    $inputs+=Get-ChildItem assets -File -Filter '*.cs'
    $inputs+=Get-Item -LiteralPath 'src\app.manifest'
    $inputs+=Get-ChildItem docs\legal -File -Filter '*.md'
    $localArt=Get-ChildItem assets -File | Where-Object { $_.Name -match '^(Pet.*\.png|Coffee\.jpg|TOKENER\.ico)$' }
    if (($inputs+$localArt).Where({$_.LastWriteTimeUtc -gt $setup.LastWriteTimeUtc}).Count) { throw 'Build is older than the source.' }

    # Explicit inputs only. Outputs, user screenshots and developer tools stay local.
    $files=@('.gitignore','.gitattributes','build.ps1','release.ps1','package.ps1',
        'README.md','README.en.md','CHANGELOG.md','src\app.manifest','setup\Setup.cs',
        'third-party\LICENSE-Codex.txt','third-party\NOTICE-Codex.txt',
        'docs\guide.md','docs\README.txt','docs\RELEASING.md',
        'docs\legal\TERMS.md','docs\legal\TERMS.en.md','docs\legal\PRIVACY.md','docs\legal\PRIVACY.en.md')
    $files+=@('assets\PetThumbs.cs','assets\PetFrames.cs','assets\Icon.cs')
    $files+=@('Alert.xaml','Alerts.cs','Analysis.cs','App.cs','AtomicFile.cs','Badge.xaml','Budget.cs',
        'FocusLane.xaml','FocusPlanner.cs','PlannerView.cs','GoalView.cs','Inbox.cs','Motion.cs','Navigation.cs','Panel.xaml','Preferences.cs','Privacy.cs',
        'Privacy.xaml','Quota.cs','ReportView.cs','Row.xaml','Shortcuts.cs','Sync.cs','Taskbar.cs','Theme.xaml','TokenChart.cs','Tray.cs',
        'Pet.xaml','PetMenu.xaml','PetMenu.cs','PetArt.cs','PetLife.cs','PetRings.cs','PetView.cs','PetSettings.cs','DesktopPet.cs',
        'ReadingTip.cs','ReadingTip.xaml','Replay.cs','ReplayView.cs','Visuals.cs','Ui.cs') | ForEach-Object { "src\$_" }
    $files+=@('AlertTests.cs','AnalysisTests.cs','FocusTests.cs','ProductTests.cs','PetTests.cs','ReplayTests.cs','QuotaTests.cs','SetupChecks.ps1','Smoke.ps1','SlideProbe.cs','SlideProbe.ps1') |
        ForEach-Object { "tests\$_" }

    foreach ($path in $inputs) {
        $relative=$path.FullName.Substring($PSScriptRoot.Length+1)
        if ($relative -cnotin $files) { throw "Review source not yet on package allowlist: $relative" }
    }
    foreach ($file in $files) {
        if ($file -notmatch '\.(cs|xaml|manifest|md|txt|ps1|gitattributes|gitignore)$') { throw "Only source and documentation belong in the repository: $file" }
        $entry=Get-Item -LiteralPath $file -Force
        if ($entry.LinkType -or $entry.PSIsContainer) { throw "Unexpected input $file" }
    }

    # Keep documentation text-only and check links against the exact case in the archive.
    foreach ($doc in $files | Where-Object { $_ -like '*.md' }) {
        $body=Get-Content -LiteralPath $doc -Raw -Encoding UTF8
        if ($body -match '<img\b|!\[') { throw "Unexpected embedded image in $doc" }
        $parent=Split-Path -Parent (Join-Path $PSScriptRoot $doc)
        foreach ($link in [regex]::Matches($body,'(?:\]\(|\bsrc=")([^")\s#?]+)')) {
            $url=$link.Groups[1].Value
            if ($url -match '^https?://') { continue }
            $full=[IO.Path]::GetFullPath((Join-Path $parent $url))
            if (!$full.StartsWith($PSScriptRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw "External file in $doc" }
            $relative=$full.Substring($PSScriptRoot.Length+1)
            if ($relative -cnotin $files) { throw "Broken local link in $doc -> $url" }
        }
    }

    & .\tests\SetupChecks.ps1
    $latest=((Get-Content CHANGELOG.md -Raw -Encoding UTF8) -split '(?m)^## ')[1].Trim()
    $sections=$latest -split '(?m)^### English\s*$',2
    if (($sections[0] -split '\r?\n')[0] -ne $label) { throw 'First changelog entry must match the installer version.' }
    $docs="https://github.com/Pengluxin/TOKENER/blob/v$label/docs"
    @(
        "Windows 11 x64 · .NET Framework 4.8+",''
        '下载 **TOKENERSetup.exe** 安装或升级。可用同一版本的 **SHA256SUMS.txt** 核对文件。',''
        '## 本次更新','',($sections[0].Substring($label.Length).Trim()),''
        "[使用指南]($docs/guide.md) · [服务条款]($docs/legal/TERMS.md) · [隐私协议]($docs/legal/PRIVACY.md)",''
        '## English',''
        'Run **TOKENERSetup.exe** to install or upgrade. Verify the download against **SHA256SUMS.txt**.',''
        if ($sections.Count -gt 1) { $sections[1].Trim(); '' }
        "[English guide](https://github.com/Pengluxin/TOKENER/blob/v$label/README.en.md) · [Terms]($docs/legal/TERMS.en.md) · [Privacy]($docs/legal/PRIVACY.en.md)"
    ) | Set-Content -LiteralPath '.dev\stage\Release-notes.md' -Encoding UTF8
    $sha=(Get-FileHash -LiteralPath $setup.FullName).Hash.ToLowerInvariant()
    "$sha  TOKENERSetup.exe" | Set-Content -LiteralPath 'dist\SHA256SUMS.txt' -Encoding ASCII

    # Keep the repository, two release attachments and the release text separate.
    $name="TOKENER-v$label"
    $out=New-Item -ItemType Directory -Path 'GitHub' -Force
    $archives=New-Item -ItemType Directory -Path '.dev\archives' -Force
    $base=Join-Path $out.FullName $name
    $repo=Join-Path $base '01-Repository'
    $targets=[ordered]@{
        'Release-notes.md'='.dev\stage\Release-notes.md'
        '02-Release\TOKENERSetup.exe'='dist\TOKENERSetup.exe'
        '02-Release\SHA256SUMS.txt'='dist\SHA256SUMS.txt'
    }
    foreach ($file in $files) { $targets["01-Repository\$file"]=$file }
    if ($out.LinkType -or $archives.LinkType) { throw 'Output folders must not be links.' }
    if (Test-Path -LiteralPath $base) {
        $previous=Get-Item -LiteralPath $base -Force
        if ($previous.LinkType -or !$previous.PSIsContainer -or $previous.Parent.FullName -ne $out.FullName -or
            !(Test-Path -LiteralPath "$base\Release-notes.md") -or (Test-Path -LiteralPath "$repo\.git")) {
            throw "Not a generated staging folder: $base"
        }
        $old=Get-ChildItem -LiteralPath $base -Force -Recurse
        if ($old | Where-Object LinkType) { throw 'Unexpected link in previous package.' }
        $same=@($old | Where-Object { !$_.PSIsContainer }).Count -eq $targets.Count
        foreach ($entry in $old) {
            if (!$same) { break }
            $key=$entry.FullName.Substring($base.Length+1)
            if ($entry.PSIsContainer) {
                $same=$null -ne ($targets.Keys | Where-Object { $_.StartsWith($key+'\') } | Select-Object -First 1)
            } else {
                $same=$key -cin $targets.Keys -and (Get-FileHash -LiteralPath $entry.FullName).Hash -eq
                    (Get-FileHash -LiteralPath $targets[$key]).Hash
            }
        }
        if (!$same) {
            $backup=Join-Path $archives.FullName "$name-$(Get-Date -Format yyyyMMdd-HHmmss-fff)"
            Move-Item -LiteralPath $previous.FullName -Destination $backup
            "Previous local snapshot preserved at $backup"
        }
    }
    if (!(Test-Path -LiteralPath $base)) {
        foreach ($key in $targets.Keys) {
            $destination=Join-Path $base $key
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            Copy-Item -LiteralPath $targets[$key] -Destination $destination
        }
    }
    if ((Get-FileHash -LiteralPath "$base\02-Release\TOKENERSetup.exe").Hash -ne $sha) { throw 'Installer copy failed.' }

    # ZIP paths use forward slashes on every runtime, including Windows PowerShell 5.1.
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $zip=Join-Path $archives.FullName "$name-source.zip"
    $temp=Join-Path $archives.FullName "$name-$([guid]::NewGuid().ToString('N')).tmp"
    $source=[IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($source,(Join-Path $repo $file),$file.Replace('\','/')) | Out-Null
        }
    } finally { $source.Dispose() }
    $check=[IO.Compression.ZipFile]::OpenRead($temp)
    try {
        if ($check.Entries.Count -ne $files.Count) { throw 'Source archive file count mismatch.' }
        foreach ($entry in $check.Entries) {
            $file=$entry.FullName.Replace('/','\')
            if ($file -cnotin $files) { throw "Unexpected source file $file" }
            $data=$entry.Open()
            try { $value=(Get-FileHash -InputStream $data).Hash } finally { $data.Dispose() }
            if ($value -ne (Get-FileHash -LiteralPath $file).Hash) { throw "Archive mismatch $file" }
        }
    } finally { $check.Dispose() }
    Move-Item -LiteralPath $temp -Destination $zip -Force
    "PASS verified $($files.Count) source archive entries"
    "Source archive: $zip"
    "Staged locally at $base"
} finally { Pop-Location }
