using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;
using KyroIsland.PluginSdk;

namespace DynamicIsland;

/// <summary>Community plugins: install, enable, reload, and surface plugin commands in the island.</summary>
public partial class MainWindow
{
    private IslandPlugins? _plugins;

    private IslandPlugins Plugins => _plugins ??= new IslandPlugins(PluginNotify, PluginOpenUrl, GetPluginMedia);

    private void InitPlugins()
    {
        _plugins = new IslandPlugins(PluginNotify, PluginOpenUrl, GetPluginMedia);
        _plugins.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshPluginList();
            if (_mode == Mode.Command) RenderCommands();
        });
        _ = LoadPluginsAsync();
    }

    private async Task LoadPluginsAsync()
    {
        try { await Plugins.ReloadAsync(); }
        catch (Exception ex) { Log.Write("plugins: initial load failed: " + ex); }
    }

    private IslandMediaState? GetPluginMedia()
    {
        var m = _media.Current;
        return m == null ? null : new IslandMediaState(m.Title, m.Artist, m.AppId, m.IsPlaying, m.CurrentPosition, m.Duration);
    }

    private void PluginNotify(string title, string? message)
        => Dispatcher.BeginInvoke(() => ShowToast("", title, message));

    private static bool PluginOpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return true; }
        catch (Exception ex) { Log.Write("plugin open URL: " + ex.Message); return false; }
    }

    private void RefreshPluginList()
    {
        if (PluginList == null || _plugins == null) return;
        PluginList.Children.Clear();
        var items = _plugins.Items;
        if (items.Count == 0)
        {
            PluginList.Children.Add(new TextBlock
            {
                Text = L.T("Плагины пока не установлены. Создайте пример или добавьте плагин в папку Kyro Island\\Plugins."),
                TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Muted"), Margin = new Thickness(0, 4, 0, 8),
            });
            return;
        }

        foreach (var item in items)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = item.Name, FontSize = 13, FontWeight = FontWeights.SemiBold });
            var state = item.Error != null ? L.F("Ошибка: {0}", item.Error) : item.Loaded ? L.F("Включён · версия {0}", item.Version) : L.T("Выключен");
            body.Children.Add(new TextBlock { Text = state, Style = (Style)FindResource("Muted"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var toggle = new Button
            {
                Style = (Style)FindResource("GhostPill"), Padding = new Thickness(10, 5, 10, 5),
                Content = item.Enabled ? L.T("Выключить") : L.T("Включить"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            toggle.Click += async (_, _) =>
            {
                try { await Plugins.SetEnabledAsync(item.Id, !item.Enabled); }
                catch (Exception ex) { ShowToast("", L.T("Плагин не изменён"), ex.Message); }
            };
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(body);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            var border = new Border { Style = (Style)FindResource("Tile"), Padding = new Thickness(10), Child = row };
            PluginList.Children.Add(border);
        }
    }

    private void PluginFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Plugins.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Plugins.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast("", L.T("Папка плагинов не открылась"), ex.Message); }
    }

    private async void PluginReload_Click(object sender, RoutedEventArgs e)
    {
        try { await Plugins.ReloadAsync(); ShowToast("", L.T("Плагины обновлены"), L.F("Найдено: {0}", Plugins.Items.Count)); }
        catch (Exception ex) { ShowToast("", L.T("Плагины не загрузились"), ex.Message); }
    }

    private async void PluginTemplate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.Combine(Plugins.Folder, "HelloPlugin");
            Directory.CreateDirectory(folder);
            var sdkPath = typeof(IIslandPlugin).Assembly.Location;
            if (string.IsNullOrWhiteSpace(sdkPath) || !File.Exists(sdkPath)) throw new FileNotFoundException("Plugin SDK assembly is not available beside this app.");
            File.Copy(sdkPath, Path.Combine(folder, "KyroIsland.PluginSdk.dll"), overwrite: true);
            await File.WriteAllTextAsync(Path.Combine(folder, "plugin.json"), JsonSerializer.Serialize(new
            {
                id = "sample.hello",
                name = "Привет от плагина",
                version = "1.0.0",
                entryAssembly = "HelloPlugin.dll",
                entryType = "HelloPlugin.HelloPlugin",
                enabled = true,
            }, new JsonSerializerOptions { WriteIndented = true }));
            await File.WriteAllTextAsync(Path.Combine(folder, "HelloPlugin.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <OutputPath>..\</OutputPath>
                    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
                  </PropertyGroup>
                  <ItemGroup><Reference Include="KyroIsland.PluginSdk"><HintPath>..\KyroIsland.PluginSdk.dll</HintPath></Reference></ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(folder, "HelloPlugin.cs"), """
                using KyroIsland.PluginSdk;

                namespace HelloPlugin;

                public sealed class HelloPlugin : IIslandPlugin
                {
                    public void Start(IIslandPluginContext island)
                    {
                        island.RegisterCommand(new PluginCommand(
                            Id: "hello",
                            Title: "Привет от плагина",
                            Description: "Пример команды сообщества для Kyro Island",
                            Glyph: "★",
                            Keywords: ["привет", "hello", "плагин"],
                            Execute: _ =>
                            {
                                island.ShowNotification("Мой первый плагин", "Команда плагина работает в Kyro Island.");
                                return Task.CompletedTask;
                            }));
                    }

                    public void Stop() { }
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(folder, "build-plugin.bat"), "@echo off\r\nsetlocal\r\ncd /d %~dp0\r\ndotnet build HelloPlugin.csproj -c Release\r\nif errorlevel 1 pause\r\nendlocal\r\n");
            await Plugins.ReloadAsync();
            ShowToast("", L.T("Шаблон плагина создан"), L.T("Открой папку, собери проект и перезагрузи плагины."), () => PluginFolder_Click(this, new RoutedEventArgs()), ms: 5000);
        }
        catch (Exception ex) { ShowToast("", L.T("Шаблон не создан"), ex.Message); }
    }
}
