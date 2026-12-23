param([switch]$AppOnly, [switch]$Test, [switch]$Bundle)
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
    $app = @('/target:winexe','/win32manifest:app.manifest')
    function Invoke-MeterCompiler([string[]]$Options) {
        & $csc @common @Options
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }
    }
    New-Item -ItemType Directory -Force -Path dist,.dev | Out-Null
    $libs = $wpf + @('/r:System.Web.Extensions.dll,UIAutomationClient.dll,UIAutomationTypes.dll')
    $resources = @('/resource:PRIVACY.md,PRIVACY.md') + @(Get-ChildItem src\*.xaml | ForEach-Object { "/resource:src\$($_.Name),$($_.Name)" })
    if ($Bundle) {
        $resources += @('/resource:.dev\redistrib\codex.gz,codex.gz','/resource:.dev\redistrib\LICENSE-Codex.txt,LICENSE-Codex.txt','/resource:.dev\redistrib\NOTICE-Codex.txt,NOTICE-Codex.txt')
    }
    Invoke-MeterCompiler ($app + $libs + $resources + @('/out:dist\TOKENER.exe','src\*.cs'))
    if (-not $AppOnly) {
        Invoke-MeterCompiler ($app + @('/r:Microsoft.CSharp.dll','/out:.dev\Remove.exe','setup\*.cs'))
        Invoke-MeterCompiler ($app + @('/r:Microsoft.CSharp.dll','/out:dist\TOKENERSetup.exe','/resource:.dev\Remove.exe,Remove.exe','/resource:dist\TOKENER.exe,TOKENER.exe','setup\*.cs'))
    }
    if ($Test) {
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
    Get-ChildItem 'dist\*.exe' | Select-Object Name,Length,LastWriteTime
} finally { Pop-Location }

