# Kyro Island plugins

Plugins extend Kyro Island with commands in the `Alt+Space` command bar. A plugin can also observe the active music session and periodic clock ticks, show an island notification, or open an HTTP(S) URL.

## Install and build

1. Open **Settings → Plugins → Create example**. Kyro Island creates `%LOCALAPPDATA%\Kyro Island\Plugins\HelloPlugin` with a starter project and a copy of the SDK assembly.
2. Install the .NET 10 SDK if you do not already have it.
3. Run `build-plugin.bat` from that folder. The output assembly is written beside `plugin.json`.
4. In Kyro Island, press **Reload**. The plugin's command appears in the `Alt+Space` command bar. Search by its title or keywords.

To install someone else's plugin, copy its folder (including `plugin.json`, its DLL, and any dependencies) under the same `Plugins` folder and reload. Use the switch beside a plugin to enable or disable it.

## Manifest

Each plugin folder has a `plugin.json` file:

```json
{
  "id": "sample.hello",
  "name": "Hello plugin",
  "version": "1.0.0",
  "entryAssembly": "HelloPlugin.dll",
  "entryType": "HelloPlugin.HelloPlugin",
  "enabled": true
}
```

`entryType` is optional when the assembly contains exactly one `IIslandPlugin` implementation. `id` must be unique among installed plugins.

## API

Reference `KyroIsland.PluginSdk.dll` from the plugin project. Implement `IIslandPlugin`, register commands in `Start`, and unsubscribe from events in `Stop`:

```csharp
using KyroIsland.PluginSdk;

public sealed class HelloPlugin : IIslandPlugin
{
    private IIslandPluginContext? _island;

    public void Start(IIslandPluginContext island)
    {
        _island = island;
        island.MediaChanged += OnMediaChanged;
        island.RegisterCommand(new PluginCommand(
            "hello", "Say hello", "Example community command", "★",
            ["hello", "example"],
            _ => { island.ShowNotification("Hello", "The plugin ran from the island."); return Task.CompletedTask; }));
    }

    private void OnMediaChanged(object? sender, IslandMediaChangedEventArgs e)
    {
        // e.Media is null when no media session is selected.
    }

    public void Stop()
    {
        if (_island != null) _island.MediaChanged -= OnMediaChanged;
        _island = null;
    }
}
```

Plugin commands appear in search and can implement application-specific actions. `IIslandPluginContext` exposes only Kyro Island's supported extension API; it does not expose internal app classes. Plugin assemblies still run as normal .NET code under the current Windows user account. They are not sandboxed, so install only plugins you trust.

## Compatibility

The SDK API is versioned with Kyro Island. Keep plugin dependencies beside the plugin assembly and target `net10.0-windows10.0.19041.0`. If a plugin fails to load, its error appears in **Settings → Plugins**, and details are written to `%LOCALAPPDATA%\DynamicIsland\log.txt`.
