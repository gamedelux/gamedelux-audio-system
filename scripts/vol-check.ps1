# Lautstaerke-Diagnose: Endpunkt-Lautstaerke aller aktiven Wiedergabegeraete und Programm-Lautstaerken.
$log = Join-Path $PSScriptRoot '..\logs\vol-check.log'
Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices;
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator {}
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator { int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c); }
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection { int GetCount(out int n); int Item(int i, out IMMDevice d); }
[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice { int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
  int OpenPropertyStore(int a, out IPropertyStore s); int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore { int GetCount(out int c); int GetAt(int i, out PK k); int GetValue(ref PK k, out PV v); }
[StructLayout(LayoutKind.Sequential)] struct PK { public Guid f; public int p; }
[StructLayout(LayoutKind.Explicit)] struct PV { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume { int a(); int b(); int GetChannelCount(out int c); int SetMasterVolumeLevel(float f, ref Guid g);
  int SetMasterVolumeLevelScalar(float f, ref Guid g); int GetMasterVolumeLevel(out float db); int GetMasterVolumeLevelScalar(out float s);
  int c1(); int c2(); int c3(); int c4(); int SetMute(bool m, ref Guid g); int GetMute(out bool m); }
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2 { int a(); int b(); int GetSessionEnumerator(out IAudioSessionEnumerator e); }
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator { int GetCount(out int n); int GetSession(int i, out IAudioSessionControl2 s); }
[Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2 { int GetState(out int s); int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h();
  int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s); int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s); int GetProcessId(out int pid); }
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISimpleAudioVolume { int SetMasterVolume(float f, ref Guid g); int GetMasterVolume(out float f); int SetMute(bool m, ref Guid g); int GetMute(out bool m); }
public static class VolCheck {
  static string Name(IMMDevice d) { IPropertyStore s; d.OpenPropertyStore(0, out s);
    var k = new PK { f = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), p = 14 }; PV v; s.GetValue(ref k, out v);
    return v.p == IntPtr.Zero ? "?" : Marshal.PtrToStringUni(v.p); }
  public static string Run() {
    var sb = new StringBuilder();
    var en = (IMMDeviceEnumerator)new MMDeviceEnumerator(); IMMDeviceCollection col; en.EnumAudioEndpoints(0, 1, out col);
    int n; col.GetCount(out n);
    for (int i = 0; i < n; i++) {
      IMMDevice d; col.Item(i, out d); string nm = Name(d); object o;
      var iid = typeof(IAudioEndpointVolume).GUID; d.Activate(ref iid, 1, IntPtr.Zero, out o);
      var ev = (IAudioEndpointVolume)o; float sc, db; bool mu; ev.GetMasterVolumeLevelScalar(out sc); ev.GetMasterVolumeLevel(out db); ev.GetMute(out mu);
      sb.AppendFormat("GERAET {0}: {1:0}% ({2:0.0} dB){3}\r\n", nm, sc * 100, db, mu ? " STUMM" : "");
      var iid2 = typeof(IAudioSessionManager2).GUID; d.Activate(ref iid2, 1, IntPtr.Zero, out o);
      IAudioSessionEnumerator se; ((IAudioSessionManager2)o).GetSessionEnumerator(out se); int c; se.GetCount(out c);
      for (int j = 0; j < c; j++) {
        IAudioSessionControl2 ctl; se.GetSession(j, out ctl); int pid; ctl.GetProcessId(out pid); int st; ctl.GetState(out st);
        var sv = (ISimpleAudioVolume)ctl; float f; bool m; sv.GetMasterVolume(out f); sv.GetMute(out m);
        string pn = "?"; try { pn = System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch {}
        if (pid == 0) pn = "Systemsounds";
        sb.AppendFormat("   {0} ({1}): {2:0}%{3}{4}\r\n", pn, pid, f * 100, m ? " STUMM" : "", st == 1 ? " [aktiv]" : "");
      }
    }
    return sb.ToString();
  }
}
'@
"=== Lautstaerke $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" | Set-Content $log -Encoding UTF8
try { [VolCheck]::Run() | Add-Content $log -Encoding UTF8 } catch { "FEHLER: $_" | Add-Content $log -Encoding UTF8 }
'DONE' | Add-Content $log -Encoding UTF8
