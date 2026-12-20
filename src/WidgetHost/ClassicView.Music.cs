using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Windows.Storage.Pickers;
using WidgetCore;
using Windows.Media.Control;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using MediaSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using PlaybackInfo = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackInfo;
using RepeatMode = Windows.Media.MediaPlaybackAutoRepeatMode;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using SessionStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using Timeline = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionTimelineProperties;

namespace WidgetHost;

internal sealed partial class ClassicView
{
    // Playback and track metadata belong to this window, never to its recipe or the gallery.
    private sealed class NowPlaying : IDisposable
    {
        private readonly ClassicView view;
        private readonly Image cover;
        private readonly TextBlock title, artist;
        private readonly Button previous, play, next, repeat, mute;
        private readonly ModernPlayerView? modern;
        private readonly Action<bool, double, double>? drawClassic;
        private SessionManager? manager;
        private MediaSession? session;
        private MediaPlayer? player;
        private MediaPlaybackList? playlist;
        private readonly List<StorageFile> files = [];
        private int index = -1, revision;
        private bool busy, disposed;
        private MediaVolume? mixer;
        private MediaVolume.Channel[] outputs = [];
        private DateTimeOffset checkMute;
        private int muteRequest;
        private static NowPlaying? loopOwner;
        private readonly DispatcherTimer restart = new();
        private (MediaSession Session, string Title, TimeSpan End)? pendingRestart;
        private string? trackTitle;
        private bool restarting;

        public NowPlaying(ClassicView view, bool useModern)
        {
            this.view = view;
            if (useModern)
            {
                modern = new ModernPlayerView();
                view.canvas.Children.Add(modern);
                cover = modern.Cover;
                title = modern.Track;
                artist = modern.Artist;
                previous = modern.Previous;
                play = modern.Play;
                next = modern.Next;
                repeat = modern.Repeat;
                mute = modern.Mute;
                Describe(previous, "Previous track");
                Describe(next, "Next track");
                modern.Seek += async seconds => await Control(0, seconds);
            }
            else
            {
                var frame = view.Layer();
                cover = view.Place(new Image { Width = 92, Height = 92, Stretch = Stretch.UniformToFill }, 18, 18);
                title = view.Label(218, 62, 152, "", 18, White);
                artist = view.Label(218, 87, 152, "", 14, Silver);
                title.TextAlignment = artist.TextAlignment = TextAlignment.Left;
                title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
                title.IsHitTestVisible = artist.IsHitTestVisible = true;
                view.Place(new Rectangle { Width = 276, Height = 6, Fill = Paint(0x080D12), RadiusX = 3, RadiusY = 3 }, 16, 125);
                var progress = view.Place(new Rectangle { Height = 6, Fill = Paint(0x79CAE9), RadiusX = 3, RadiusY = 3 }, 16, 125);
                var knob = view.Dot(16, 128, 5.5, White);
                var position = view.Label(53, 145, 74, "", 12.5, Silver);
                var duration = view.Label(255, 145, 74, "", 12.5, Silver);
                position.TextAlignment = TextAlignment.Left;
                duration.TextAlignment = TextAlignment.Right;
                var previousShade = view.Dot(101, 178, 16, 0x232E39);
                var nextShade = view.Dot(207, 178, 16, 0x232E39);
                previous = view.Hit(82, 159, 38, 38, "Previous track");
                play = view.Hit(126, 150, 56, 56, "Play");
                next = view.Hit(188, 159, 38, 38, "Next track");
                repeat = view.Hit(15, 159, 40, 40, "Repeat");
                mute = view.Hit(253, 159, 40, 40, "Mute");
                drawClassic = (playing, elapsed, length) =>
                {
                    view.Show(frame, Math.Max(0, index) % 3 + (playing ? 3 : 0));
                    previousShade.Opacity = previous.IsEnabled ? 0 : .75;
                    nextShade.Opacity = next.IsEnabled ? 0 : .75;
                    progress.Width = length > 0 ? 276 * elapsed / length : 0;
                    Canvas.SetLeft(knob, 10.5 + progress.Width);
                    position.Text = ModernPlayerView.Time(elapsed);
                    duration.Text = length > 0 ? ModernPlayerView.Time(length) : "-:--";
                };
            }
            previous.Click += async (_, _) => await Control(-1);
            play.Click += async (_, _) => await Control(0);
            next.Click += async (_, _) => await Control(1);
            repeat.Click += async (_, _) => await ToggleRepeat();
            mute.Click += async (_, _) => await UpdateMute(toggle: true);
            restart.Tick += async (_, _) => await RestartTrack();
            Idle("Choose music", "Play to open files");
        }

