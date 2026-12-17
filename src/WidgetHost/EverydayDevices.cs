using System.Drawing;
using System.Runtime.InteropServices;
using WidgetCore;
using static WidgetCore.EverydayPlan;

namespace WidgetHost;

internal static class EverydayDevices
{
    internal static Snapshot Read(EverydayPlan plan, DateTimeOffset now, bool preview, bool locate) => plan switch
    {
        Runway r => Everyday.Recording(r, preview ? 25_100_000_000 : Available(r.Drive), now),
        Mouse when preview => Layout([new(-1080, 0, 1080, 1920), new(0, 0, 2560, 1440), new(2560, 0, 1920, 1080)],
            new Point(-585, 1080), now),
        Mouse => Monitors(now, locate),
        Sound when preview => Path(("USB microphone", false), ("Headphones", false), now),
        Sound => Communications(now),
        _ => Everyday.Calculate(plan, now)
    };

    private static long Available(string letter)
    {
        var drive = new DriveInfo(letter);
        if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
            throw new InvalidDataException("Choose a ready, fixed drive in Settings.");
        return drive.AvailableFreeSpace;
    }

    private static Snapshot Layout(Rectangle[] screens, Point? pointer, DateTimeOffset now)
    {
        string label = "Locate your pointer";
        if (pointer is Point at)
        {
            int i = Array.FindIndex(screens, r => r.Contains(at));
            if (i < 0) return Snapshot.Failure("Display layout changed. Locate again.");
            var bounds = screens[i];
            string name = screens.Length == 1 ? "Main" : i == 0 && bounds.Right <= screens[1].Left ? "Left" :
                i == screens.Length - 1 && bounds.Left >= screens[i - 1].Right ? "Right" : $"#{i + 1}";
            label = $"{name} {(bounds.Width < bounds.Height ? "portrait" : "landscape")} display";
        }
        return new(label, now, Detail: pointer == null ? "Choose Locate, then move the mouse." : "One snapshot · clears in 8 seconds",
            Footer: pointer == null ? "Desktop only · no tracking" : $"Located at {now.ToLocalTime():T}")
        { Diagram = new EverydayPlot.Displays(screens, pointer) };
    }

    private static Snapshot Monitors(DateTimeOffset now, bool locate)
    {
        var screens = new List<Rectangle>();
        if (!EnumDisplayMonitors(0, 0, (nint _, nint _, ref Rect r, nint _) =>
        {
            screens.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            return true;
        }, 0) || screens.Count == 0)
            return Snapshot.Failure("Windows could not read the display layout.");
        Point? pointer = null;
        if (locate)
        {
            if (!GetCursorPos(out var at)) return Snapshot.Failure("Pointer unavailable. Locate again.");
            pointer = at;
        }
        return Layout(screens.OrderBy(s => s.Left).ThenBy(s => s.Top).ToArray(), pointer, now);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool MonitorCallback(nint monitor, nint dc, ref Rect bounds, nint data);
    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point at);

    private static Snapshot Path((string Name, bool? Muted) mic, (string Name, bool? Muted) output, DateTimeOffset now)
    {
        static string State(bool? muted) => muted switch { true => "muted", false => "unmuted", null => "unknown" };
        return new($"{mic.Name} → {output.Name}", now, Detail: $"Mic {State(mic.Muted)} · output {State(output.Muted)}",
            Footer: $"Comms defaults · {now.ToLocalTime():T}")
        { Diagram = new EverydayPlot.Audio(mic.Muted, output.Muted) };
    }

    private static Snapshot Communications(DateTimeOffset now)
    {
        var devices = (IEnumDevices)new DeviceEnumerator();
        try { return Path(Endpoint(devices, 1, "No mic"), Endpoint(devices, 0, "No output"), now); }
        finally { Marshal.ReleaseComObject(devices); }
    }

    // Read only the friendly name and endpoint volume's mute bit. No audio stream is opened.
    private static (string, bool?) Endpoint(IEnumDevices devices, int flow, string fallback)
    {
        IDevice? device = null;
        IProperties? properties = null;
        IVolume? volume = null;
        string name = fallback;
        try
        {
            devices.GetDefaultAudioEndpoint(flow, 2 /* eCommunications */, out device);
            name = flow == 1 ? "Microphone" : "Output";
            device.OpenPropertyStore(0, out properties);
            var key = new PropertyKey { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            properties.GetValue(ref key, out var value);
            try
            {
                if (value.Type == 31 && Marshal.PtrToStringUni(value.Text) is { Length: > 0 } text)
                {
                    string clean = new(text.Where(c => char.IsLetterOrDigit(c) || " ()-_.".Contains(c)).Take(36).ToArray());
                    if (!string.IsNullOrWhiteSpace(clean)) name = clean;
                }
            }
            finally { PropVariantClear(ref value); }
            var iid = typeof(IVolume).GUID;
            device.Activate(ref iid, 23, 0, out volume);
            volume.GetMute(out bool muted);
            return (name, muted);
        }
        catch (Exception e) when (e is ExternalException or UnauthorizedAccessException or FileNotFoundException)
        { return (name, null); }
        finally
        {
            if (volume != null) Marshal.ReleaseComObject(volume);
            if (properties != null) Marshal.ReleaseComObject(properties);
            if (device != null) Marshal.ReleaseComObject(device);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Text; }
    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    private class DeviceEnumerator { }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumDevices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, int context, nint parameters, out IVolume volume);
        void OpenPropertyStore(int access, out IProperties store);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        void GetCount();
        void GetAt();
        void GetValue(ref PropertyKey key, out Variant value);
    }

    // Preserve the IAudioEndpointVolume vtable slots preceding GetMute.
    [ComImport, Guid("5cdf2c82-841e-4546-9722-0cf74078229a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar();
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar();
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute();
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
