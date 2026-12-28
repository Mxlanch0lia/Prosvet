# Builds payload/zapret and payload/telegram from pinned sources.
# Windows PowerShell 5.1 compatible. Safe to run again; -Force rebuilds.
# Requires: git, python (local Python is only used as a pip driver; target is Python 3.13 win_amd64).
param(
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Root = Split-Path -Parent $PSScriptRoot
$Payload = Join-Path $Root 'payload'
$Artifacts = Join-Path $Root 'artifacts'
$Downloads = Join-Path $Artifacts 'downloads'
$Wheels = Join-Path $Downloads 'wheels'

$ZapretVersion = '2.0.0'
$ZapretCommit = '7c8937de28e0cf6534e565f2ee3820450018e7f0'
$ZapretUrl = 'https://github.com/Flowseal/zapret-discord-youtube'

$TelegramVersion = '1.12.0'
$TelegramTag = 'v1.12.0'
$TelegramCommit = '3fc8b9ee984fc36f52d59b2323735dc8d681864d'
$TelegramUrl = 'https://github.com/Flowseal/tg-ws-proxy'

$PythonVersion = '3.13.9'
$PythonUrl = "https://www.python.org/ftp/python/$PythonVersion/python-$PythonVersion-embed-amd64.zip"
$PythonZipName = "python-$PythonVersion-embed-amd64.zip"
$PythonZipSha256 = '91d828c2da3a029b41699e918674a0cb379c02cf20dab9c501306885f837402a'

function Assert-ExitCode {
    param([string]$What, [int]$Code)
    if ($Code -ne 0) {
        throw "$What failed with exit code $Code"
    }
}

function Invoke-External {
    param([string]$What, [string[]]$Arguments, [string]$WorkingDirectory = $Root)
    Push-Location $WorkingDirectory
    try {
        $old = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        & $Arguments[0] @($Arguments[1..($Arguments.Count - 1)])
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $old
        Pop-Location
    }
    Assert-ExitCode -What $What -Code $code
}

function Get-FileSha256 {
    param([string]$Path)
    return (Get-FileHash -Path $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Remove-PathIfExists {
    param([string]$Path)
    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Recurse -Force
    }
}

function Copy-Tree {
    param([string]$Source, [string]$Destination)
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -LiteralPath $Source -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
    }
}

function New-StagingDir {
    param([string]$Target, [string]$Suffix)
    $path = "$Target.$Suffix"
    Remove-PathIfExists -Path $path
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    return $path
}

function Swap-Directory {
    param([string]$Staging, [string]$Target)
    $old = "$Target.old"
    Remove-PathIfExists -Path $old
    if (Test-Path -LiteralPath $Target) {
        Move-Item -LiteralPath $Target -Destination $old
    }
    try {
        Move-Item -LiteralPath $Staging -Destination $Target
    } catch {
        if ((Test-Path -LiteralPath $old) -and -not (Test-Path -LiteralPath $Target)) {
            Move-Item -LiteralPath $old -Destination $Target
        }
        throw
    }
    Remove-PathIfExists -Path $old
}

function Ensure-RepositoryClone {
    param([string]$Name, [string]$Url, [string]$Branch, [string]$ExpectedCommit, [switch]$Refresh)
    $clone = Join-Path $Downloads $Name
    $needClone = $Refresh -or -not (Test-Path -LiteralPath (Join-Path $clone '.git'))
    if (-not $needClone) {
        $head = (& git -C $clone rev-parse HEAD 2>$null)
        if ($LASTEXITCODE -ne 0 -or ($head -as [string]).Trim() -ne $ExpectedCommit) {
            $needClone = $true
        }
    }
    if ($needClone) {
        Remove-PathIfExists -Path $clone
        Invoke-External -What "git clone $Url" -Arguments @('git', 'clone', '--depth', '1', '--branch', $Branch, $Url, $clone)
    }
    $head = (& git -C $clone rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw "git rev-parse failed for $Name" }
    if ($head -ne $ExpectedCommit) {
        throw "$Name commit mismatch: expected $ExpectedCommit, got $head"
    }
    return $clone
}

function Build-Zapret {
    $target = Join-Path $Payload 'zapret'
    if ((Test-Path -LiteralPath $target) -and -not $Force) {
        Write-Host "payload/zapret exists, skipping (use -Force to rebuild)"
        return
    }
    $clone = Ensure-RepositoryClone -Name 'zapret-discord-youtube' -Url $ZapretUrl -Branch $ZapretVersion -ExpectedCommit $ZapretCommit -Refresh:$Force
    $staging = New-StagingDir -Target $target -Suffix 'new'
    Get-ChildItem -LiteralPath $clone -Force | Where-Object {
        $_.Name -notlike '.git*' -and $_.Name -ne '.github' -and $_.Name -ne '.service'
    } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $staging -Recurse -Force
    }
    Swap-Directory -Staging $staging -Target $target
    Write-Host "payload/zapret built from tag $ZapretVersion ($ZapretCommit)"
}