        public void AddSources(MenuFlyout menu)
        {
            var choose = new MenuFlyoutItem { Text = "Choose audio files..." };
            var follow = new MenuFlyoutItem { Text = "Follow Windows media" };
            choose.Click += async (_, _) => await ChooseFiles();
            follow.Click += async (_, _) => await FollowWindows();
            menu.Opening += (_, _) => follow.IsEnabled = manager == null || session == null;
            if (menu.Items.Count > 0) menu.Items.Insert(0, new MenuFlyoutSeparator());
            menu.Items.Insert(0, follow);
            menu.Items.Insert(0, choose);
        }

        public void FollowIfIdle()
        {
            if (manager == null && player == null) _ = FollowWindows();
        }

        private void Icon(Button button, string glyph, string label, bool? active)
        {
            if (button.Content is not FontIcon icon)
            {
                icon = new FontIcon { FontSize = modern == null ? 18 : 16 };
                button.Content = icon;
            }
            if (icon.Glyph != glyph || !Equals(button.Tag, active))
            {
                icon.Glyph = glyph;
                button.Tag = active;
                icon.Opacity = active == null ? .45 : 1;
                if (modern == null) icon.Foreground = Paint(active == true ? 0x79CAE9 : Silver);
                else if (active == true) icon.Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
                else icon.ClearValue(IconElement.ForegroundProperty);
            }
            button.IsEnabled = active != null;
            Describe(button, label);
        }

        private void ShowMute(bool? value)
        {
            string scope = mixer?.Label ?? "this player";
            string label = outputs.Length > 1 ? $"Mute or unmute {scope} on an output" :
                value switch { true => $"Unmute {scope}", false => $"Mute {scope}", _ => "Mute unavailable" };
            Icon(mute, value == true ? "\uE74F" : "\uE767", label, value);
        }

        private async Task UpdateMute(bool toggle, MediaVolume.Channel? chosen = null)
        {
            if (disposed) return;
            if (toggle && chosen == null && outputs.Length > 1)
            {
                var menu = new MenuFlyout();
                foreach (var channel in outputs)
                {
                    var item = new MenuFlyoutItem { Text = $"{(channel.Muted ? "Unmute" : "Mute")} on {channel.Output}" };
                    item.Click += async (_, _) => await UpdateMute(true, channel);
                    menu.Items.Add(item);
                }
                menu.ShowAt(mute);
                return;
            }
            int request = ++muteRequest;
            checkMute = DateTimeOffset.MaxValue;
            try
            {
                if (player != null && chosen == null)
                {
                    if (toggle) player.IsMuted = !player.IsMuted;
                    ShowMute(player.IsMuted);
                }
                else if (mixer is { } output && session is { } current)
                {
                    if (toggle && manager?.GetCurrentSession() != current) { SelectSession(); return; }
                    var change = toggle ? chosen ?? outputs.SingleOrDefault() : null;
                    if (toggle) mute.IsEnabled = false;
                    var result = await Task.Run(() => output.ReadOrSetMute(change));
                    if (request != muteRequest) return;
                    outputs = result;
                    ShowMute(result.Length == 0 ? null : result.All(c => c.Muted));
                    if (change != null && !result.Any(c => c.Id == change.Id && c.Muted != change.Muted))
                        Notice(mute, "The audio output changed. Select Mute again.");
                }
            }
            catch (Exception e) when (MediaError(e))
            {
                Trace.TraceWarning("Audio session unavailable: 0x{0:X8}", e.HResult);
                if (request != muteRequest) return;
                outputs = [];
                ShowMute(null);
                if (toggle) Notice(mute, "Windows could not change this app's mute setting.");
            }
            finally
            {
                if (request == muteRequest) checkMute = DateTimeOffset.UtcNow.AddSeconds(2);
            }
        }

