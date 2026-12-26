<!-- Kyro Island · README -->
<div align="center">
  <img src="assets/kyro-banner.svg" alt="Kyro Island — a customizable island for your Windows desktop" width="100%">

  <p>
    <strong>A customizable desktop island for Windows.</strong><br>
    Media controls, useful widgets, themes and a plugin system — gathered in one compact experience.
  </p>

  <p>
    <img src="https://img.shields.io/badge/platform-Windows-8B5CF6?style=flat-square&logo=windows&logoColor=white" alt="Windows">
    <img src="https://img.shields.io/badge/.NET-10-8B5CF6?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10">
    <img src="https://img.shields.io/badge/architecture-x64-8B5CF6?style=flat-square" alt="x64">
    <img src="https://img.shields.io/badge/license-MIT-8B5CF6?style=flat-square" alt="MIT License">
  </p>

  <p>
    <a href="#features">Features</a> ·
    <a href="#installation">Installation</a> ·
    <a href="#building-from-source">Build</a> ·
    <a href="#plugins">Plugins</a> ·
    <a href="#project-structure">Structure</a>
  </p>
</div>

---

## Overview

**Kyro Island** brings a flexible desktop island to Windows. It puts glanceable information and quick interactions in one place, while keeping the experience customizable and extensible.

The project is built with **.NET 10**, **WPF** and **WebView2**, and includes a dedicated plugin SDK for community extensions.

## Features

| Area | What it offers |
| --- | --- |
| **Media** | Controls and information for the active media session |
| **Widgets** | Quick access to useful desktop information |
| **Weather & time** | At-a-glance weather and clock information |
| **Customization** | Themes and a configurable island experience |
| **Command bar** | Search and run plugin commands with `Alt + Space` |
| **Plugin system** | Extend the island with commands, events and notifications |

> The exact set of available widgets and integrations may evolve as the project develops.

## Preview

<div align="center">
  <img src="assets/kyro-architecture.svg" alt="Kyro Island component overview" width="100%">
  <sub>High-level overview of the application and its plugin extension point.</sub>
</div>

## Installation

### Requirements

- Windows 10 (build 19041) or later.
- **WebView2 Runtime**.
- For building from source: **.NET 10 SDK**.

### Build a release

1. Clone the repository:

   ```powershell
   git clone https://github.com/Pre11yhacker/kyro-island.git
   cd kyro-island
   ```

2. Run the release script:

   ```powershell
   .\build-release.bat
   ```

   Or publish manually:

   ```powershell
   dotnet publish .\src\KyroIsland\DynamicIsland.csproj `
     -c Release `
     -r win-x64 `
     --self-contained true `
     -p:PublishTrimmed=false `
     -o .\dist
   ```

3. Launch the published application from `dist`.

Keep the files generated in `dist` together. The publish command is self-contained, but the **WebView2 Runtime** is still required on the target machine.

## Building from source

The main application project is:

```text
src/
└── KyroIsland/
    └── DynamicIsland.csproj
```

Restore and build:

```powershell
dotnet restore .\src\KyroIsland\DynamicIsland.csproj
dotnet build .\src\KyroIsland\DynamicIsland.csproj -c Release
```

The project targets `net10.0-windows10.0.19041.0` and x64. NuGet dependencies are restored from the package sources configured for the project.

## Plugins

Kyro Island includes a plugin SDK that lets developers add commands and respond to application events.

### What plugins can do

- Register searchable commands in the `Alt + Space` command bar.
- Observe changes to the active media session.
- Receive periodic clock ticks.
- Display notifications in the island.
- Open HTTP(S) links.

### Create your first plugin

1. Open **Settings → Plugins → Create example** in Kyro Island.
2. The app creates a starter project in:

   ```text
   %LOCALAPPDATA%\Kyro Island\Plugins\HelloPlugin
   ```

3. Install the .NET 10 SDK if needed.
4. Run `build-plugin.bat` inside the generated plugin folder.
5. Return to Kyro Island and press **Reload**.

The plugin's command will become searchable in the command bar.

### Plugin API

Plugins implement `IIslandPlugin` and register functionality through `IIslandPluginContext`.

```csharp
using KyroIsland.PluginSdk;

public sealed class HelloPlugin : IIslandPlugin
{
    private IIslandPluginContext? _island;

    public void Start(IIslandPluginContext island)
    {
        _island = island;

        island.RegisterCommand(new PluginCommand(
            "hello",
            "Say hello",
            "Example community command",
            "★",
            ["hello", "example"],
            _ =>
            {
                island.ShowNotification(
                    "Hello",
                    "The plugin ran from Kyro Island."
                );

                return Task.CompletedTask;
            }
        ));
    }

    public void Stop()
    {
        _island = null;
    }
}
```

For the complete manifest format, lifecycle guidance and API example, see **[PluginDevelopment.md](PluginDevelopment.md)**.

> **Security note:** Plugins run as normal .NET code under the current Windows user account and are not sandboxed. Install plugins only from sources you trust.

## Project structure

```text
kyro-island/
├── src/
│   ├── KyroIsland/           # Main Windows application
│   └── KyroIsland.PluginSdk/ # Public plugin SDK
├── assets/
│   ├── kyro-banner.svg       # README banner
│   └── kyro-architecture.svg # Architecture illustration
├── PluginDevelopment.md      # Plugin documentation
├── build-release.bat         # Release build helper
├── LICENSE
└── NOTICE.md
```

## Technology

| Technology | Purpose |
| --- | --- |
| C# / .NET 10 | Application runtime |
| WPF | Windows desktop UI |
| WebView2 | Embedded web-based UI components |
| Windows Forms | Tray icon and selected system integrations |
| NAudio | Audio and media-related integration |
| ScreenRecorderLib | Screen capture functionality |
| ZXing.Net | Barcode / QR-related functionality |
| Plugin SDK | Third-party extensions |

## Contributing

Issues, ideas and pull requests are welcome.

1. Fork the repository.
2. Create a feature branch.
3. Keep changes focused and include relevant testing.
4. Open a pull request with a clear description.

For plugin contributions, start with [PluginDevelopment.md](PluginDevelopment.md).

## License & attribution

Kyro Island is distributed under the **MIT License**. See [LICENSE](LICENSE) for the license text and [NOTICE.md](NOTICE.md) for attribution regarding portions derived from the original Atoll project.

---

<div align="center">
  <sub>Built for a calmer, more useful Windows desktop.</sub><br>
  <a href="https://github.com/Pre11yhacker/kyro-island">Kyro Island</a> ·
  <a href="https://github.com/Pre11yhacker/kyro-island/issues">Report an issue</a>
</div>