function Get-PythonEmbedZip {
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    $zip = Join-Path $Downloads $PythonZipName
    if ((Test-Path -LiteralPath $zip) -and ((Get-FileSha256 -Path $zip) -ne $PythonZipSha256)) {
        Remove-Item -LiteralPath $zip -Force
    }
    if (-not (Test-Path -LiteralPath $zip)) {
        $part = "$zip.part"
        Remove-PathIfExists -Path $part
        Write-Host "Downloading $PythonUrl"
        Invoke-WebRequest -Uri $PythonUrl -OutFile $part -UseBasicParsing
        $actual = Get-FileSha256 -Path $part
        if ($actual -ne $PythonZipSha256) {
            Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue
            throw "SHA-256 mismatch for $PythonZipName`: expected $PythonZipSha256, got $actual"
        }
        Move-Item -LiteralPath $part -Destination $zip
    }
    if ((Get-FileSha256 -Path $zip) -ne $PythonZipSha256) {
        throw "SHA-256 mismatch for $PythonZipName"
    }
    return $zip
}

function Get-PythonWheels {
    New-Item -ItemType Directory -Force -Path $Wheels | Out-Null
    $lock = Join-Path $Root 'build\requirements.lock'
    Invoke-External -What 'pip download' -Arguments @(
        'python', '-m', 'pip', 'download',
        '--only-binary', ':all:',
        '--platform', 'win_amd64',
        '--python-version', '3.13',
        '--no-deps',
        '--require-hashes',
        '--disable-pip-version-check',
        '-r', $lock,
        '-d', $Wheels
    )
}

function Build-Telegram {
    $target = Join-Path $Payload 'telegram'
    if ((Test-Path -LiteralPath $target) -and -not $Force) {
        Write-Host "payload/telegram exists, skipping (use -Force to rebuild)"
        return
    }
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    $zip = Get-PythonEmbedZip
    $clone = Ensure-RepositoryClone -Name 'tg-ws-proxy' -Url $TelegramUrl -Branch $TelegramTag -ExpectedCommit $TelegramCommit -Refresh:$Force
    Get-PythonWheels

    $staging = New-StagingDir -Target $target -Suffix 'new'
    Expand-Archive -LiteralPath $zip -DestinationPath $staging -Force

    $exe = Join-Path $staging 'python.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'python.exe is missing from the embeddable archive' }
    $signature = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or
        $signature.SignerCertificate.Subject -notmatch 'CN=Python Software Foundation') {
        throw "python.exe Authenticode signature is not valid or not from Python Software Foundation (status: $($signature.Status))"
    }

    $app = Join-Path $staging 'app'
    New-Item -ItemType Directory -Force -Path $app | Out-Null
    Copy-Tree -Source (Join-Path $clone 'proxy') -Destination (Join-Path $app 'proxy')
    Copy-Tree -Source (Join-Path $clone 'utils') -Destination (Join-Path $app 'utils')
    Copy-Item -LiteralPath (Join-Path $clone 'LICENSE') -Destination (Join-Path $app 'LICENSE') -Force

    $lib = Join-Path $staging 'lib'
    New-Item -ItemType Directory -Force -Path $lib | Out-Null
    $lock = Join-Path $Root 'build\requirements.lock'
    Invoke-External -What 'pip install' -Arguments @(
        'python', '-m', 'pip', 'install',
        '--target', $lib,
        '--require-hashes',
        '--only-binary', ':all:',
        '--platform', 'win_amd64',
        '--python-version', '3.13',
        '--no-deps',
        '--no-index',
        '--find-links', $Wheels,
        '--disable-pip-version-check',
        '-r', $lock
    )

    Get-ChildItem -LiteralPath $staging -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
        if ($_.Name -eq '__pycache__') {
            Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    Get-ChildItem -LiteralPath $staging -Recurse -File -Force -Filter 'RECORD' | Where-Object {
        $_.Directory.Name -like '*.dist-info'
    } | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force
    }

    $pth = @('python313.zip', '.', 'app', 'lib')
    $pthPath = Join-Path $staging 'python313._pth'
    [System.IO.File]::WriteAllLines($pthPath, [string[]]$pth, (New-Object System.Text.UTF8Encoding($false)))

    Swap-Directory -Staging $staging -Target $target
    Write-Host "payload/telegram built from tag $TelegramTag ($TelegramCommit)"
}