        private static void Notice(Button button, string message)
        {
            if (button.XamlRoot != null) new Flyout { Content = Ui.Label(message) }.ShowAt(button);
        }

        private void ShowRepeat(RepeatMode? mode)
        {
            string label = mode switch
            {
                null => "Repeat unavailable",
                RepeatMode.None when playlist != null && files.Count > 1 => "Repeat playlist",
                RepeatMode.None => "Repeat track",
                RepeatMode.List => "Turn off playlist repeat",
                _ => "Turn off track repeat"
            };
            Icon(repeat, mode == RepeatMode.Track ? "\uE8ED" : "\uE8EE", label, mode == null ? null : mode != RepeatMode.None);
        }

        private static MediaProgress Progress(PlaybackInfo info, Timeline? timeline, DateTimeOffset now) =>
            timeline == null ? default : MediaProgress.At(timeline.StartTime, timeline.EndTime, timeline.Position,
                timeline.LastUpdatedTime, now, info.PlaybackStatus == SessionStatus.Playing ? info.PlaybackRate ?? 1 : 0);

        private bool CanRestart(PlaybackInfo info, Timeline? timeline) =>
            trackTitle != null && info.Controls.IsPlaybackPositionEnabled && timeline != null && timeline.EndTime > timeline.StartTime &&
            timeline.MinSeekTime <= timeline.StartTime && timeline.LastUpdatedTime > DateTimeOffset.UnixEpoch;

        // Both styles can follow the same Windows session. Only the widget that
        // armed repeat may issue a seek, and switching tracks or closing it cancels the loop.
        private bool Looping => mixer != null && loopOwner?.mixer?.AppId == mixer.AppId;

        private void StopLoop()
        {
            if (loopOwner == this) loopOwner = null;
            restart.Stop();
            pendingRestart = null;
            restarting = false;
        }

        private void UpdateRepeat(PlaybackInfo info, Timeline? timeline, MediaProgress progress)
        {
            if (info.Controls.IsRepeatEnabled || !CanRestart(info, timeline))
            {
                if (loopOwner == this) StopLoop();
                ShowRepeat(info.Controls.IsRepeatEnabled ? info.AutoRepeatMode ?? RepeatMode.None : null);
                return;
            }
            ShowRepeat(Looping ? RepeatMode.Track : RepeatMode.None);
            if (loopOwner != this) return;
            if (progress.RestartDelay is not { } delay)
            {
                restart.Stop();
                restarting = false;
            }
            else if (!restarting && !restart.IsEnabled && session != null && trackTitle != null && timeline != null)
            {
                pendingRestart = (session, trackTitle, timeline.EndTime);
                restart.Interval = delay;
                restart.Start();
            }
        }

        private async Task ToggleRepeat()
        {
            if (busy || disposed) return;
            var target = session;
            busy = true;
            try
            {
                if (playlist != null) playlist.AutoRepeatEnabled = !playlist.AutoRepeatEnabled;
                else if (target != null && target.GetPlaybackInfo() is { } info)
                {
                    if (info.Controls.IsRepeatEnabled)
                    {
                        var mode = (info.AutoRepeatMode ?? RepeatMode.None) == RepeatMode.None ? RepeatMode.Track : RepeatMode.None;
                        if (!await target.TryChangeAutoRepeatModeAsync(mode) && target == session)
                            Notice(repeat, "This app declined the repeat request.");
                    }
                    else if (Looping) loopOwner?.StopLoop();
                    else if (CanRestart(info, target.GetTimelineProperties()))
                    {
                        loopOwner?.StopLoop();
                        loopOwner = this;
                    }
                }
                Tick(DateTimeOffset.UtcNow);
            }
            catch (Exception e) when (MediaError(e))
            {
                Trace.TraceWarning("Cannot change repeat: 0x{0:X8}", e.HResult);
                if (!disposed && target == session) Notice(repeat, "Repeat is not available for this track.");
            }
            finally { busy = false; }
        }

