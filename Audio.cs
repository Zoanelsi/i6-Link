// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Audio input through WASAPI (shared mode, low latency): lists recording inputs and captures one of them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// ======================= audio: WASAPI (low latency) =======================
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    int RegisterEndpointNotificationCallback(IntPtr client);
    int UnregisterEndpointNotificationCallback(IntPtr client);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    int GetCount(out int count);
    int Item(int index, out IMMDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    int OpenPropertyStore(int access, out IPropertyStore store);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetState(out int state);
}
[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    int GetCount(out int count);
    int GetAt(int prop, out PROPERTYKEY key);
    int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
    int Commit();
}
[StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
[StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }

// IAudioClient3 declares the whole vtable (IAudioClient + IAudioClient2 + IAudioClient3).
[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient3
{
    int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    int GetBufferSize(out int frames);
    int GetStreamLatency(out long latency);
    int GetCurrentPadding(out int frames);
    int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    int GetMixFormat(out IntPtr format);
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    int Start();
    int Stop();
    int Reset();
    int SetEventHandle(IntPtr handle);
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    int IsOffloadCapable(int category, out int capable);
    int SetClientProperties(IntPtr props);
    int GetBufferSizeLimits(IntPtr format, int eventDriven, out long min, out long max);
    int GetSharedModeEnginePeriod(IntPtr format, out int defaultPeriod, out int fundamentalPeriod, out int minPeriod, out int maxPeriod);
    int GetCurrentSharedModeEnginePeriod(out IntPtr format, out int period);
    int InitializeSharedAudioStream(int streamFlags, int periodInFrames, IntPtr format, IntPtr sessionGuid);
}
[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    int GetBufferSize(out int frames);
    int GetStreamLatency(out long latency);
    int GetCurrentPadding(out int frames);
    int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    int GetMixFormat(out IntPtr format);
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    int Start();
    int Stop();
    int Reset();
    int SetEventHandle(IntPtr handle);
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}
[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    int GetBuffer(out IntPtr data, out int frames, out int flags, out long devicePosition, out long qpcPosition);
    int ReleaseBuffer(int frames);
    int GetNextPacketSize(out int frames);
}
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    int RegisterControlChangeNotify(IntPtr notify);
    int UnregisterControlChangeNotify(IntPtr notify);
    int GetChannelCount(out int count);
    int SetMasterVolumeLevel(float db, ref Guid ctx);
    int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
    int GetMasterVolumeLevel(out float db);
    int GetMasterVolumeLevelScalar(out float level);
    int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
    int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
    int GetChannelVolumeLevel(int ch, out float db);
    int GetChannelVolumeLevelScalar(int ch, out float level);
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

class WasapiCapture
{
    public int Rate, Channels, Bits, BlockAlign;
    public bool IsFloat;
    public string DeviceName, DeviceId, Mode;
    public double EnginePeriodMs;
    IAudioClient3 client3; IAudioClient client; IAudioCaptureClient cap;
    public AutoResetEvent Event = new AutoResetEvent(false);
    short[] conv = new short[0];

    static readonly PROPERTYKEY PKEY_FriendlyName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

    public class Dev { public string Id, Name; public override string ToString() { return Name; } }

    // all active recording inputs (microphones, line-ins) with their stable Windows ids
    public static List<Dev> ListDevices()
    {
        var res = new List<Dev>();
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDeviceCollection col; en.EnumAudioEndpoints(1 /*capture*/, 1 /*active*/, out col);
            int n; col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d; col.Item(i, out d);
                string id; d.GetId(out id);
                res.Add(new Dev { Id = id, Name = Name(d) });
            }
        }
        catch { }
        return res;
    }

    // Windows volume of a recording input (the slider in Sound settings): 0..100, or -1 if unknown; muted counts as 0
    public static int GetVolume(string id)
    {
        try
        {
            var v = EndpointVolume(id); if (v == null) return -1;
            bool mute; float lv;
            if (v.GetMute(out mute) != 0 || v.GetMasterVolumeLevelScalar(out lv) != 0) return -1;
            return mute ? 0 : (int)Math.Round(lv * 100);
        }
        catch { return -1; }
    }
    public static bool SetVolume(string id, int percent)
    {
        try
        {
            var v = EndpointVolume(id); if (v == null) return false;
            var ctx = Guid.Empty;
            v.SetMute(false, ref ctx);
            return v.SetMasterVolumeLevelScalar(percent / 100f, ref ctx) == 0;
        }
        catch { return false; }
    }
    static IAudioEndpointVolume EndpointVolume(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice dev; if (en.GetDevice(id, out dev) != 0 || dev == null) return null;
        var iid = typeof(IAudioEndpointVolume).GUID; object o;
        if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return null;
        return (IAudioEndpointVolume)o;
    }

    static string Name(IMMDevice d)
    {
        IPropertyStore ps; d.OpenPropertyStore(0, out ps);
        var key = PKEY_FriendlyName; PROPVARIANT v; ps.GetValue(ref key, out v);
        return v.vt == 31 ? Marshal.PtrToStringUni(v.p) : "";
    }

    // opens a recording input by its Windows id, in shared mode:
    // the Windows default device is not changed and other apps can keep using the microphone
    public bool Open(string deviceId)
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice dev;
        if (en.GetDevice(deviceId, out dev) != 0 || dev == null) return false;
        int state; dev.GetState(out state);
        if (state != 1) return false;
        DeviceName = Name(dev); DeviceId = deviceId;

        object o;
        var iid3 = typeof(IAudioClient3).GUID;
        if (dev.Activate(ref iid3, 23, IntPtr.Zero, out o) == 0) client3 = (IAudioClient3)o;
        else { var iid = typeof(IAudioClient).GUID; Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 23, IntPtr.Zero, out o)); client = (IAudioClient)o; }

        IntPtr fmt;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.GetMixFormat(out fmt) : client.GetMixFormat(out fmt));
        short tag = Marshal.ReadInt16(fmt, 0);
        Channels = Marshal.ReadInt16(fmt, 2);
        Rate = Marshal.ReadInt32(fmt, 4);
        BlockAlign = Marshal.ReadInt16(fmt, 12);
        Bits = Marshal.ReadInt16(fmt, 14);
        IsFloat = tag == 3;
        if (tag == unchecked((short)0xFFFE))
        {
            var sub = new byte[16]; Marshal.Copy(fmt + 24, sub, 0, 16);
            IsFloat = new Guid(sub) == new Guid("00000003-0000-0010-8000-00aa00389b71");
        }

        const int EVENTCALLBACK = 0x00040000;
        int hr = -1;
        if (client3 != null)
        {
            int def, fund, min, max;
            if (client3.GetSharedModeEnginePeriod(fmt, out def, out fund, out min, out max) == 0)
            {
                hr = client3.InitializeSharedAudioStream(EVENTCALLBACK, min, fmt, IntPtr.Zero);
                if (hr == 0) { EnginePeriodMs = min * 1000.0 / Rate; Mode = L.T("WASAPI низкая задержка", "WASAPI low latency"); }
            }
            if (hr != 0) { hr = client3.Initialize(0, EVENTCALLBACK, 0, 0, fmt, IntPtr.Zero); Mode = "WASAPI"; }
        }
        else { hr = client.Initialize(0, EVENTCALLBACK, 0, 0, fmt, IntPtr.Zero); Mode = "WASAPI"; }
        Marshal.ThrowExceptionForHR(hr);
        if (EnginePeriodMs == 0)
        {
            long dp, mp; if (client3 != null) client3.GetDevicePeriod(out dp, out mp); else client.GetDevicePeriod(out dp, out mp);
            EnginePeriodMs = dp / 10000.0;
        }

        Marshal.ThrowExceptionForHR(client3 != null ? client3.SetEventHandle(Event.SafeWaitHandle.DangerousGetHandle()) : client.SetEventHandle(Event.SafeWaitHandle.DangerousGetHandle()));
        var ciid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.GetService(ref ciid, out o) : client.GetService(ref ciid, out o));
        cap = (IAudioCaptureClient)o;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.Start() : client.Start());
        return true;
    }

    // calls onData(samples, count, qpcSecondsOfFirstSample) for every captured packet (first channel only)
    public void Drain(Action<short[], int, double> onData)
    {
        while (true)
        {
            int next; if (cap.GetNextPacketSize(out next) != 0 || next == 0) return;
            IntPtr data; int frames, flags; long devPos, qpc;
            if (cap.GetBuffer(out data, out frames, out flags, out devPos, out qpc) != 0) return;
            if (conv.Length < frames) conv = new short[frames * 2];
            if ((flags & 2) != 0) Array.Clear(conv, 0, frames); // silent
            else if (IsFloat && Bits == 32)
                for (int i = 0; i < frames; i++) { float f = ReadFloat(data, i * BlockAlign); int v = (int)(f * 32767); conv[i] = (short)(v > 32767 ? 32767 : v < -32768 ? -32768 : v); }
            else if (Bits == 16)
                for (int i = 0; i < frames; i++) conv[i] = ReadShort(data, i * BlockAlign);
            else if (Bits == 24 || Bits == 32)
                for (int i = 0; i < frames; i++) conv[i] = ReadShort(data, i * BlockAlign + Bits / 8 - 2);
            cap.ReleaseBuffer(frames);
            onData(conv, frames, qpc / 1e7); // qpc is in 100 ns units
        }
    }
    static unsafe float ReadFloat(IntPtr p, int off) { return *(float*)((byte*)p + off); }
    static unsafe short ReadShort(IntPtr p, int off) { return *(short*)((byte*)p + off); }

    public void Stop() { try { if (client3 != null) client3.Stop(); else client.Stop(); } catch { } }
}

// ======================= audio: MME (fallback) =======================
