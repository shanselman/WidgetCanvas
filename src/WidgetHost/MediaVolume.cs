using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.ApplicationModel;

namespace WidgetHost;

// Windows media transport has no mute command. Use the matching app's mixer
// session, never the master output or an unrelated stream that happens to be active.
internal sealed record MediaVolume(string AppId, string? Executable, string Label)
{
    internal sealed record Channel(string Id, string Output, bool Muted);

    public static MediaVolume ForApp(string id)
    {
        string? name = null;
        if (id.Contains('!') && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            try
            {
                var app = AppInfo.GetFromAppUserModelId(id);
                // Edge web apps have their own transport identity but share Edge's audio session.
                if (app?.Package?.Dependencies.Any(p => p.Id.Name == "Microsoft.MicrosoftEdge.Stable") == true)
                    return new(id, "msedge", "Microsoft Edge (all tabs)");
                name = app?.DisplayInfo.DisplayName;
            }
            catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Media app name unavailable: 0x{0:X8}", e.HResult);
            }
        }
        string exe = Path.GetFileName(id);
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe[..^4];
        return exe.ToLowerInvariant() switch
        {
            "msedge" => new(id, "msedge", "Microsoft Edge (all tabs)"),
            "chrome" => new(id, "chrome", "Chrome (all tabs)"),
            "firefox" => new(id, "firefox", "Firefox (all tabs)"),
            _ => new(id, id.Contains('!') ? null : exe, name ?? "media app")
        };
    }

    private bool Matches(int processId)
    {
        if (processId <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(processId);
            if (Executable != null) return string.Equals(process.ProcessName, Executable, StringComparison.OrdinalIgnoreCase);
            uint size = 131; // APPLICATION_USER_MODEL_ID_MAX_LENGTH plus terminator.
            var id = new StringBuilder((int)size);
            return GetApplicationUserModelId(process.SafeHandle, ref size, id) == 0 && id.ToString() == AppId;
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException)
        {
            // A mixer entry can outlive its process.
            Trace.TraceInformation("Cannot identify audio session: 0x{0:X8}", e.HResult);
            return false;
        }
    }

    public Channel[] ReadOrSetMute(Channel? change = null)
    {
        var matches = new List<(object Stream, string Output, bool Active)>();
        try
        {
            foreach (var (manager, output) in EverydayDevices.PlaybackServices<IAudioSessionManager2>())
            {
                manager.GetSessionEnumerator(out var sessions);
                try
                {
                    sessions.GetCount(out int count);
                    for (int i = 0; i < count; i++)
                    {
                        sessions.GetSession(i, out var item);
                        try
                        {
                            var session = (IAudioSessionControl2)item;
                            session.GetState(out int state);
                            if (state == 2 /* expired */) continue;
                            session.GetProcessId(out int pid);
                            if (!Matches(pid)) continue;
                            matches.Add((item, output, state == 1));
                            item = null;
                        }
                        finally { if (item != null) Marshal.ReleaseComObject(item); }
                    }
                }
                finally { Marshal.ReleaseComObject(sessions); }
            }
            // A rerouted app can leave an idle stream on the old output. If the
            // route changed since the click, never apply that click to a new stream.
            bool hasLive = matches.Any(m => m.Active);
            var channels = new List<Channel>();
            foreach (var (stream, output, active) in matches)
            {
                if (hasLive && !active || stream is not ISimpleAudioVolume volume) continue;
                ((IAudioSessionControl2)stream).GetSessionInstanceIdentifier(out string id);
                if (change?.Id == id) volume.SetMute(!change.Muted, 0);
                volume.GetMute(out bool muted);
                channels.Add(new(id, output, muted));
            }
            return [.. channels];
        }
        finally
        {
            foreach (var match in matches) Marshal.ReleaseComObject(match.Stream);
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(Microsoft.Win32.SafeHandles.SafeProcessHandle handle,
        ref uint length, StringBuilder id);

    [ComImport, Guid("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("e2f5bb11-0570-40ca-acdd-3aa01277dee8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out int state);
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetProcessId(out int id);
    }

    [ComImport, Guid("87ce5498-68d6-44e5-9215-6da47ef883d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume();
        void GetMasterVolume();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, nint context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
