# Watches this PC's USB tree, monitors, Bluetooth and network links.
# Prints one JSON line with the whole state at start and after every change
# (device plugged or unplugged), plus a check every 15 s. Read-only.
#   -Once   print the state once and exit
param([switch]$Once)
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$src = @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public class UsbPort { public string hub; public int port; public string vid; public string pid; public int speed; public bool ss; public bool ssp; public bool isHub; public int mA; public bool self; public string drv; }
public static class UsbWatch {
  [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
  [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref DID did);
  [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref DID did, IntPtr b, int n, out int r, ref DEV dev);
  [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInstanceId(IntPtr s, ref DEV dev, StringBuilder sb, int n, out int r);
  [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll")] static extern bool DeviceIoControl(SafeFileHandle h, uint c, byte[] i, int ni, byte[] o, int no, out int r, IntPtr ov);
  [StructLayout(LayoutKind.Sequential)] struct DID { public int cb; public Guid g; public int f; public IntPtr r; }
  [StructLayout(LayoutKind.Sequential)] struct DEV { public int cb; public Guid g; public int inst; public IntPtr r; }
  static byte[] Io(SafeFileHandle h, uint code, byte[] inb, int n) {
    byte[] o = new byte[n]; int r; if (inb != null) Array.Copy(inb, o, Math.Min(inb.Length, n));
    return DeviceIoControl(h, code, o, n, o, n, out r, IntPtr.Zero) ? o : null;
  }
  public static UsbPort[] Run() {
    var list = new List<UsbPort>();
    Guid g = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    for (int i = 0; ; i++) {
      DID did = new DID(); did.cb = Marshal.SizeOf(did);
      if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) break;
      DEV dev = new DEV(); dev.cb = Marshal.SizeOf(dev); int req;
      SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, ref dev);
      IntPtr b = Marshal.AllocHGlobal(req); Marshal.WriteInt32(b, IntPtr.Size == 8 ? 8 : 6);
      SetupDiGetDeviceInterfaceDetail(set, ref did, b, req, out req, ref dev);
      string path = Marshal.PtrToStringUni(b + 4); Marshal.FreeHGlobal(b);
      var id = new StringBuilder(512); SetupDiGetDeviceInstanceId(set, ref dev, id, 512, out req);
      using (var h = CreateFile(path, 0x40000000, 2, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
        if (h.IsInvalid) continue;
        byte[] ni = Io(h, 0x220408, null, 80);
        int ports = ni != null ? ni[6] : 0;
        for (int p = 1; p <= ports; p++) {
          byte[] pi = BitConverter.GetBytes(p);
          byte[] ci = Io(h, 0x220448, pi, 512);
          if (ci == null || BitConverter.ToInt32(ci, 31) != 1) continue;
          var u = new UsbPort { hub = id.ToString(), port = p,
            vid = BitConverter.ToUInt16(ci, 12).ToString("X4"), pid = BitConverter.ToUInt16(ci, 14).ToString("X4"),
            speed = ci[23], isHub = ci[24] != 0 };
          byte[] v2in = new byte[16]; pi.CopyTo(v2in, 0); BitConverter.GetBytes(16).CopyTo(v2in, 4); BitConverter.GetBytes(7).CopyTo(v2in, 8);
          byte[] v2 = Io(h, 0x22045C, v2in, 16);
          if (v2 != null) { int fl = BitConverter.ToInt32(v2, 12); u.ss = (fl & 1) != 0; u.ssp = (fl & 4) != 0; }
          byte[] dr = new byte[21]; pi.CopyTo(dr, 0); dr[4] = 0x80; dr[5] = 6; dr[7] = 2; dr[10] = 9;
          byte[] d = Io(h, 0x220410, dr, 21);
          if (d != null) { u.mA = u.ss ? d[20] * 8 : d[20] * 2; u.self = (d[19] & 0x40) != 0; }
          byte[] dk = Io(h, 0x220420, pi, 1024);
          if (dk != null) u.drv = Encoding.Unicode.GetString(dk, 8, 1016).Split('\0')[0];
          list.Add(u);
        }
      }
    }
    SetupDiDestroyDeviceInfoList(set);
    return list.ToArray();
  }
}
"@
Add-Type -TypeDefinition $src

$conn = @{ 0='VGA'; 4='DVI'; 5='HDMI'; 10='DisplayPort'; 11='DisplayPort (embedded)'; 15='Miracast'; 16='Indirect wired' }
$script:busCache = @{}
function Text($a) { if ($a) { ([char[]]($a -ne 0)) -join '' } else { '' } }

function Get-State {
  $ports = [UsbWatch]::Run()
  $all = @(Get-PnpDevice -PresentOnly)
  $usbDevs = @($all | Where-Object { $_.InstanceId -like 'USB\*' -and $_.InstanceId -notmatch '&MI_' })
  $ifc = @{}
  foreach ($d in $all) {
    if ($d.InstanceId -match '^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})&MI_' -and $d.Class) {
      $k = "$($Matches[1]):$($Matches[2])"; if (-not $ifc[$k]) { $ifc[$k] = @() }; $ifc[$k] += $d.Class
    }
  }
  $byId = @{}; $byDrv = @{}
  foreach ($d in $usbDevs) {
    $o = @{ id = $d.InstanceId; name = $d.FriendlyName; cls = $d.Class; bus = $null }
    $byId[$d.InstanceId] = $o
    $drv = (Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$($d.InstanceId)" -Name Driver).Driver
    if ($drv) { $byDrv[$drv.ToLower()] = $o }
  }
  $usb = @(foreach ($u in $ports) {
    $o = $null; if ($u.drv) { $o = $byDrv[$u.drv.ToLower()] }
    if ($o -and -not $o.bus -and -not $u.isHub) {
      if (-not $script:busCache.ContainsKey($o.id)) { $script:busCache[$o.id] = (Get-PnpDeviceProperty -InstanceId $o.id -KeyName DEVPKEY_Device_BusReportedDeviceDesc).Data }
      $o.bus = $script:busCache[$o.id]
    }
    $vp = "$($u.vid):$($u.pid)"
    $name = if ($o -and $o.bus) { $o.bus } elseif ($o) { $o.name } else { $null }
    [ordered]@{ hub = $u.hub; port = $u.port; vid = $u.vid; pid = $u.pid; speed = $u.speed; ss = $u.ss; ssp = $u.ssp
      isHub = $u.isHub; mA = $u.mA; self = $u.self; id = $(if ($o) { $o.id } else { $null }); name = $name
      cls = @(@($(if ($o) { $o.cls })) + @($ifc[$vp]) | Where-Object { $_ } | Select-Object -Unique) }
  })
  $cp = @{}; foreach ($c in (Get-CimInstance -Namespace root\wmi WmiMonitorConnectionParams)) { $cp[$c.InstanceName] = $c.VideoOutputTechnology }
  $mon = @(foreach ($m in (Get-CimInstance -Namespace root\wmi WmiMonitorID)) {
    $t = $cp[$m.InstanceName]
    [ordered]@{ name = (Text $m.UserFriendlyName); mfg = (Text $m.ManufacturerName); code = (Text $m.ProductCodeID)
      conn = $(if ($null -ne $t -and $conn.ContainsKey([int]$t)) { $conn[[int]$t] } else { "other" }) }
  })
  $bt = @(foreach ($d in ($all | Where-Object { $_.Class -eq 'Bluetooth' -and $_.InstanceId -match '^(BTHENUM\\DEV_|BTHLE\\DEV_)' })) {
    $c = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName '{83DA6326-97A6-4088-9453-A1923F573B29} 15').Data
    [ordered]@{ name = $d.FriendlyName; connected = $c }
  })
  $net = @(foreach ($n in (Get-NetAdapter -Physical)) { [ordered]@{ name = $n.Name; desc = $n.InterfaceDescription; up = ($n.Status -eq 'Up'); speed = $n.LinkSpeed } })
  $audio = @($all | Where-Object { $_.Class -eq 'AudioEndpoint' -and $_.Status -eq 'OK' } | ForEach-Object { $_.FriendlyName })
  [ordered]@{ usb = $usb; mon = $mon; bt = $bt; net = $net; audio = $audio }
}

if ($Once) { Get-State | ConvertTo-Json -Depth 6 -Compress; exit }

Register-CimIndicationEvent -ClassName Win32_DeviceChangeEvent -SourceIdentifier devchg | Out-Null
$last = ''
while ($true) {
  $j = Get-State | ConvertTo-Json -Depth 6 -Compress
  if ($j -ne $last) { [Console]::Out.WriteLine($j); [Console]::Out.Flush(); $last = $j }
  $e = Wait-Event -SourceIdentifier devchg -Timeout 15
  if ($e) {
    Start-Sleep -Milliseconds 900
    Get-Event -SourceIdentifier devchg | Remove-Event
  }
}
