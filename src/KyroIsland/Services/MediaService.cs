using System.IO;
using System.Windows.Media.Imaging;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string SourceApp,
    string AppId,
    BitmapImage? Art,
    bool IsPlaying,
    TimeSpan Position,
    DateTimeOffset PositionUpdatedAt,
    TimeSpan Duration)
{
    /// <summary>The album, when the player tells it (lyrics are found more exactly with it).</summary>
    public string Album { get; init; } = "";

    public TimeSpan CurrentPosition
    {
        get
        {
            var pos = Position;
            if (IsPlaying && PositionUpdatedAt != default)
                pos += DateTimeOffset.Now - PositionUpdatedAt;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
            return pos;
        }
    }
}

/// <summary>
/// Reads "now playing" from any app that reports to Windows media controls
/// (Spotify, Яндекс Музыка, AIMP, browsers, etc.) and controls playback.
/// </summary>
public sealed class MediaService
{
    private readonly object _lock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private string _title = "", _artist = "", _source = "", _appId = "", _album = "";
    private LegacyPlayers.Track? _legacy;
    private BitmapImage? _art;
    private bool _playing;
    private TimeSpan _position, _duration;
    private DateTimeOffset _positionAt;
    private int _playbackCommandSerial;

    public event Action? Changed;

    /// <summary>A session the user picked: followed even while another one plays (until it goes away).</summary>
    private string _chosen = "";

    /// <summary>Every app reporting to Windows media controls now: its media id, a name to show, whether it plays.</summary>
    public IReadOnlyList<(string AppId, string Name, bool Playing)> Sessions()
    {
        if (_manager == null) return [];
        try
        {
            return _manager.GetSessions().Select(s => (s.SourceAppUserModelId ?? "", PrettyAppName(s.SourceAppUserModelId ?? ""),
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)).ToList();
        }
        catch (Exception e) { Log.Write("media sessions: " + e.Message); return []; }
    }

