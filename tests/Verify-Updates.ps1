param(
    [switch]$Live,
    [string]$ExpectedExecutable,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $project 'artifacts\updates' }
$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework compiler was not found.' }
$testExe = Join-Path $outputPath 'MouseJiggler.UpdateChecks.exe'
$sources = @(
    (Join-Path $project 'MouseJiggler.cs')
    (Join-Path $project 'AppUpdates.cs')
    (Join-Path $PSScriptRoot 'UpdateChecks.cs')
)
& $compiler /nologo /target:exe /main:MouseJigglerApp.UpdateChecks "/out:$testExe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll @sources
if ($LASTEXITCODE -ne 0) { throw 'Update-check compilation failed.' }

$arguments = @()
$report = 'results.txt'
if ($Live) {
    # This mode downloads the public release into memory and only compares bytes.
    if (-not $ExpectedExecutable) { $ExpectedExecutable = Join-Path $project 'MouseJiggler.exe' }
    $arguments = @('--live', (Resolve-Path -LiteralPath $ExpectedExecutable).Path)
    $report = 'live-results.txt'
}
& $testExe @arguments | Tee-Object -FilePath (Join-Path $outputPath $report)
if ($LASTEXITCODE -ne 0) { throw 'Update checks failed.' }