        private async Task RestartTrack()
        {
            restart.Stop();
            if (busy || disposed || loopOwner != this || pendingRestart is not { } cue || session != cue.Session) return;
            pendingRestart = null;
            var target = cue.Session;
            int track = revision;
            try
            {
                var media = await target.TryGetMediaPropertiesAsync();
                if (busy || disposed || track != revision || loopOwner != this || session != target) return;
                var info = target.GetPlaybackInfo();
                var time = target.GetTimelineProperties();
                if (media?.Title != cue.Title || time?.EndTime != cue.End || manager?.GetCurrentSession() != target)
                {
                    StopLoop();
                    return;
                }
                if (info == null || info.Controls.IsRepeatEnabled || !CanRestart(info, time) ||
                    Progress(info, time, DateTimeOffset.UtcNow).RestartDelay is not { TotalMilliseconds: < 200 }) return;
                restarting = true;
                if (await target.TryChangePlaybackPositionAsync(time.StartTime.Ticks)) return;
            }
            catch (Exception e) when (MediaError(e)) { Trace.TraceWarning("Cannot restart track: 0x{0:X8}", e.HResult); }
            if (track != revision || loopOwner != this) return;
            StopLoop();
            Notice(repeat, "This app could not restart the track.");
        }

        private void Idle(string heading, string detail)
        {
            title.Text = heading;
            artist.Text = detail;
            ToolTipService.SetToolTip(title, null);
            ToolTipService.SetToolTip(artist, null);
            cover.Source = null;
            ShowRepeat(null);
            ShowMute(null);
            Display(false, false, true, false, 0, 0);
        }

        private void Display(bool playing, bool back, bool toggle, bool forward, double elapsed, double length, bool seekable = false)
        {
            previous.IsEnabled = back;
            next.IsEnabled = forward;
            play.IsEnabled = toggle;
            Describe(play, player == null && session == null ? "Open music" : playing ? "Pause" : "Play");
            elapsed = length > 0 ? Math.Clamp(elapsed, 0, length) : Math.Max(0, elapsed);
            if (modern != null)
            {
                modern.SourceLabel.Text = player == null ? "Windows media" : "Local music";
                modern.PlayIcon.Glyph = playing ? "\uE769" : "\uE768";
                modern.UpdateTimeline(elapsed, length, seekable);
            }
            else drawClassic!(playing, elapsed, length);
        }

        private static bool MediaError(Exception e) => e is COMException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or InvalidCastException;

        private void Failed(string message, int code)
        {
            Trace.TraceWarning("Desktop Classics media: {0} (0x{1:X8})", message, code);
            if (disposed) return;
            if (manager != null) ReleaseSession();
            else Disconnect();
            Idle(message, "Choose audio files");
        }

        private async Task ChooseFiles()
        {
            if (busy || disposed) return;
            busy = true;
            try
            {
                var picker = new FileOpenPicker(view.Root.XamlRoot.ContentIslandEnvironment.AppWindowId);
                foreach (string extension in new[] { ".mp3", ".m4a", ".flac", ".wav", ".aac", ".wma", ".ogg" })
                    picker.FileTypeFilter.Add(extension);
                var picks = await picker.PickMultipleFilesAsync();
                if (disposed || picks.Count == 0) return;
                var chosen = new List<StorageFile>();
                foreach (var pick in picks)
                {
                    chosen.Add(await StorageFile.GetFileFromPathAsync(pick.Path));
                    if (disposed) return;
                }
                Disconnect();
                files.AddRange(chosen);
                playlist = new MediaPlaybackList();
                foreach (var file in files) playlist.Items.Add(new MediaPlaybackItem(MediaSource.CreateFromStorageFile(file)));
                player = new MediaPlayer();
                player.MediaFailed += PlaybackFailed;
                player.Source = playlist;
                player.Play();
                Tick(DateTimeOffset.UtcNow);
            }
            catch (Exception e) when (MediaError(e)) { Failed("Cannot open audio", e.HResult); }
            finally { busy = false; }
        }

        private void PlaybackFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            int code = args.ExtendedErrorCode?.HResult ?? (int)args.Error;
            view.Root.DispatcherQueue.TryEnqueue(() => { if (sender == player) Failed("Playback failed", code); });
        }

