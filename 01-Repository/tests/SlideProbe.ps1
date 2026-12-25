param([string]$Exe=".dev\stage\TOKENER.exe")
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $csc = & $vswhere -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    & $csc /nologo /codepage:65001 /target:exe /win32manifest:src\app.manifest "/lib:$fx,$fx\WPF" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll /out:.dev\SlideProbe.exe tests\SlideProbe.cs
    if ($LASTEXITCODE) {throw 'Compile failed'}
    & .\.dev\SlideProbe.exe (Resolve-Path -LiteralPath $Exe).Path
    if ($LASTEXITCODE) {throw 'Slide probe failed'}
} finally {Pop-Location}

