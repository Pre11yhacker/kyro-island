using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using KyroIsland.PluginSdk;

namespace DynamicIsland.Services;

public sealed record IslandPluginInfo(string Id, string Name, string Version, string Folder, bool Enabled, bool Loaded, string? Error);

/// <summary>Loads user-installed plugin assemblies and exposes their commands to the island.</summary>
public sealed class IslandPlugins
{
    private readonly object _gate = new();
    private readonly List<LoadedPlugin> _loaded = [];
    private readonly List<IslandPluginInfo> _items = [];
    private readonly Dictionary<string, (string PluginId, PluginCommand Command)> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string, string?> _notify;
    private readonly Func<string, bool> _openUrl;
    private readonly Func<IslandMediaState?> _currentMedia;
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kyro Island", "Plugins");

    public IslandPlugins(Action<string, string?> notify, Func<string, bool> openUrl, Func<IslandMediaState?> currentMedia)
    {
        _notify = notify;
        _openUrl = openUrl;
        _currentMedia = currentMedia;
    }

    public event Action? Changed;
    public string Folder => _root;
    public IReadOnlyList<IslandPluginInfo> Items { get { lock (_gate) return _items.ToArray(); } }
    public IReadOnlyList<PluginCommand> Commands { get { lock (_gate) return _commands.Values.Select(x => x.Command).ToArray(); } }
    public Task ShutdownAsync() => StopAllAsync();

