# Builds the app for one platform (docs/build.md, docs/updates.md):
#   .\build.ps1                        Windows x64 → dist\Wire Mess.exe: one self-contained file (no .NET install, no browser needed)
#   .\build.ps1 -Rid osx-arm64         macOS Apple Silicon → dist\osx-arm64\WireMess-macos-arm64.zip holding "Wire Mess.app"
#   .\build.ps1 -Rid linux-x64         Linux x64 → dist\linux-x64\WireMess-linux-x64.tar.gz holding the single binary
#   (osx-x64 also available.) Cross-compiling works anywhere; macOS bundles are ad-hoc codesigned only when run on macOS.
#   .\build.ps1 -Version v0.1.0        stamp this build with a release tag version (see docs/updates.md)
#   .\build.ps1 -Version v0.2.0 -Prerelease beta.1   stamp a pre-release version (0.2.0-beta.1)
#   .\build.ps1 -Run       build, then start it (Windows only)
param([string]$Version, [string]$Prerelease, [switch]$Run, [ValidateSet('win-x64', 'osx-arm64', 'osx-x64', 'linux-x64')][string]$Rid = 'win-x64')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$stamp = @()
if ($Prerelease -and -not $Version) { throw '-Prerelease needs -Version (e.g. -Version v0.2.0 -Prerelease beta.1)' }
if ($Prerelease -and $Prerelease -notmatch '^[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*$') { throw "-Prerelease '$Prerelease' must be dot-separated alphanumerics (e.g. beta.1, rc.2)" }
$full = $Version
if ($Version -and $Prerelease) { $full = $Version.TrimStart('v') + '-' + $Prerelease }
if ($full) { $stamp = @('-p:InformationalVersion=' + $full.TrimStart('v')) }

if ($Rid -eq 'win-x64')
{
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
    return
}

# ---- the macOS/Linux assets the in-app updater expects (docs/updates.md) ----
$out = Join-Path $dist $Rid
dotnet publish (Join-Path $root 'app\src\WireMess') -c Release -r $Rid --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    @stamp -o $out
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem $out -Filter *.pdb | Remove-Item

if ($Rid -like 'osx-*')
{
    # Assemble "Wire Mess.app": the single-file binary is the bundle's executable, so the zip stays tiny.
    $app = Join-Path $out 'Wire Mess.app'
    $icon = Join-Path $root 'assets\icon.icns'
    if (-not (Test-Path $icon)) { Write-Warning 'assets\icon.icns missing — building the bundle without an icon (see tools/make-icns.ps1)' }
    Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path (Join-Path $app 'Contents\MacOS'), (Join-Path $app 'Contents\Resources') | Out-Null
    Move-Item (Join-Path $out 'Wire Mess') (Join-Path $app 'Contents\MacOS\Wire Mess')
    if (Test-Path $icon) { Copy-Item $icon (Join-Path $app 'Contents\Resources\icon.icns') }
    $short = if ($full) { $full.TrimStart('v') } else { '0.0.0' }
    @'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
	<key>CFBundleName</key><string>Wire Mess</string>
	<key>CFBundleDisplayName</key><string>Wire Mess</string>
	<key>CFBundleExecutable</key><string>Wire Mess</string>
	<key>CFBundleIdentifier</key><string>com.bighairyyak.wire-mess</string>
	<key>CFBundleIconFile</key><string>icon.icns</string>
	<key>CFBundlePackageType</key><string>APPL</string>
	<key>CFBundleShortVersionString</key><string>{0}</string>
	<key>CFBundleVersion</key><string>{0}</string>
	<key>LSMinimumSystemVersion</key><string>12.0</string>
	<key>NSHighResolutionCapable</key><true/>
	<key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
	<key>NSHumanReadableCopyright</key><string>MIT</string>
</dict></plist>
'@ -f $short | Set-Content -Encoding utf8 (Join-Path $app 'Contents\Info.plist')
    if ($IsMacOS)
    {
        # Ad-hoc sign so the app launches locally; the release workflow re-signs with a Developer ID when the certs exist.
        codesign --force --deep --sign - --options runtime --entitlements (Join-Path $root 'assets\mac-entitlements.plist') $app
        if ($LASTEXITCODE) { throw "codesign failed ($LASTEXITCODE)" }
        $zip = Join-Path $out ("WireMess-macos-{0}.zip" -f $Rid.Split('-')[1])
        Remove-Item $zip -ErrorAction SilentlyContinue
        # bsdtar's zip format keeps the executable's permission bits
        tar -a -c -f $zip -C $out 'Wire Mess.app'
        if ($LASTEXITCODE) { throw "tar failed ($LASTEXITCODE)" }
    }
    else
    {
        Write-Warning 'macOS bundles are only codesigned/zipped on macOS; run this there for a shippable asset.'
    }
    Get-Item (Join-Path $out '*.zip'), $app -ErrorAction SilentlyContinue | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }, LastWriteTime
}
else
{
    $tar = Join-Path $out 'WireMess-linux-x64.tar.gz'
    Remove-Item $tar -ErrorAction SilentlyContinue
    tar -czf $tar -C $out 'Wire Mess'
    if ($LASTEXITCODE) { throw "tar failed ($LASTEXITCODE)" }
    Get-Item $tar | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }, LastWriteTime
}