        private async Task FollowWindows()
        {
            if (busy || disposed) return;
            busy = true;
            try
            {
                Disconnect();
                Idle("Windows media", "Looking for a player");
                var result = await SessionManager.RequestAsync();
                if (disposed) return;
                manager = result;
                manager.CurrentSessionChanged += SessionChanged;
                SelectSession();
            }
            catch (Exception e) when (MediaError(e)) { Failed("Media unavailable", e.HResult); }
            finally { busy = false; }
        }

        private void SessionChanged(SessionManager sender, CurrentSessionChangedEventArgs args) =>
            view.Root.DispatcherQueue.TryEnqueue(() => { if (sender == manager) SelectSession(); });

        private void SelectSession()
        {
            try
            {
                ReleaseSession();
                session = manager!.GetCurrentSession();
                if (session == null) { Idle("No active player", "Play to open files"); return; }
                mixer = MediaVolume.ForApp(session.SourceAppUserModelId);
                session.MediaPropertiesChanged += SongChanged;
                _ = ReadMetadata(null, session);
                Tick(DateTimeOffset.UtcNow);
            }
            catch (Exception e) when (MediaError(e)) { Failed("Media unavailable", e.HResult); }
        }

        private void SongChanged(MediaSession sender, MediaPropertiesChangedEventArgs args) =>
            view.Root.DispatcherQueue.TryEnqueue(() =>
            {
                if (sender != session) return;
                _ = ReadMetadata(null, sender);
            });

