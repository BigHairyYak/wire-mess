# Builds dist\Wire Mess.exe: one self-contained file (no .NET install, no browser needed).
#   .\build.ps1                        Windows x64, dev build (version 0.0.0, always treats itself as behind)
#   .\build.ps1 -Version v0.1.0        stamp this build with a release tag version (see docs/updates.md)
#   .\build.ps1 -Run       build, then start it
param([string]$Version, [switch]$Run)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$stamp = @()
if ($Version) { $stamp = @('-p:InformationalVersion=' + $Version.TrimStart('v')) }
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
