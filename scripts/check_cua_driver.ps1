<#
.SYNOPSIS
  Checks whether a pinned Cua Driver release runs as a bare `cua-driver mcp` stdio server on Windows,
  with no daemon, no autostart task and no elevation.

.DESCRIPTION
  This is the fact the Cua plugin's "turn it on and it works" design depends on (ADR 0044 amendment).
  It downloads one pinned release zip to a new temp folder, checks its size and SHA-256 against the
  pins below, reports the Authenticode signature of every .exe, then starts `cua-driver.exe mcp`,
  sends `initialize` and `tools/list` over stdio (no tool is called), prints what came back, and stops
  the process tree. It never runs the vendor installer, registers a scheduled task or edits PATH.

  The pins are the GitHub release's own asset digests for cua-driver-rs-v0.70.2 (a pre-release).
  Run it yourself: it downloads and executes a third-party program.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check_cua_driver.ps1
#>
[CmdletBinding()]
param(
    [string]$Url = 'https://github.com/trycua/cua/releases/download/cua-driver-rs-v0.70.2/cua-driver-rs-0.70.2-windows-x86_64.zip',
    [long]$ExpectedBytes = 32942191,
    [string]$ExpectedSha256 = 'a47d9160e985849ceaabea71e3e9e0ef88e1daab27241d22a1f5d357df074a7f',
    [int]$TimeoutSeconds = 30,
    [switch]$KeepFiles
)

$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetTempPath()) ('ru-cua-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$zip = Join-Path $work 'cua-driver.zip'
$extract = Join-Path $work 'unpacked'
$process = $null

try {
    Write-Host "Downloading $Url"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing
    $length = (Get-Item $zip).Length
    $hash = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash.ToLowerInvariant()
    Write-Host ("size   : {0} (expected {1})" -f $length, $ExpectedBytes)
    Write-Host ("sha256 : {0}" -f $hash)
    if ($length -ne $ExpectedBytes -or $hash -ne $ExpectedSha256.ToLowerInvariant()) {
        throw 'The download does not match the pinned size and SHA-256. Nothing was run.'
    }

    Expand-Archive -Path $zip -DestinationPath $extract
    $exes = Get-ChildItem -Path $extract -Recurse -Filter *.exe
    foreach ($exe in $exes) {
        $signature = Get-AuthenticodeSignature -FilePath $exe.FullName
        $subject = if ($signature.SignerCertificate) { $signature.SignerCertificate.Subject } else { '(none)' }
        Write-Host ("exe    : {0}  signature={1}  subject={2}" -f $exe.Name, $signature.Status, $subject)
    }

    $driver = $exes | Where-Object { $_.Name -eq 'cua-driver.exe' } | Select-Object -First 1
    if (-not $driver) { throw 'cua-driver.exe is not in the archive.' }

    # The three requests go in a file read through cmd's `<`: no BOM, and end-of-input makes the server exit
    # (Windows PowerShell's own stdin writer prepends a BOM that the server rejects as a parse error).
    $requests = Join-Path $work 'requests.jsonl'
    $lines = @(
        '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"ru-cua-check","version":"0"}}}',
        '{"jsonrpc":"2.0","method":"notifications/initialized"}',
        '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}')
    [IO.File]::WriteAllBytes($requests, (New-Object System.Text.UTF8Encoding($false)).GetBytes(($lines -join "`n") + "`n"))

    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $env:ComSpec
    $info.Arguments = '/c ""' + $driver.FullName + '" mcp < "' + $requests + '""'
    $info.WorkingDirectory = $driver.DirectoryName
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    $info.EnvironmentVariables['CUA_DRIVER_PERMISSION_MODE'] = 'standard'
    $info.EnvironmentVariables['CUA_DRIVER_RS_TELEMETRY_ENABLED'] = '0'
    $process = [Diagnostics.Process]::Start($info)
    Write-Host "started: cua-driver.exe mcp (pid $($process.Id)), telemetry off for this run"
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { throw "cua-driver mcp did not finish within $TimeoutSeconds s." }
    $replies = @($stdout.Result -split "`r?`n" | Where-Object { $_.Trim() })
    if ($replies.Count -lt 2) { throw "Expected replies to initialize and tools/list, got $($replies.Count). stderr: $($stderr.Result)" }
    $initialize = $replies[0] | ConvertFrom-Json
    if (-not $initialize.result) { throw "initialize failed: $($replies[0])" }
    Write-Host ("initialize -> server {0} {1}, protocol {2}" -f $initialize.result.serverInfo.name, $initialize.result.serverInfo.version, $initialize.result.protocolVersion)
    $names = @(($replies[1] | ConvertFrom-Json).result.tools | ForEach-Object { $_.name })
    Write-Host ("tools/list -> {0} tools: {1}" -f $names.Count, ($names -join ', '))
    Write-Host ("exit code after stdin EOF: {0}" -f $process.ExitCode)
    if ($stderr.Result.Trim()) { Write-Host ('stderr : ' + $stderr.Result.Trim().Substring(0, [Math]::Min(400, $stderr.Result.Trim().Length))) }

    Write-Host ''
    Write-Host 'RESULT: bare `cua-driver mcp` answered initialize and tools/list over stdio, then exited on stdin EOF.'
    Write-Host 'Report whether Windows asked for elevation (UAC) or opened any window while this ran.'
}
finally {
    if ($process -and -not $process.HasExited) { & taskkill.exe /PID $process.Id /T /F | Out-Null }
    if ($KeepFiles) { Write-Host "kept   : $work" }
    elseif (Test-Path $work) { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
}
