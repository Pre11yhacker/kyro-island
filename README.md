# Kyro Island

Kyro Island is a customizable Windows desktop island for media controls, weather, time, widgets, themes, and plugins. This folder contains the project source code and is prepared as a standalone GitHub repository.

## Build on Windows

1. Install the **.NET 10 SDK** and the **WebView2 Runtime**.
2. Open this folder in a terminal and run `build-release.bat`, or run:

   ```powershell
   dotnet publish .\src\KyroIsland\DynamicIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o .\dist
   ```

3. The app is published to `dist`. Keep the files in that folder together.

NuGet packages are restored from the package sources declared by the project during the first build. No files are fetched from the original Dynamic Island author's GitHub repository at runtime.

## Plugins

The plugin SDK is in `src/KyroIsland.PluginSdk`. See [PluginDevelopment.md](PluginDevelopment.md) for the plugin API and examples.

## Source

This repository contains the complete Kyro Island source. Clone it with Git or GitHub Desktop. Build instructions are in the section above, and plugin API details are in [PluginDevelopment.md](PluginDevelopment.md).

## License

See [LICENSE](LICENSE) and [NOTICE.md](NOTICE.md) for licensing and attribution details.

