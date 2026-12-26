using System.IO;
using ScreenRecorderLib;

namespace DynamicIsland.Services;

/// <summary>Records the main monitor to MP4 (H.264) with system sound and/or microphone.</summary>
public sealed class ScreenRecording
{
    private Recorder? _recorder;
    private string _outputPath = "";
    private int _finished;

    public bool IsRecording { get; private set; }
    public DateTime StartedAt { get; private set; }

    /// <summary>Path of the finished file, or null + error text.</summary>
    public event Action<string?, string?>? Finished;

    public static string VideosFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!string.IsNullOrWhiteSpace(root))
            {
                var dir = Path.Combine(root, "Kyro Island");
                if (TryPrepareFolder(dir)) return dir;
                Log.Write($"recording: Videos folder is not writable: '{dir}', using local fallback");
            }
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kyro Island", "Recordings");
            if (TryPrepareFolder(fallback)) return fallback;
            throw new IOException($"Could not create or write to the recording folder: {fallback}");
        }
    }

    private static bool TryPrepareFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, $".kyro-write-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            File.Delete(probe);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"recording: cannot use folder '{path}': {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public void Start(bool systemAudio, bool microphone)
    {
        if (IsRecording) return;
        Interlocked.Exchange(ref _finished, 0);

        try
        {
        var sources = new SourceOptions
        {
            RecordingSources = { new DisplayRecordingSource(DisplayRecordingSource.MainMonitor) },
        };
        var audio = new AudioOptions { IsAudioEnabled = systemAudio || microphone };
        audio.AudioSources ??= new List<AudioSourceBase>();
        if (systemAudio)
        {
            // what you hear, from the current default output device
            var outs = Recorder.GetSystemAudioLoopbackDevices();
            var dev = outs.FirstOrDefault(d => d.IsDefaultDevice) ?? outs.FirstOrDefault();
            if (dev != null) audio.AudioSources.Add(dev);
        }
        if (microphone)
        {
            var mics = Recorder.GetSystemAudioCaptureDevices();
            var mic = mics.FirstOrDefault(d => d.IsDefaultDevice) ?? mics.FirstOrDefault();
            if (mic != null) audio.AudioSources.Add(mic);
        }
        audio.IsAudioEnabled = audio.AudioSources.Count > 0;

        var options = new RecorderOptions
        {
            SourceOptions = sources,
            AudioOptions = audio,
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = 60,
                IsFixedFramerate = false,
                IsHardwareEncodingEnabled = true,
                Quality = 80,
                Encoder = new H264VideoEncoder
                {
                    BitrateMode = H264BitrateControlMode.Quality,
                    EncoderProfile = H264Profile.High,
                },
            },
            MouseOptions = new MouseOptions { IsMousePointerEnabled = true },
        };

        _recorder = Recorder.CreateRecorder(options);
        _recorder.OnRecordingComplete += (_, e) =>
        {
            // Some Windows setups report the output directory from this callback.
            // Prefer a real file and fall back to the exact path passed to Record().
            var reported = e.FilePath;
            var saved = IsUsableFile(reported) ? reported : IsUsableFile(_outputPath) ? _outputPath : null;
            Log.Write($"recording complete: reported='{reported}', requested='{_outputPath}', resolved='{saved}'");
            Done(saved, saved == null ? "The recorder finished but did not create an MP4 file." : null);
        };
        _recorder.OnRecordingFailed += (_, e) => Done(null, e.Error);

        var path = Path.Combine(VideosFolder, L.T("Запись экрана") + DateTime.Now.ToString(" yyyy-MM-dd HH-mm-ss-fff") + ".mp4");
        _outputPath = path;
        StartedAt = DateTime.Now;
        IsRecording = true;
        _recorder.Record(path);
        Log.Write($"recording started: output='{path}', systemAudio={systemAudio}, microphone={microphone}");
        }
        catch (Exception ex)
        {
            IsRecording = false;
            var recorder = _recorder;
            _recorder = null;
            _outputPath = "";
            try { recorder?.Dispose(); } catch { }
            Log.Write("recording: start failed: " + ex);
            Finished?.Invoke(null, ex.Message);
        }
    }

    public void Stop()
    {
        if (!IsRecording) return;
        try
        {
            Log.Write($"recording stop requested: output='{_outputPath}'");
            _recorder?.Stop();
        }
        catch (Exception ex)
        {
            Log.Write("recording: stop failed: " + ex);
            Done(null, ex.Message);
        }
    }

    private void Done(string? path, string? error)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        IsRecording = false;
        var r = _recorder;
        _recorder = null;
        _outputPath = "";
        Finished?.Invoke(path, error);
        // never dispose the recorder from inside its own callback - it deadlocks
        Task.Run(async () =>
        {
            await Task.Delay(500);
            try { r?.Dispose(); } catch { /* already disposed */ }
        });
    }

    private static bool IsUsableFile(string? path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && File.Exists(path) && new FileInfo(path).Length > 0; }
        catch { return false; }
    }
}
