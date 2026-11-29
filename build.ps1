# Builds dist\Wire Mess.exe: one self-contained file (no .NET install, no browser needed).
#   .\build.ps1                        Windows x64, dev build (version 0.0.0, always treats itself as behind)
#   .\build.ps1 -Version v0.1.0        stamp this build with a release tag version (see docs/updates.md)
#   .\build.ps1 -Version v0.2.0 -Prerelease beta.1   stamp a pre-release version (0.2.0-beta.1)
#   .\build.ps1 -Run       build, then start it
param([string]$Version, [string]$Prerelease, [switch]$Run)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$stamp = @()
if ($Prerelease -and -not $Version) { throw '-Prerelease needs -Version (e.g. -Version v0.2.0 -Prerelease beta.1)' }
if ($Prerelease -and $Prerelease -notmatch '^[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*$') { throw "-Prerelease '$Prerelease' must be dot-separated alphanumerics (e.g. beta.1, rc.2)" }
$full = $Version
if ($Version -and $Prerelease) { $full = $Version.TrimStart('v') + '-' + $Prerelease }
if ($full) { $stamp = @('-p:InformationalVersion=' + $full.TrimStart('v')) }
# A running exe can't be overwritten but can be renamed: move it aside so publish can write the new one.
$exe = Join-Path $dist 'Wire Mess.exe'
Get-ChildItem $dist -Filter 'Wire Mess.old*.exe' -ErrorAction SilentlyContinue | ForEach-Object { try { Remove-Item $_.FullName -ErrorAction Stop } catch { } }
if (Test-Path $exe) { try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() } catch { Rename-Item $exe ("Wire Mess.old-{0:yyyyMMddHHmmss}.exe" -f (Get-Date)) } }
dotnet publish (Join-Path $root 'app\src\WireMess') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    @stamp -o $dist
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem $dist -Filter *.pdb | Remove-Item
Get-Item (Join-Path $dist 'Wire Mess.exe') | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }, LastWriteTime
if ($Run) { Start-Process (Join-Path $dist 'Wire Mess.exe') }