    public async Task ReloadAsync()
    {
        await StopAllAsync();
        Directory.CreateDirectory(_root);
        var items = new List<IslandPluginInfo>();
        foreach (var folder in Directory.EnumerateDirectories(_root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(folder, "plugin.json");
            if (!File.Exists(manifestPath)) continue;
            PluginManifest? manifest;
            try { manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), ManifestJson); }
            catch (Exception ex)
            {
                items.Add(new IslandPluginInfo(Path.GetFileName(folder), Path.GetFileName(folder), "", folder, false, false, ex.Message));
                continue;
            }
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Name) || string.IsNullOrWhiteSpace(manifest.EntryAssembly))
            {
                items.Add(new IslandPluginInfo(Path.GetFileName(folder), Path.GetFileName(folder), "", folder, false, false, "plugin.json is missing id, name, or entryAssembly"));
                continue;
            }

            var assemblyPath = Path.GetFullPath(Path.Combine(folder, manifest.EntryAssembly));
            var fullFolder = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            if (!assemblyPath.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase) || !File.Exists(assemblyPath))
            {
                items.Add(new IslandPluginInfo(manifest.Id, manifest.Name, manifest.Version ?? "", folder, manifest.Enabled, false, "Plugin assembly is missing or outside its folder"));
                continue;
            }
            if (!manifest.Enabled)
            {
                items.Add(new IslandPluginInfo(manifest.Id, manifest.Name, manifest.Version ?? "", folder, false, false, null));
                continue;
            }

            PluginLoadContext? pluginContext = null;
            PluginContext? api = null;
            IIslandPlugin? instance = null;
            try
            {
                pluginContext = new PluginLoadContext(assemblyPath);
                var assembly = pluginContext.LoadFromAssemblyPath(assemblyPath);
                var candidates = assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IIslandPlugin).IsAssignableFrom(t)).ToArray();
                var entry = string.IsNullOrWhiteSpace(manifest.EntryType)
                    ? candidates.SingleOrDefault()
                    : candidates.SingleOrDefault(t => string.Equals(t.FullName, manifest.EntryType, StringComparison.Ordinal));
                if (entry == null) throw new InvalidDataException(candidates.Length == 0 ? "No IIslandPlugin implementation was found" : "Set entryType to one plugin class in plugin.json");
                if (Activator.CreateInstance(entry) is not IIslandPlugin plugin) throw new InvalidDataException("Plugin entry type needs a public parameterless constructor");
                instance = plugin;
                api = new PluginContext(manifest.Id, _notify, _openUrl, _currentMedia, RegisterCommand);
                await Task.Run(() => plugin.Start(api));
                lock (_gate) _loaded.Add(new LoadedPlugin(manifest.Id, plugin, api, pluginContext!));
                items.Add(new IslandPluginInfo(manifest.Id, manifest.Name, manifest.Version ?? "", folder, true, true, null));
            }
            catch (Exception ex)
            {
                api?.Clear();
                lock (_gate)
                    foreach (var id in _commands.Where(x => x.Value.PluginId == manifest.Id).Select(x => x.Key).ToArray()) _commands.Remove(id);
                if (instance != null)
                {
                    try { await Task.Run(instance.Stop); } catch { }
                }
                pluginContext?.Unload();
                Log.Write($"plugin '{manifest.Id}' load failed: {ex}");
                items.Add(new IslandPluginInfo(manifest.Id, manifest.Name, manifest.Version ?? "", folder, true, false, ex.GetBaseException().Message));
            }
        }
        lock (_gate)
        {
            _items.Clear();
            _items.AddRange(items);
        }
        Changed?.Invoke();
    }

    public async Task ExecuteAsync(string commandId)
    {
        PluginCommand? command;
        string pluginId;
        lock (_gate)
        {
            if (!_commands.TryGetValue(commandId, out var item)) return;
            command = item.Command;
            pluginId = item.PluginId;
        }
        try { await Task.Run(async () => await command.Execute(CancellationToken.None)); }
        catch (Exception ex)
        {
            Log.Write($"plugin '{pluginId}' command '{commandId}' failed: {ex}");
            _notify("Plugin error", ex.GetBaseException().Message);
        }
    }

    public void PublishMedia(IslandMediaState? media)
    {
        LoadedPlugin[] loaded;
        lock (_gate) loaded = _loaded.ToArray();
        foreach (var plugin in loaded) _ = Task.Run(() => plugin.Context.RaiseMediaChanged(media));
    }

    public void PublishTick(DateTimeOffset now)
    {
        LoadedPlugin[] loaded;
        lock (_gate) loaded = _loaded.ToArray();
        foreach (var plugin in loaded) _ = Task.Run(() => plugin.Context.RaiseTick(now));
    }

    public async Task SetEnabledAsync(string pluginId, bool enabled)
    {
        IslandPluginInfo? info;
        lock (_gate) info = _items.FirstOrDefault(x => x.Id == pluginId);
        if (info == null) return;
        var path = Path.Combine(info.Folder, "plugin.json");
        var manifest = JsonSerializer.Deserialize<PluginManifest>(await File.ReadAllTextAsync(path), ManifestJson);
        if (manifest == null) return;
        manifest.Enabled = enabled;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(manifest, ManifestJson));
        await ReloadAsync();
    }

    private void RegisterCommand(string pluginId, PluginCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.Id) || command.Id.Length > 80 || string.IsNullOrWhiteSpace(command.Title) || command.Execute == null)
            throw new ArgumentException("A plugin command needs an id, title, and action.");
        var id = pluginId + ":" + command.Id;
        lock (_gate)
        {
            if (_commands.ContainsKey(id)) throw new InvalidOperationException($"Plugin command already exists: {id}");
            _commands[id] = (pluginId, command with { Id = id });
        }
        Changed?.Invoke();
    }

    private async Task StopAllAsync()
    {
        LoadedPlugin[] loaded;
        lock (_gate)
        {
            loaded = _loaded.ToArray();
            _loaded.Clear();
            _commands.Clear();
        }
        foreach (var p in loaded)
        {
            try { await Task.Run(p.Plugin.Stop); }
            catch (Exception ex) { Log.Write($"plugin '{p.Id}' stop failed: {ex}"); }
            p.Context.Clear();
            p.Plugin = null!;
            p.LoadContext.Unload();
        }
    }

    private sealed class PluginManifest
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public string EntryAssembly { get; set; } = "";
        public string? EntryType { get; set; }
        public bool Enabled { get; set; } = true;
    }

    private static readonly JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private sealed class LoadedPlugin(string id, IIslandPlugin plugin, PluginContext context, PluginLoadContext loadContext)
    {
        public string Id { get; } = id;
        public IIslandPlugin Plugin { get; set; } = plugin;
        public PluginContext Context { get; } = context;
        public PluginLoadContext LoadContext { get; } = loadContext;
    }

    private sealed class PluginContext(string pluginId, Action<string, string?> notify, Func<string, bool> openUrl,
        Func<IslandMediaState?> currentMedia, Action<string, PluginCommand> register) : IIslandPluginContext
    {
        private int _cleared;
        private int _tickBusy;
        public string AppVersion { get; } = typeof(IslandPlugins).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        public IslandMediaState? CurrentMedia => Volatile.Read(ref _cleared) == 0 ? currentMedia() : null;
        public event EventHandler<IslandMediaChangedEventArgs>? MediaChanged;
        public event EventHandler<IslandTickEventArgs>? Tick;
        public void RegisterCommand(PluginCommand command) { if (Volatile.Read(ref _cleared) == 0) register(pluginId, command); }
        public void ShowNotification(string title, string? message = null) { if (Volatile.Read(ref _cleared) == 0) notify(title, message); }
        public bool OpenUrl(string url) => Volatile.Read(ref _cleared) == 0 && openUrl(url);
        public void RaiseMediaChanged(IslandMediaState? media)
        {
            if (Volatile.Read(ref _cleared) != 0) return;
            try { MediaChanged?.Invoke(this, new IslandMediaChangedEventArgs(media)); }
            catch (Exception ex) { Log.Write($"plugin '{pluginId}' media handler failed: {ex}"); }
        }
        public void RaiseTick(DateTimeOffset now)
        {
            if (Volatile.Read(ref _cleared) != 0 || Interlocked.Exchange(ref _tickBusy, 1) != 0) return;
            try { Tick?.Invoke(this, new IslandTickEventArgs(now)); }
            catch (Exception ex) { Log.Write($"plugin '{pluginId}' tick handler failed: {ex}"); }
            finally { Interlocked.Exchange(ref _tickBusy, 0); }
        }
        public void Clear() { Interlocked.Exchange(ref _cleared, 1); MediaChanged = null; Tick = null; }
    }

    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;
        public PluginLoadContext(string assemblyPath) : base(Path.GetFileNameWithoutExtension(assemblyPath), isCollectible: true) => _resolver = new AssemblyDependencyResolver(assemblyPath);
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == typeof(IIslandPlugin).Assembly.GetName().Name) return typeof(IIslandPlugin).Assembly;
            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            if (path == null) return null;
            return LoadFromAssemblyPath(path);
        }
        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path == null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
        }
    }
}