        private async Task ReadMetadata(StorageFile? file, MediaSession? source)
        {
            int token = ++revision;
            modern?.CancelSeek();
            title.Text = file == null ? "Now playing" : System.IO.Path.GetFileNameWithoutExtension(file.Name);
            artist.Text = file == null ? "Windows media" : "Local audio";
            ToolTipService.SetToolTip(title, null);
            ToolTipService.SetToolTip(artist, null);
            cover.Source = null;
            try
            {
                using var stream = await ReadTrack();
                if (token != revision) return;
                ToolTipService.SetToolTip(title, title.Text);
                ToolTipService.SetToolTip(artist, artist.Text);
                if (stream == null || stream.Size is 0 or > 4194304) return;
                var image = new BitmapImage { DecodePixelWidth = 184 };
                await image.SetSourceAsync(stream);
                if (token == revision) cover.Source = image;
            }
            catch (Exception e) when (MediaError(e))
            {
                // A track without readable tags or cover art is still playable.
                Trace.TraceWarning("Media metadata unavailable: 0x{0:X8}", e.HResult);
            }

            async Task<IRandomAccessStream?> ReadTrack()
            {
                if (file != null)
                {
                    var tags = await file.Properties.GetMusicPropertiesAsync();
                    if (token != revision) return null;
                    if (!string.IsNullOrWhiteSpace(tags.Title)) title.Text = tags.Title;
                    if (!string.IsNullOrWhiteSpace(tags.Artist)) artist.Text = tags.Artist;
                    var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 184);
                    if (thumbnail?.Type == ThumbnailType.Image) return thumbnail;
                    thumbnail?.Dispose();
                    return null;
                }
                var media = await source!.TryGetMediaPropertiesAsync();
                if (token != revision || media == null) return null;
                // Artwork can arrive in a later properties notification for the same song.
                if (!string.IsNullOrWhiteSpace(media.Title))
                {
                    if (trackTitle != media.Title) StopLoop();
                    trackTitle = title.Text = media.Title;
                }
                if (!string.IsNullOrWhiteSpace(media.Artist)) artist.Text = media.Artist;
                return media.Thumbnail == null ? null : await media.Thumbnail.OpenReadAsync();
            }
        }

        public void Tick(DateTimeOffset now)
        {
            try
            {
                if (player != null && playlist != null)
                {
                    uint item = playlist.CurrentItemIndex;
                    int current = item < files.Count ? (int)item : 0;
                    if (index != current)
                    {
                        index = current;
                        _ = ReadMetadata(files[current], null);
                    }
                    var playback = player.PlaybackSession;
                    ShowRepeat(playlist.AutoRepeatEnabled ? (files.Count == 1 ? RepeatMode.Track : RepeatMode.List) : RepeatMode.None);
                    ShowMute(player.IsMuted);
                    Display(playback.PlaybackState == MediaPlaybackState.Playing, files.Count > 1, true, files.Count > 1,
                        playback.Position.TotalSeconds, playback.NaturalDuration.TotalSeconds, playback.CanSeek);
                }
                else if (session != null)
                {
                    var info = session.GetPlaybackInfo();
                    if (info == null || info.PlaybackStatus == SessionStatus.Closed)
                    {
                        ReleaseSession();
                        Idle("No active player", "Play to open files");
                        return;
                    }
                    var controls = info.Controls;
                    bool playing = info.PlaybackStatus == SessionStatus.Playing;
                    var timeline = session.GetTimelineProperties();
                    var progress = Progress(info, timeline, now);
                    UpdateRepeat(info, timeline, progress);
                    if (now >= checkMute) _ = UpdateMute(toggle: false);
                    Display(playing, controls.IsPreviousEnabled,
                        controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled),
                        controls.IsNextEnabled, progress.Elapsed, progress.Length, controls.IsPlaybackPositionEnabled);
                }
            }
            catch (Exception e) when (MediaError(e)) { Failed("Player unavailable", e.HResult); }
        }

        private async Task Control(int direction, double? seek = null)
        {
            if (busy || disposed) return;
            if (session == null && player == null)
            {
                if (direction == 0 && seek == null) await ChooseFiles();
                return;
            }
            var target = session;
            busy = true;
            try
            {
                if (player != null && playlist != null)
                {
                    if (seek is double seconds)
                    {
                        if (player.PlaybackSession.CanSeek) player.PlaybackSession.Position = TimeSpan.FromSeconds(seconds);
                    }
                    else if (direction != 0) playlist.MoveTo((uint)((index + files.Count + direction) % files.Count));
                    else if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) player.Pause();
                    else player.Play();
                }
                else if (target is { } current)
                {
                    var info = current.GetPlaybackInfo();
                    if (info == null || info.PlaybackStatus == SessionStatus.Closed) { SelectSession(); return; }
                    bool accepted;
                    if (seek is double seconds)
                    {
                        var timeline = current.GetTimelineProperties();
                        if (!info.Controls.IsPlaybackPositionEnabled || timeline == null) return;
                        var time = timeline.StartTime + TimeSpan.FromSeconds(seconds);
                        if (timeline.MaxSeekTime > timeline.MinSeekTime)
                            time = TimeSpan.FromTicks(Math.Clamp(time.Ticks, timeline.MinSeekTime.Ticks, timeline.MaxSeekTime.Ticks));
                        accepted = await current.TryChangePlaybackPositionAsync(time.Ticks);
                    }
                    else accepted = direction switch
                    {
                        -1 => await current.TrySkipPreviousAsync(),
                        1 => await current.TrySkipNextAsync(),
                        _ when info.Controls.IsPlayPauseToggleEnabled => await current.TryTogglePlayPauseAsync(),
                        _ when info.PlaybackStatus == SessionStatus.Playing => await current.TryPauseAsync(),
                        _ => await current.TryPlayAsync()
                    };
                    if (current != session) return;
                    if (!accepted) artist.Text = "Control unavailable";
                }
                Tick(DateTimeOffset.UtcNow);
            }
            catch (Exception e) when (MediaError(e) || e is OverflowException)
            {
                // The user may have switched to another app while the request was in flight.
                if (target == session) Failed("Playback failed", e.HResult);
            }
            finally { busy = false; }
        }

        private void ReleaseSession()
        {
            revision++;
            StopLoop();
            trackTitle = null;
            muteRequest++;
            mixer = null;
            outputs = [];
            checkMute = default;
            ShowMute(null);
            modern?.CancelSeek();
            var old = session;
            session = null;
            if (old != null) old.MediaPropertiesChanged -= SongChanged;
        }

        private void Disconnect()
        {
            ReleaseSession();
            if (manager != null) manager.CurrentSessionChanged -= SessionChanged;
            manager = null;
            if (player != null)
            {
                player.MediaFailed -= PlaybackFailed;
                player.Dispose();
                player = null;
            }
            if (playlist != null)
            {
                foreach (var item in playlist.Items) item.Source.Dispose();
                playlist = null;
            }
            files.Clear();
            index = -1;
        }

        public void Dispose()
        {
            disposed = true;
            Disconnect();
        }
    }
}
