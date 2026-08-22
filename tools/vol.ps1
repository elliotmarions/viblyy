# Reads and writes per-process volume through the same COM interface the app uses
# (ISimpleAudioVolume). Exists to imitate the hand in the Windows mixer: the rebase
# tests require someone to move the slider mid-turn, and a hand cannot be scheduled.
# Without this, the measurements under "Measured in the app" in architecture.md cannot
# be repeated.
#
#   .\vol.ps1 -ProcessId 1234             reads
#   .\vol.ps1 -ProcessId 1234 -Set 0.10   skriver
#
# The parameter is called `ProcessId` and not `Pid` because `$PID` is PowerShell's own
# automatic variable for the running process.
#
# Writes with a zeroed event context, exactly like a user dragging the mixer: the app
# should see a volume it did not set itself.
#
# The default device only (eRender/eConsole). If AirPods drop out mid-measurement,
# Windows swaps the output device under the player's feet, and then no session is found
# at all — that happened 2026-08-15 and at first looked like ducking had stopped working.

param(
  [Parameter(Mandatory = $true)][int]$ProcessId,
  [double]$Set = -1
)

$code = @'
using System;
using System.Runtime.InteropServices;

public static class Vol {
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

  [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceEnumerator {
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
  }

  [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDevice {
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                 [MarshalAs(UnmanagedType.IUnknown)] out object iface);
  }

  [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionManager2 {
    int NotUsed1(); int NotUsed2();
    int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
  }

  [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionEnumerator {
    int GetCount(out int count);
    int GetSession(int index, out IAudioSessionControl session);
  }

  [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionControl { }

  [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  // IAudioSessionControl har nio metoder — GetState, Get/SetDisplayName,
  // Get/SetIconPath, Get/SetGroupingParam, Register/UnregisterNotification — and
  // IAudioSessionControl2 inherits them. Ten placeholders here shifted the whole vtable
  // by one step and GetProcessId read the wrong slot.
  interface IAudioSessionControl2 {
    int NotUsed1(); int NotUsed2(); int NotUsed3(); int NotUsed4(); int NotUsed5();
    int NotUsed6(); int NotUsed7(); int NotUsed8(); int NotUsed9();
    int GetSessionIdentifier(out IntPtr id);
    int GetSessionInstanceIdentifier(out IntPtr id);
    int GetProcessId(out uint pid);
  }

  [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ISimpleAudioVolume {
    int SetMasterVolume(float level, ref Guid eventContext);
    int GetMasterVolume(out float level);
  }

  public static float Run(int wantPid, double set) {
    var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
    IMMDevice device;
    // 0 = eRender, 0 = eConsole. The default device only: the tests run against the
    // device the audio actually leaves through, and sweeping all would have made the
    // outcome ambiguous.
    Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 0, out device));

    var iid = typeof(IAudioSessionManager2).GUID;
    object raw;
    Marshal.ThrowExceptionForHR(device.Activate(ref iid, 1, IntPtr.Zero, out raw));
    var manager = (IAudioSessionManager2)raw;

    IAudioSessionEnumerator sessions;
    Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out sessions));
    int count;
    Marshal.ThrowExceptionForHR(sessions.GetCount(out count));

    for (int i = 0; i < count; i++) {
      IAudioSessionControl control;
      if (sessions.GetSession(i, out control) != 0) continue;

      var ctl2 = control as IAudioSessionControl2;
      if (ctl2 == null) continue;
      uint pid;
      if (ctl2.GetProcessId(out pid) != 0 || pid != wantPid) continue;

      var volume = control as ISimpleAudioVolume;
      if (volume == null) continue;

      if (set >= 0) {
        var empty = Guid.Empty;
        Marshal.ThrowExceptionForHR(volume.SetMasterVolume((float)set, ref empty));
      }
      float level;
      Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out level));
      return level;
    }
    return -1;
  }
}
'@

Add-Type -TypeDefinition $code -Language CSharp

$level = [Vol]::Run($ProcessId, $Set)
if ($level -lt 0) {
  Write-Error "No audio session for pid $ProcessId on the default device."
  exit 1
}
"{0:P1}" -f $level
