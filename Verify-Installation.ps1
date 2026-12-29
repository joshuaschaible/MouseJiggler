param(
    [string]$ApplicationDirectory = $PSScriptRoot,
    [string]$DescriptorPath = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MouseJiggler\streamdeck.json'),
    [switch]$SkipConnection,
    [switch]$SkipSourceCheck
)
$ErrorActionPreference = 'Stop'
$applicationPath = [IO.Path]::GetFullPath($ApplicationDirectory)
$executable = Join-Path $applicationPath 'MouseJiggler.exe'
$manifest = Get-Content -LiteralPath (Join-Path $applicationPath 'app-build.json') -Raw | ConvertFrom-Json
if ($manifest.schemaVersion -ne 1 -or $manifest.protocolVersion -ne 1) { throw 'Unsupported app build manifest.' }
$actualHash = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
if ($actualHash -ne $manifest.executableSHA256) {
    throw 'MouseJiggler.exe differs from the recorded build. Restore or rebuild the companion app, then restart it. Check Dropbox conflicted copies if applicable.'
}
$version = [Reflection.AssemblyName]::GetAssemblyName($executable).Version.ToString(3)
if ($version -ne $manifest.appVersion) {
    throw 'MouseJiggler.exe version differs from app-build.json. Restore the matching build manifest.'
}
$sourceVerified = $false
if (-not $SkipSourceCheck) {
    $sourcePath = Join-Path $applicationPath 'MouseJiggler.cs'
    $updaterPath = Join-Path $applicationPath 'AppUpdates.cs'
    # Binary releases may omit both source files. A source build requires the complete pair.
    if ((Test-Path -LiteralPath $sourcePath) -or (Test-Path -LiteralPath $updaterPath)) {
        if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $updaterPath -PathType Leaf)) {
            throw 'Source verification requires both MouseJiggler.cs and AppUpdates.cs.'
        }
        if ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne $manifest.sourceSHA256) {
            throw 'MouseJiggler.cs differs from the recorded executable build. Rebuild the app before installing.'
        }
        if ((Get-FileHash -LiteralPath $updaterPath -Algorithm SHA256).Hash -ne $manifest.updaterSHA256) {
            throw 'AppUpdates.cs differs from the recorded executable build. Rebuild the app before installing.'
        }
        $sourceVerified = $true
    }
}
$result = [ordered]@{
    executable = $executable
    appVersion = $version
    executableSHA256 = $actualHash
    buildVerified = $true
    sourceVerified = $sourceVerified
}
if (-not $SkipConnection) {
    $descriptor = Get-Content -LiteralPath $DescriptorPath -Raw | ConvertFrom-Json
    if ($descriptor.protocolVersion -ne 1 -or $descriptor.pipeName -notmatch '^MouseJiggler\.StreamDeck\.[A-Za-z0-9_.-]{1,160}$') { throw 'Invalid connection descriptor.' }
    $serverProcess = Get-Process -Id $descriptor.processId -ErrorAction Stop
    $thisSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
    if ($serverProcess.SessionId -ne $thisSession) { throw 'Connection descriptor points to a different Windows session. Restart Mouse Jiggler in this session.' }
    if ($serverProcess.MainModule.FileName -ne $executable) { throw 'Connection descriptor points to a different Mouse Jiggler installation.' }
    $pipe = New-Object IO.Pipes.NamedPipeClientStream('.', $descriptor.pipeName, [IO.Pipes.PipeDirection]::InOut, [IO.Pipes.PipeOptions]::Asynchronous)
    try {
        $pipe.Connect(1500)
        $request = [Text.Encoding]::UTF8.GetBytes("status`n")
        $pipe.Write($request, 0, $request.Length)
        $buffer = New-Object byte[] 8192
        $length = 0
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do {
            $read = $pipe.BeginRead($buffer, $length, $buffer.Length - $length, $null, $null)
            try {
                if (-not $read.AsyncWaitHandle.WaitOne([Math]::Max(0, 2000 - [int]$clock.ElapsedMilliseconds))) {
                    $pipe.Dispose()
                    try { $null = $pipe.EndRead($read) } catch { }
                    throw 'App status request timed out.'
                }
                $count = $pipe.EndRead($read)
            } finally { $read.AsyncWaitHandle.Dispose() }
            if ($count -eq 0) { throw 'App closed the status connection.' }
            $length += $count
            $responseText = [Text.Encoding]::UTF8.GetString($buffer, 0, $length)
            if ($length -eq $buffer.Length -and -not $responseText.Contains("`n")) { throw 'App response is too large.' }
        } until ($responseText.Contains("`n"))
        $response = $responseText.Split("`n")[0] | ConvertFrom-Json
        if ($response.ok -ne $true -or $response.running -ne $true -or $response.protocolVersion -ne 1 -or $response.active -isnot [bool] -or $response.processId -ne $descriptor.processId) { throw 'App returned an invalid or mismatched status.' }
        $result.processId = $response.processId
        $result.sessionId = $serverProcess.SessionId
        $result.active = $response.active
        $result.connectionVerified = $true
    } finally { $pipe.Dispose() }
}
[pscustomobject]$result | ConvertTo-Json
