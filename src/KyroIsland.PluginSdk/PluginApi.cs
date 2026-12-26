namespace KyroIsland.PluginSdk;

/// <summary>Entry point implemented by a Kyro Island plugin.</summary>
public interface IIslandPlugin
{
    void Start(IIslandPluginContext context);
    void Stop();
}

/// <summary>Capabilities and live app state exposed to one plugin.</summary>
public interface IIslandPluginContext
{
    string AppVersion { get; }
    IslandMediaState? CurrentMedia { get; }
    event EventHandler<IslandMediaChangedEventArgs>? MediaChanged;
    event EventHandler<IslandTickEventArgs>? Tick;

    void RegisterCommand(PluginCommand command);
    void ShowNotification(string title, string? message = null);
    bool OpenUrl(string url);
}

/// <summary>A command appears in the island's Alt+Space command bar and can run plugin code.</summary>
public sealed record PluginCommand(
    string Id,
    string Title,
    string Description,
    string Glyph,
    IReadOnlyList<string> Keywords,
    Func<CancellationToken, Task> Execute);

/// <summary>Read-only snapshot of the media session currently displayed by the island.</summary>
public sealed record IslandMediaState(
    string Title,
    string Artist,
    string AppId,
    bool IsPlaying,
    TimeSpan Position,
    TimeSpan Duration);

public sealed class IslandMediaChangedEventArgs(IslandMediaState? media) : EventArgs
{
    public IslandMediaState? Media { get; } = media;
}

public sealed class IslandTickEventArgs(DateTimeOffset now) : EventArgs
{
    public DateTimeOffset Now { get; } = now;
}
