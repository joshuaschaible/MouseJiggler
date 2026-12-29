# Exercise a real in-place update and process handoff without touching the installed app.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$id = [Guid]::NewGuid().ToString('N')
$folder = Join-Path $project "artifacts\restart-$id"
$feed = Join-Path $folder 'feed'
New-Item -ItemType Directory -Path $feed -Force | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$source = [IO.File]::ReadAllText((Join-Path $project 'MouseJiggler.cs'))
$updates = [IO.File]::ReadAllText((Join-Path $project 'AppUpdates.cs'))

function Set-FixtureSource([string]$Name, [string]$From, [string]$To) {
    $text = Get-Variable -Name $Name -Scope Script -ValueOnly
    if ([regex]::Matches($text, [regex]::Escape($From)).Count -ne 1) { throw "Isolation target changed: $From" }
    Set-Variable -Name $Name -Scope Script -Value $text.Replace($From, $To)
}

Set-FixtureSource source 'Local\MouseJiggler.SingleInstance' "Local\MouseJiggler.Restart.$id"
Set-FixtureSource source 'MouseJigglerShowWindow' "MouseJigglerRestart$id"
Set-FixtureSource source 'StreamDeckEnabled = true;' 'StreamDeckEnabled = false;'
Set-FixtureSource source 'Visible = true,' 'Visible = false,'
Set-FixtureSource source 'LoadSettings();' 'startJigglingOnLaunch = true;'
Set-FixtureSource source 'private void SaveSettings()' 'private void SaveSettings() {} private void UnusedSave()'
Set-FixtureSource source 'Checked = IsStartupEnabled()' 'Checked = false'
Set-FixtureSource source 'private void RegisterWindowHotkeys()' 'private void RegisterWindowHotkeys() {} private void UnusedRegister()'
Set-FixtureSource source 'SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));' '/* no input */'
Set-FixtureSource source 'var form = new MainForm(silent, background, afterUpdate);' @'
var form = new MainForm(silent, background, afterUpdate);
var watchdog = new Timer { Interval = afterUpdate ? 300 : 12000 };
watchdog.Tick += delegate {
    File.WriteAllText(Path.Combine(Application.StartupPath, "result.txt"),
        AppUpdates.Current + "|" + afterUpdate + "|" + background + "|" + form.Visible + "|" + form.IsJiggling);
    Application.Exit();
};
watchdog.Start();
'@

# Only substitute transport and timing. Parsing, digest checks, replacement,
# relaunch arguments, single-instance coordination and idle behavior are real.
Set-FixtureSource updates 'FirstCheck = 30000' 'FirstCheck = 200'
Set-FixtureSource updates 'private static byte[] Get(Uri uri, int limit, bool asset)' @'
private static byte[] Get(Uri uri, int limit, bool asset)
{
    string file = asset ? Path.GetFileName(uri.AbsolutePath) : "latest.json";
    return File.ReadAllBytes(Path.Combine(Application.StartupPath, "feed", file));
}
private static byte[] UnusedGet(Uri uri, int limit, bool asset)
'@
Set-FixtureSource updates 'if (manual && !disposed) Notify(' 'File.WriteAllText(Path.Combine(Application.StartupPath, "error.txt"), ex.ToString()); if (manual && !disposed) Notify('

function New-TestApp([string]$Path, [string]$Code) {
    $app = Join-Path $Path 'MouseJiggler.exe'
    $main = Join-Path $Path 'MouseJiggler.cs'
    $updater = Join-Path $Path 'AppUpdates.cs'
    [IO.File]::WriteAllText($main, $source)
    [IO.File]::WriteAllText($updater, $Code)
    & $compiler /nologo /target:winexe "/out:$app" "/win32icon:$project\MouseJiggler.ico" /reference:System.Web.Extensions.dll $main $updater
    if ($LASTEXITCODE -ne 0) { throw 'Update fixture compilation failed.' }
    $version = [Reflection.AssemblyName]::GetAssemblyName($app).Version.ToString(3)
    @{schemaVersion=1; protocolVersion=1; appVersion=$version; executableSHA256=(Get-FileHash -LiteralPath $app).Hash} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Path 'app-build.json') -Encoding UTF8
}

New-TestApp $feed $updates
New-TestApp $folder ($updates -replace 'Assembly(File)?Version\("[\d.]+"\)', 'Assembly$1Version("0.0.0.0")')
$build = Get-Content -LiteralPath (Join-Path $feed 'app-build.json') -Raw | ConvertFrom-Json
$tag = "v$($build.appVersion)"
$assets = foreach ($name in 'MouseJiggler.exe','app-build.json') {
    $file = Get-Item -LiteralPath (Join-Path $feed $name)
    @{ name=$name; state='uploaded'; size=$file.Length; digest="sha256:$((Get-FileHash -LiteralPath $file.FullName).Hash)"
       browser_download_url="https://github.com/joshuaschaible/MouseJiggler/releases/download/$tag/$name" }
}
$json = @{tag_name=$tag; draft=$false; prerelease=$false; assets=$assets} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $feed 'latest.json'), $json)
$app = Join-Path $folder 'MouseJiggler.exe'
$before = (Get-FileHash -LiteralPath $app).Hash
$process = Start-Process -FilePath $app -ArgumentList '--background' -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(18000)) { throw 'Update fixture timed out.' }
$result = Join-Path $folder 'result.txt'
for ($i=0; $i -lt 100 -and !(Test-Path -LiteralPath $result); $i++) { Start-Sleep -Milliseconds 100 }
if (Test-Path -LiteralPath (Join-Path $folder 'error.txt')) { throw (Get-Content -LiteralPath (Join-Path $folder 'error.txt') -Raw) }
if ((Get-Content -LiteralPath $result -Raw) -ne "$($build.appVersion)|True|True|False|False" -or
    (Get-FileHash -LiteralPath "$app.previous").Hash -ne $before -or
    (Get-FileHash -LiteralPath $app).Hash -ne $build.executableSHA256) { throw "Incorrect handoff in $folder" }
& (Join-Path $project 'Verify-Installation.ps1') -ApplicationDirectory $folder -SkipSourceCheck -SkipConnection | Out-Null
Write-Output "PASS: Updated the running app to $tag, saved the previous app, restarted hidden and idle."