    /// <summary>Follow this app's session (the widget's switcher).</summary>
    public void Choose(string appId)
    {
        var s = _manager?.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId == appId);
        if (s == null) return;
        _chosen = appId;
        Attach(s);
    }

    /// <summary>The next session after the one shown (wraps around).</summary>
    public void ChooseNext()
    {
        var list = Sessions();
        if (list.Count < 2) return;
        int i = list.ToList().FindIndex(x => x.AppId == _appId);
        Choose(list[(i + 1) % list.Count].AppId);
    }

    public MediaSnapshot? Current
    {
        get
        {
            lock (_lock)
            {
                if (_session == null)
                {
                    var l = _legacy;
                    return l == null ? null
                        : new MediaSnapshot(l.Title, l.Artist, L.T(l.App), l.App, null, l.Playing,
                            TimeSpan.Zero, default, TimeSpan.Zero);
                }
                return new MediaSnapshot(_title, _artist, _source, _appId, _art, _playing, _position, _positionAt, _duration) { Album = _album };
            }
        }
    }

    /// <summary>Call ~once a second: picks up AIMP / Winamp when no modern player is active.</summary>
    public void PollLegacy()
    {
        // Windows' "current" session can be a paused tab while another app plays - follow the one that plays
        if (_chosen.Length > 0 && _manager != null)
        {
            try { if (_manager.GetSessions().All(x => x.SourceAppUserModelId != _chosen)) _chosen = ""; }
            catch { _chosen = ""; }
        }
        if (_manager != null && !_playing && _chosen.Length == 0)
        {
            try
            {
                var playing = _manager.GetSessions().FirstOrDefault(s =>
                    s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                if (playing != null && playing != _session) Attach(playing);
            }
            catch (Exception ex) { Log.Error("media: sessions", ex); }
        }

        if (_session != null) { _legacy = null; return; }
        var now = LegacyPlayers.Detect();
        if (now != _legacy)
        {
            _legacy = now;
            Changed?.Invoke();
        }
    }

    /// <summary>Windows gave us its media sessions (false: the media API is not available on this system).</summary>
    public bool Ready => _manager != null;

    public async Task InitAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (m, _) =>
        {
            // A paused player often stops being Windows' "current" session. Keep its
            // session so Play resumes the same track; PollLegacy will switch when a
            // different session actually starts playing.
            var cur = m.GetCurrentSession();
            if (_session != null && cur != null && cur != _session &&
                cur.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                !string.Equals(cur.SourceAppUserModelId, _appId, StringComparison.OrdinalIgnoreCase)) return;
            if (_session != null && cur == null)
            {
                // A number of players remove their session from CurrentSession when paused.
                // Keep its metadata so the track stays visible, but don't leave the UI showing Pause.
                SetPlaybackState(false);
                return;
            }
            if (_chosen.Length > 0 && _session != null && cur?.SourceAppUserModelId != _chosen) return;
            Attach(cur);
        };
        Attach(_manager.GetCurrentSession());
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_lock)
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            _session = session;
            _title = _artist = _source = _appId = _album = "";
            _art = null;
            _playing = false;
            _position = _duration = TimeSpan.Zero;
            _positionAt = default;

            if (session != null)
            {
                session.MediaPropertiesChanged += OnPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackChanged;
                session.TimelinePropertiesChanged += OnTimelineChanged;
                _appId = session.SourceAppUserModelId ?? "";
                _source = PrettyAppName(_appId);
                ReadPlayback(session);
                ReadTimeline(session);
            }
        }

        Changed?.Invoke();
        if (session != null) _ = ReadPropertiesAsync(session);
    }

    /// <summary>
    /// A player can replace its Windows media session after pausing. Keep commands off the old object:
    /// it may still return success even though the app no longer listens to it.
    /// </summary>
    private GlobalSystemMediaTransportControlsSession? ResolveLiveSession()
    {
        var session = _session;
        if (_manager == null || _appId.Length == 0) return session;
        try
        {
            var live = _manager.GetSessions().FirstOrDefault(s =>
                string.Equals(s.SourceAppUserModelId, _appId, StringComparison.OrdinalIgnoreCase));
            if (live != null && live != session)
            {
                Attach(live);
                return live;
            }
            if (live == null && session != null) SetPlaybackState(false);
            // A paused app may temporarily drop out of GetSessions while keeping its session object
            // resumable. Try that object with the cached paused state before using the global key.
            return live ?? session;
        }
        catch (Exception ex)
        {
            Log.Write("media: resolve session: " + ex.GetType().Name);
            return session;
        }
    }

    private bool IsLiveSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session == null || _manager == null || _appId.Length == 0) return session != null;
        try
        {
            return _manager.GetSessions().Any(s =>
                string.Equals(s.SourceAppUserModelId, _appId, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ = ReadPropertiesAsync(s);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
    {
        lock (_lock) { if (s == _session) ReadPlayback(s); }
        Changed?.Invoke();
    }

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
    {
        lock (_lock) { if (s == _session) ReadTimeline(s); }
        Changed?.Invoke();
    }

    /// <summary>Diagnostics: what the player reports right now, untouched.</summary>
    public string RawTimeline()
    {
        var s = _session;
        if (s == null) return "no session";
        try
        {
            var t = s.GetTimelineProperties();
            return $"app={s.SourceAppUserModelId} pos={t.Position.TotalSeconds:0.000} start={t.StartTime.TotalSeconds:0.0} updated={(DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds:0.000}s ago";
        }
        catch (Exception e) { return e.Message; }
    }

    private Windows.Media.MediaPlaybackAutoRepeatMode? _repeat;
    private bool _canRepeat;

    /// <summary>The player's repeat mode (null when it doesn't tell) and whether it lets us change it.</summary>
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat { get { lock (_lock) return _session != null ? _repeat : null; } }
    public bool CanRepeat { get { lock (_lock) return _session != null && _canRepeat; } }

    /// <summary>Off → whole list → this track → off. Players that don't support it simply ignore the request.</summary>
    public async Task CycleRepeat()
    {
        try
        {
            var s = _session;
            if (s == null) return;
            var next = _repeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
            if (await s.TryChangeAutoRepeatModeAsync(next)) { lock (_lock) _repeat = next; Changed?.Invoke(); }
        }
        catch (Exception ex) { Log.Write("media: repeat: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private void ReadPlayback(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var wasPlaying = _playing;
            var info = s.GetPlaybackInfo();
            _repeat = info.AutoRepeatMode;
            _canRepeat = info.Controls.IsRepeatEnabled;
            _playing = info.PlaybackStatus ==
                       GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Freeze/unfreeze the extrapolated position at the moment state flips.
            if (wasPlaying && !_playing && _positionAt != default)
            {
                _position += DateTimeOffset.Now - _positionAt;
                _positionAt = DateTimeOffset.Now;
            }
            else if (!wasPlaying && _playing)
            {
                _positionAt = DateTimeOffset.Now;
            }
        }
        catch { /* session went away */ }
    }

    private void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var t = s.GetTimelineProperties();
            _position = t.Position;
            _duration = t.EndTime - t.StartTime;
            _positionAt = t.LastUpdatedTime;
        }
        catch { /* session went away */ }
    }

    private async Task ReadPropertiesAsync(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            if (props == null) return;
            var art = props.Thumbnail != null ? await LoadArtAsync(props.Thumbnail) : null;

            lock (_lock)
            {
                if (s != _session) return;
                _title = props.Title ?? "";
                _artist = props.Artist ?? "";
                _album = props.AlbumTitle ?? "";
                _art = art;
            }
            Changed?.Invoke();
        }
        catch { /* player refused or closed */ }
    }

    private static async Task<BitmapImage?> LoadArtAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 400;   // fills a whole small widget at 150 %
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task TogglePlayPause()
    {
        bool useSystemMediaKey = false;
        bool desiredPlaying;
        int commandSerial = 0;
        GlobalSystemMediaTransportControlsSession? commandedSession = null;
        try
        {
            var session = ResolveLiveSession();
            if (session != null)
            {
                var isLive = IsLiveSession(session);
                var playing = isLive
                    ? session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    : _playing;
                desiredPlaying = !playing;
                // Ask for the exact state first. Some players accept TryTogglePlayPauseAsync without
                // actually resuming after a pause, which made the button look clickable but do nothing.
                // A stale paused GSMTC object can acknowledge TryPlayAsync without reaching its player.
                // Send an explicit play/pause request, then verify the state and retry via the current
                // session or system media key if Windows replaced/removed the original session.
                bool sent = desiredPlaying ? await session.TryPlayAsync() : await session.TryPauseAsync();
                if (!sent && isLive) sent = await session.TryTogglePlayPauseAsync();
                if (!sent || !isLive)
                {
                    Log.Write($"media: play/pause fallback for {session.SourceAppUserModelId}; live={isLive}, accepted={sent}");
                    useSystemMediaKey = true;
                }
                else
                {
                    commandedSession = session;
                    commandSerial = Interlocked.Increment(ref _playbackCommandSerial);
                }
            }
            else
            {
                desiredPlaying = !(_legacy?.Playing ?? _playing);
                if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
                else useSystemMediaKey = true;
            }

            SetPlaybackState(desiredPlaying);
        }
        catch (Exception ex)
        {
            Log.Write("media: play/pause: " + ex.GetType().Name + ": " + ex.Message);
            useSystemMediaKey = true;
            desiredPlaying = !_playing;
        }
        if (useSystemMediaKey)
        {
            try { Native.PressKey(0xB3); } // VK_MEDIA_PLAY_PAUSE: last-resort route for players without a usable session
            catch (Exception ex) { Log.Write("media: system play/pause key: " + ex.GetType().Name); }
        }
        else if (commandSerial != 0) _ = VerifyPlaybackCommandAsync(desiredPlaying, commandSerial, commandedSession);
    }

    private void SetPlaybackState(bool playing)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.Now;
            if (playing && !_playing) _positionAt = now;
            else if (!playing && _playing && _positionAt != default) _position += now - _positionAt;
            _playing = playing;
            _positionAt = now;
        }
        Changed?.Invoke();
    }

    /// <summary>A session can acknowledge a command while its app ignores the stale session object.</summary>
    private async Task VerifyPlaybackCommandAsync(bool desiredPlaying, int serial, GlobalSystemMediaTransportControlsSession? commandedSession)
    {
        try
        {
            await Task.Delay(500);
            if (serial != Volatile.Read(ref _playbackCommandSerial)) return;
            var live = ResolveLiveSession();
            var actual = live?.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (actual == desiredPlaying) return;
            var current = IsLiveSession(live) ? live : null;
            if (current != null && current != commandedSession)
            {
                var retried = desiredPlaying ? await current.TryPlayAsync() : await current.TryPauseAsync();
                if (retried)
                {
                    await Task.Delay(350);
                    if (serial != Volatile.Read(ref _playbackCommandSerial)) return;
                    var refreshed = ResolveLiveSession();
                    if ((refreshed?.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) == desiredPlaying) return;
                }
            }
            Native.PressKey(0xB3);
            SetPlaybackState(desiredPlaying);
        }
        catch (Exception ex) { Log.Write("media: verify play/pause: " + ex.GetType().Name); }
    }

    public async Task Next()
    {
        try
        {
            var session = ResolveLiveSession();
            if (session != null) await session.TrySkipNextAsync();
            else if (_legacy != null) LegacyPlayers.Next(_legacy);
            else Native.PressKey(0xB0);
        }
        catch (Exception ex) { Log.Write("media: next: " + ex.GetType().Name + ": " + ex.Message); }
    }

    public async Task Previous()
    {
        try
        {
            var session = ResolveLiveSession();
            if (session != null) await session.TrySkipPreviousAsync();
            else if (_legacy != null) LegacyPlayers.Previous(_legacy);
            else Native.PressKey(0xB1);
        }
        catch (Exception ex) { Log.Write("media: previous: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>Island's own player: Windows media controls can't move it, so a seek goes to it directly.</summary>
    public Func<TimeSpan, bool>? OwnSeek { get; set; }

    public async Task Seek(TimeSpan position)
    {
        if (_session != null && IsOwn(_appId)) 
        {
            if (OwnSeek?.Invoke(position) != true) return;
            lock (_lock) { _position = position; _positionAt = DateTimeOffset.Now; }   // Windows hears of it seconds later
            Changed?.Invoke();
            return;
        }
        try
        {
            var session = ResolveLiveSession();
            if (session == null) return;
            var timeline = session.GetTimelineProperties();
            var duration = timeline.EndTime - timeline.StartTime;
            if (duration <= TimeSpan.Zero) return;
            var target = timeline.StartTime + TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, duration.Ticks));
            var moved = await session.TryChangePlaybackPositionAsync(target.Ticks);
            if (!moved) Log.Write($"media: seek unsupported by {session.SourceAppUserModelId}");
            else
            {
                lock (_lock)
                {
                    if (session == _session)
                    {
                        _position = target;
                        _positionAt = DateTimeOffset.Now;
                    }
                }
                Changed?.Invoke();
            }
        }
        catch (Exception ex) { Log.Write("media: seek: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The service open in Island's own player window: Windows only sees "msedgewebview2.exe".</summary>
    public static string WebPlayerName { get; set; } = "";

    /// <summary>Pause this app's session, whichever one the island shows.</summary>
    public async Task Pause(string appId)
    {
        try
        {
            foreach (var s in _manager?.GetSessions() ?? [])
                if (s.SourceAppUserModelId == appId) await s.TryPauseAsync();
        }
        catch (Exception ex) { Log.Write("media: pause: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The session of Island's own player (radio, files).</summary>
    public static bool IsOwn(string aumid) => aumid.Contains("Island", StringComparison.OrdinalIgnoreCase);

    public static string PrettyAppName(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "";
        if (aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0) return WebPlayerName;
        if (IsOwn(aumid)) return "Island";
        // the Yandex Music app ("ru.yandex.desktop.music") and its old Store version ("A025C540.Yandex.Music_…!App")
        if (aumid.Contains("yandex", StringComparison.OrdinalIgnoreCase) && aumid.Contains("music", StringComparison.OrdinalIgnoreCase))
            return L.T("Яндекс Музыка");
        // installed web apps: "Chrome._crx_<id>", "MSEdge._crx_<id>"
        var crx = aumid.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        if (crx > 0) return (aumid[..crx].Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ? "Edge" : aumid[..crx]) + L.T(" · веб-приложение");
        var name = aumid;
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Replace("App", "", StringComparison.Ordinal).Trim();
        if (name.Length == 0) return "";
        // Firefox and some others report a hash instead of a name.
        if (name.Length >= 12 && name.All(Uri.IsHexDigit)) return L.T("Браузер");
        return char.ToUpper(name[0]) + name[1..];
    }
}
