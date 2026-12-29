param([string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4 compiler is unavailable.' }
$stage = Join-Path $PSScriptRoot ('artifacts\app-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
$source = Join-Path $PSScriptRoot 'MouseJiggler.cs'
$updater = Join-Path $PSScriptRoot 'AppUpdates.cs'
$stagedSource = Join-Path $stage 'MouseJiggler.cs'
$stagedUpdater = Join-Path $stage 'AppUpdates.cs'
Copy-Item -LiteralPath $source -Destination $stagedSource
Copy-Item -LiteralPath $updater -Destination $stagedUpdater
$sourceHash = (Get-FileHash -LiteralPath $stagedSource -Algorithm SHA256).Hash
$updaterHash = (Get-FileHash -LiteralPath $stagedUpdater -Algorithm SHA256).Hash
$executable = Join-Path $stage 'MouseJiggler.exe'
& $compiler /nologo /target:winexe "/out:$executable" "/win32icon:$PSScriptRoot\MouseJiggler.ico" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll $stagedSource $stagedUpdater
if ($LASTEXITCODE -ne 0) { throw 'App compilation failed; existing executable was not replaced.' }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $sourceHash -or
    (Get-FileHash -LiteralPath $updater -Algorithm SHA256).Hash -ne $updaterHash) {
    throw 'Source changed during compilation; existing executable was not replaced.'
}
if (-not [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($executable)).Contains('StreamDeckServer')) {
    throw 'Build is missing the Stream Deck integration; existing executable was not replaced.'
}
$manifest = [ordered]@{
    schemaVersion = 1
    protocolVersion = 1
    appVersion = [Reflection.AssemblyName]::GetAssemblyName($executable).Version.ToString(3)
    sourceSHA256 = $sourceHash
    updaterSHA256 = $updaterHash
    executableSHA256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
}
$destination = Join-Path $outputPath 'MouseJiggler.exe'
Copy-Item -LiteralPath $executable -Destination $destination -Force
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outputPath 'app-build.json') -Encoding UTF8
if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $manifest.executableSHA256) { throw 'Copied executable failed verification.' }
Write-Output "Built $destination"
