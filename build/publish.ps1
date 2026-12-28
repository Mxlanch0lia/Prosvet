<#
  Builds the folder and zip that users get: artifacts\Prosvet-<version>\ and artifacts\Prosvet-<version>.zip
  The .NET runtime is included. Native libraries stay next to the exe on purpose: letting the
  elevated program unpack them into the user's Temp folder would let any program replace them.
#>
param([string]$RestoreSource)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$payload = Join-Path $root 'payload'
if (-not (Test-Path (Join-Path $payload 'versions.json'))) { throw 'No payload folder. Run build\get-payload.ps1 first.' }

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$out = Join-Path $root "artifacts\Prosvet-$version"
$exe = Join-Path $out 'Prosvet.exe'
if (Test-Path $exe) {
    # A running copy would be left half deleted.
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Dispose() }
    catch { throw "Prosvet is running from $out. Exit it first (tray icon) or raise the version." }
}
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$arguments = @('publish', (Join-Path $root 'src\Prosvet'), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:DebugType=none', '-o', $out, '--nologo', '-v', 'q')
if ($RestoreSource) { $arguments += "-p:RestoreSources=$RestoreSource" }
& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Copy-Item $payload $out -Recurse
Copy-Item (Join-Path $root 'THIRD-PARTY.md'), (Join-Path $root 'LICENSE'), (Join-Path $root 'README.md') $out
Copy-Item (Join-Path $root 'licenses') $out -Recurse
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$runtime = Get-ChildItem (Join-Path $packages 'microsoft.netcore.app.runtime.win-x64') -Directory |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
$dotnet = New-Item -ItemType Directory (Join-Path $out 'licenses\dotnet')
Copy-Item (Join-Path $runtime.FullName 'LICENSE.TXT'), (Join-Path $runtime.FullName 'THIRD-PARTY-NOTICES.TXT') $dotnet

$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($out, $zip, 'Optimal', $true)
Get-Item $zip | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
