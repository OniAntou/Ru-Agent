<#
.SYNOPSIS
  Checks one pinned plugin runtime (ADR 0044 amendment) before its pin goes into PluginRuntimes.cs: the download
  matches the pinned size and SHA-256, every .exe's Authenticode signature is reported, and the program answers
  `initialize` and `tools/list` as a stdio MCP server.

.DESCRIPTION
  It downloads one archive to a new temp folder, checks size and SHA-256, unpacks it, reports each .exe's signature,
  starts the named executable with the given arguments and environment, sends `initialize` and `tools/list` (no tool is
  called), prints what came back, stops the process tree and deletes the folder. It never runs an installer, registers
  a task or edits PATH. Run it yourself: it downloads and executes a third-party program.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check_runtime_pin.ps1 `
    -Url https://github.com/github/github-mcp-server/releases/download/v2.3.0/github-mcp-server_Windows_x86_64.zip `
    -ExpectedBytes 9844592 -ExpectedSha256 15b658171f82622975f9d72037c7ad1ce8a5124cd1d516925c19c908a5b646d8 `
    -Executable github-mcp-server.exe -Arguments stdio -Env @{ GITHUB_PERSONAL_ACCESS_TOKEN = 'not-a-real-token' }
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Url,
    [Parameter(Mandatory)][long]$ExpectedBytes,
    [Parameter(Mandatory)][string]$ExpectedSha256,
    [Parameter(Mandatory)][string]$Executable,
    [string]$Arguments = '',
    [hashtable]$Env = @{},
    [int]$TimeoutSeconds = 30,
    [int]$KeepOpenSeconds = 4,
    [switch]$KeepFiles
)

$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetTempPath()) ('ru-runtime-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$zip = Join-Path $work 'package.zip'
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

    $program = $exes | Where-Object { $_.Name -eq $Executable } | Select-Object -First 1
    if (-not $program) { throw "$Executable is not in the archive." }

    # The requests go in a file read through cmd's `<`: no BOM, and end-of-input makes the server exit
    # (Windows PowerShell's own stdin writer prepends a BOM that strict servers reject as a parse error).
    $requests = Join-Path $work 'requests.jsonl'
    $lines = @(
        '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"ru-runtime-check","version":"0"}}}',
        '{"jsonrpc":"2.0","method":"notifications/initialized"}',
        '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}')
    [IO.File]::WriteAllBytes($requests, (New-Object System.Text.UTF8Encoding($false)).GetBytes(($lines -join "`n") + "`n"))

    # Some servers drop pending replies the moment stdin closes, so the pipe is kept open for a few seconds after the
    # requests (ping is the portable sleep in cmd) and only then ends, which also stops the server.
    $runner = Join-Path $work 'run.cmd'
    $pings = [Math]::Max(2, $KeepOpenSeconds + 1)
    $script = '@echo off' + "`r`n" + '(type "' + $requests + '" & ping -n ' + $pings + ' 127.0.0.1 >nul) | "' + $program.FullName + '" ' + $Arguments + "`r`n"
    [IO.File]::WriteAllText($runner, $script, (New-Object System.Text.ASCIIEncoding))

    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $env:ComSpec
    $info.Arguments = '/c "' + $runner + '"'
    $info.WorkingDirectory = $program.DirectoryName
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    foreach ($key in $Env.Keys) { $info.EnvironmentVariables[[string]$key] = [string]$Env[$key] }
    $process = [Diagnostics.Process]::Start($info)
    Write-Host "started: $Executable $Arguments (pid $($process.Id))"
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { throw "$Executable did not finish within $TimeoutSeconds s." }
    $replies = @($stdout.Result -split "`r?`n" | Where-Object { $_.Trim() })
    if ($replies.Count -lt 2) { throw "Expected replies to initialize and tools/list, got $($replies.Count). stderr: $($stderr.Result)" }
    $initialize = $replies[0] | ConvertFrom-Json
    if (-not $initialize.result) { throw "initialize failed: $($replies[0])" }
    Write-Host ("initialize -> server {0} {1}, protocol {2}" -f $initialize.result.serverInfo.name, $initialize.result.serverInfo.version, $initialize.result.protocolVersion)
    $names = @(($replies[1] | ConvertFrom-Json).result.tools | ForEach-Object { $_.name })
    Write-Host ("tools/list -> {0} tools: {1}" -f $names.Count, ($names -join ', '))
    Write-Host ("exit code after stdin EOF: {0}" -f $process.ExitCode)
    $errorText = $stderr.Result.Trim()
    if ($errorText) { Write-Host ('stderr : ' + $errorText.Substring(0, [Math]::Min(400, $errorText.Length))) }
    Write-Host ''
    Write-Host 'RESULT: the pinned program answered initialize and tools/list over stdio, then exited on stdin EOF.'
}
finally {
    if ($process -and -not $process.HasExited) { & taskkill.exe /PID $process.Id /T /F | Out-Null }
    if ($KeepFiles) { Write-Host "kept   : $work" }
    elseif (Test-Path $work) { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
}