function Test-TelegramSmoke {
    $telegram = Join-Path $Payload 'telegram'
    $exe = Join-Path $telegram 'python.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'payload/telegram/python.exe not found' }

    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()

    $bytes = New-Object byte[] 16
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $secret = ([System.BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()

    $logDir = Join-Path $Artifacts 'smoke'
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    $stdout = Join-Path $logDir 'telegram-smoke.out.log'
    $stderr = Join-Path $logDir 'telegram-smoke.err.log'
    Remove-PathIfExists -Path $stdout
    Remove-PathIfExists -Path $stderr

    $oldNoBytecode = $env:PYTHONDONTWRITEBYTECODE
    $oldUtf8 = $env:PYTHONUTF8
    $env:PYTHONDONTWRITEBYTECODE = '1'
    $env:PYTHONUTF8 = '1'
    $process = $null
    $ok = $false
    try {
        $arguments = "-m proxy.tg_ws_proxy --host 127.0.0.1 --port $port --secret $secret"
        $process = Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $telegram -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Date) -lt $deadline) {
            if ($process.HasExited) {
                throw "Telegram proxy exited early with code $($process.ExitCode)"
            }
            $client = New-Object System.Net.Sockets.TcpClient
            try {
                $iar = $client.BeginConnect('127.0.0.1', $port, $null, $null)
                if ($iar.AsyncWaitHandle.WaitOne(300) -and $client.Connected) {
                    $client.EndConnect($iar)
                    $ok = $true
                    break
                }
            } catch {
            } finally {
                $client.Close()
            }
            Start-Sleep -Milliseconds 200
        }
        if (-not $ok) {
            throw "Telegram proxy did not start listening on 127.0.0.1:$port within 15 seconds"
        }
    } catch {
        $details = ''
        if ((Test-Path -LiteralPath $stderr)) { $details = (Get-Content -LiteralPath $stderr -Raw -ErrorAction SilentlyContinue) }
        throw "$($_.Exception.Message)`n$details"
    } finally {
        if ($null -ne $process -and -not $process.HasExited) {
            try { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue } catch { }
            try { $process.WaitForExit(5000) | Out-Null } catch { }
        }
        $env:PYTHONDONTWRITEBYTECODE = $oldNoBytecode
        $env:PYTHONUTF8 = $oldUtf8
    }
    Write-Host "Telegram proxy smoke test passed on port $port"
}

function Write-Versions {
    New-Item -ItemType Directory -Force -Path $Payload | Out-Null
    $json = "{`"zapret`":`"$ZapretVersion`",`"telegram`":`"$TelegramVersion`"}"
    $path = Join-Path $Payload 'versions.json'
    [System.IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

New-Item -ItemType Directory -Force -Path $Payload | Out-Null
Build-Zapret
Build-Telegram
Write-Versions
Test-TelegramSmoke
Write-Host 'Payload is ready.'
