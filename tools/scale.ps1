# Makes the screen of a GitHub test machine bigger and sets its scaling to 150%, to see the windows the way they look on a laptop.
# Programs started afterwards use the new scaling. Refuses to run anywhere else, because it changes the screen of whoever runs it.
param([int]$Scale = 150)
if ($env:GITHUB_ACTIONS -ne 'true') { Write-Output 'Only for the test machines of GitHub.'; exit 1 }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Display
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Orientation, Fixed; public short Color, Duplex, YRes, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short LogPixels; public int Bits, Width, Height, Flags, Frequency, IcmMethod, IcmIntent, Media, Dither, R1, R2, PanW, PanH;
    }
    [StructLayout(LayoutKind.Sequential)] public struct Get { public int Type; public uint Size, Low; public int High; public uint Id; public int Min, Now, Max; }
    [StructLayout(LayoutKind.Sequential)] public struct Set { public int Type; public uint Size, Low; public int High; public uint Id; public int Value; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref Mode m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref Mode m, uint flags);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Get g);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Set s);

    public static string Resize(int w, int h)
    {
        Mode m = new Mode(); m.Size = (short)Marshal.SizeOf(typeof(Mode)); EnumDisplaySettingsW(null, -1, ref m); string was = m.Width + "x" + m.Height;
        m.Width = w; m.Height = h; m.Fields = 0x180000; return was + " -> " + w + "x" + h + ", answer " + ChangeDisplaySettingsW(ref m, 0);
    }

    // The scaling is counted in steps from the one Windows recommends: 100, 125, 150, 175, 200...
    public static string Scale(int percent)
    {
        uint p, m; int rc = GetDisplayConfigBufferSizes(2, out p, out m); if (rc != 0) return "no display, answer " + rc;
        byte[] path = new byte[72 * p], mode = new byte[64 * m]; rc = QueryDisplayConfig(2, ref p, path, ref m, mode, IntPtr.Zero); if (rc != 0) return "no path, answer " + rc;
        Get g = new Get(); g.Type = -3; g.Size = 32; g.Low = BitConverter.ToUInt32(path, 0); g.High = BitConverter.ToInt32(path, 4); g.Id = BitConverter.ToUInt32(path, 8); rc = DisplayConfigGetDeviceInfo(ref g); if (rc != 0) return "scaling unknown, answer " + rc;
        Set s = new Set(); s.Type = -4; s.Size = 24; s.Low = g.Low; s.High = g.High; s.Id = g.Id; s.Value = (percent - 100) / 25 + g.Min; if (s.Value > g.Max) return "the screen allows at most " + (100 + (g.Max - g.Min) * 25) + "%";
        return "steps " + g.Min + ".." + g.Max + ", was " + g.Now + ", now " + s.Value + ", answer " + DisplayConfigSetDeviceInfo(ref s);
    }
}
'@
'Screen: ' + [Display]::Resize(1920, 1080)
Start-Sleep 2
'Scaling: ' + [Display]::Scale($Scale)
Start-Sleep 2
