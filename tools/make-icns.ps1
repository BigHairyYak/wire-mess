# Regenerates assets/icon.icns, the macOS bundle icon, from the PNG entries inside assets/wire-mess.ico (docs/build.md).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ico = [IO.File]::ReadAllBytes((Join-Path $root 'assets\wire-mess.ico'))
if ([BitConverter]::ToUInt16($ico, 2) -ne 1) { throw 'assets/wire-mess.ico is not an ICO' }
$n = [BitConverter]::ToUInt16($ico, 4)
# PNG-capable ICNS type codes by pixel size (the @2x codes are Retina slots that take the same PNG)
$types = @{ 16 = 'icp4'; 32 = 'ic11'; 48 = 'icp6'; 64 = 'ic12'; 128 = 'ic07'; 256 = 'ic08' }
$images = @()
for ($i = 0; $i -lt $n; $i++)
{
    $o = 6 + 16 * $i
    $w = [int]$(if ($ico[$o]) { $ico[$o] } else { 256 }) # a zero width means 256; cast, or the byte wouldn't find the int keys
    $size = [BitConverter]::ToUInt32($ico, $o + 8)
    $off = [BitConverter]::ToUInt32($ico, $o + 12)
    if ($ico[$off] -ne 0x89) { continue } # only PNG entries fit the PNG type codes
    if (-not $types.ContainsKey($w)) { continue }
    $images += , @{ t = $types[$w]; d = $ico[$off..($off + $size - 1)] }
}
if (-not $images) { throw 'no usable PNG entries in assets/wire-mess.ico' }
function BE([int]$v) { , [byte[]]@([int](($v -shr 24) -band 0xFF), [int](($v -shr 16) -band 0xFF), [int](($v -shr 8) -band 0xFF), [int]($v -band 0xFF)) } # ICNS lengths are big-endian
$total = 8 + ($images | ForEach-Object { 8 + $_.d.Length } | Measure-Object -Sum).Sum
$out = [byte[]]::new($total)
[Text.Encoding]::ASCII.GetBytes('icns').CopyTo($out, 0)
(BE $total).CopyTo($out, 4)
$p = 8
foreach ($im in $images)
{
    [Text.Encoding]::ASCII.GetBytes($im.t).CopyTo($out, $p)
    (BE (8 + $im.d.Length)).CopyTo($out, $p + 4)
    $im.d.CopyTo($out, $p + 8)
    $p += 8 + $im.d.Length
}
$dst = Join-Path $root 'assets\icon.icns'
[IO.File]::WriteAllBytes($dst, $out)
"$dst written ($total bytes): " + (($images | ForEach-Object { $_.t }) -join ', ')
