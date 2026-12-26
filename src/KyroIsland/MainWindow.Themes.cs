using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Themes: ready-made looks (island colour, accent, light / dark, glow), built-in animated scenes,
/// and your own photo as the island's background.
/// </summary>
public partial class MainWindow
{
    public sealed record ThemePreset(string Id, string Name, bool Dark, string Island, string Accent, string Aura, string Scene = "");

    private static readonly ThemePreset[] BuiltInThemes =
    [
        // liquid glass: clear frosted glass that bends what's behind it at the edges (like iOS)
        new("liquid", "Жидкое стекло", true, "#0B0B14", "#B9A4FF", "none", "liquid"),
        // what is behind shows through as it is / through strongly frosted glass
        new("clear", "Полупрозрачная", true, "#0B0B14", "#7DD3FC", "none", "clear"),
        new("matte", "Матовая", true, "#0B0B14", "#D1D1D6", "none", "matte"),
        // the seasons: animated scenes inside the island
        new("spring", "Весна", true, "#1B2A22", "#FF7EB6", "none", "spring"),
        new("sakura", "Сакура", true, "#211019", "#F28AB5", "#D9467E", "sakura"),
        new("summer", "Лето", true, "#0D2638", "#FFC94D", "none", "summer"),
        new("autumn", "Осень", true, "#2A1A0F", "#FF8A3D", "none", "autumn"),
        new("winter", "Зима", true, "#0E1626", "#9FD3FF", "none", "winter"),
        new("midnight", "Полночь", true, "#000000", "#30D158", "none"),
        new("graphite", "Графит", true, "#1C1C1E", "#0A84FF", "mono"),
        new("ocean", "Океан", true, "#0F2A44", "#4CB8FF", "ocean"),
        new("forest", "Лес", true, "#10291F", "#34D399", "none"),
        new("sunset", "Закат", true, "#2B1408", "#FF9F0A", "sunset"),
        new("rose", "Роза", true, "#2E0F1C", "#FF5C8A", "sunset"),
        new("lavender", "Лаванда", true, "#1F1433", "#BF5AF2", "aurora"),
        new("neon", "Неон", true, "#07070F", "#00F0FF", "neon"),
        new("snow", "Снег", false, "#000000", "#0A84FF", "none"),
        new("sand", "Песок", false, "#8A6A3B", "#D97706", "none"),
        new("mint", "Мята", false, "#2F7D62", "#10B981", "none"),
        new("sky", "Небо", false, "#2B5C8A", "#3B82F6", "ocean"),
    ];

    private static string PhotoPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "island-photo.jpg");

    // ---------------------------------------------------------------- gallery

    private void BuildThemeGallery()
    {
        ThemeGallery.Children.Clear();
        foreach (var t in BuiltInThemes) ThemeGallery.Children.Add(ThemeCard(t, L.T(t.Name)));
        AddOwnThemeCards();
        PhotoRemoveButton.Visibility = _settings.IslandPhoto ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement ThemeCard(ThemePreset t, string name)
    {
        var island = Theme.Parse(t.Island) ?? Colors.Black;
        var accent = Theme.Parse(t.Accent) ?? Colors.LimeGreen;
        var bg = t.Dark ? island : Blend(island, Colors.White, island == Colors.Black ? 0.95 : 0.8);
        if (t.Scene is "clear" or "matte") bg = Color.FromArgb((byte)(t.Scene == "clear" ? 0x60 : 0xB0), 0x8E, 0x8E, 0x96);
        var pill = new Border
        {
            Width = 46, Height = 14, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(t.Dark ? Color.FromRgb(0, 0, 0) : Blend(island, Colors.White, 0.86)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(t.Dark ? 0.6 : 0),
            Child = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(accent), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(7, 0, 0, 0) },
        };
        bool current = _settings.ThemeId == t.Id;
        FrameworkElement inside = pill;
        if (Array.IndexOf(Views.SeasonView.Kinds, t.Scene) >= 0)
        {
            var scene = new Views.SeasonView { Kind = t.Scene, Width = 92, Height = 54, IsHitTestVisible = false };
            for (int i = 0; i < 40; i++) scene.Step(0.05);   // a moment into the scene, not its empty first frame
            var grid = new Grid { ClipToBounds = true };
            grid.Children.Add(scene);
            grid.Children.Add(pill);
            grid.Clip = new RectangleGeometry(new Rect(0, 0, 92, 54), 12, 12);
            inside = grid;
        }
        var card = new Border
        {
            Width = 96, Height = 58, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(bg), Child = inside,
            BorderThickness = new Thickness(2), BorderBrush = current ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name,
        };
        var stack = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
        stack.Children.Add(card);
        var label = new TextBlock { Text = name, FontSize = 11.5, Margin = new Thickness(2, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 96 };
        stack.Children.Add(label);
        card.MouseLeftButtonUp += (_, _) => ApplyThemePreset(t);
        return stack;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private void ApplyThemePreset(ThemePreset t)
    {
        _settings.ThemeId = t.Id;
        _settings.DarkTheme = t.Dark;
        _settings.IslandColor = t.Island;
        _settings.AccentColor = t.Accent;
        _settings.Aura = t.Aura;
        _settings.Scene = t.Scene;
        if (IsGlassScene(t.Scene)) _settings.Glass = true;   // a glass theme is glass
        _settings.Save();
        ApplyScene();
        ApplyTheme();
        ApplyThemeLocal();
        ApplyGlass();
        SetupAura();
        DarkSwitch.IsChecked = _settings.DarkTheme;
        ColorBox.Text = _settings.IslandColor;
        BuildThemeGallery();
        Kick(4);
        PulseGlow(Theme.Parse(t.Accent) ?? Colors.White);
    }

    // ---------------------------------------------------------------- your own photo

    private void Photo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Фото для острова"),
            Filter = L.T("Изображения") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            // keep our own small copy: the original can move or be deleted
            var src = new BitmapImage();
            src.BeginInit();
            src.CacheOption = BitmapCacheOption.OnLoad;
            src.UriSource = new Uri(dlg.FileName);
            src.DecodePixelWidth = 1400;
            src.EndInit();
            src.Freeze();
            Directory.CreateDirectory(Path.GetDirectoryName(PhotoPath)!);
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var fs = File.Create(PhotoPath)) enc.Save(fs);
            _settings.IslandPhoto = true;
            _settings.Save();
            ApplyPhoto();
            BuildThemeGallery();
            Kick(4);
        }
        catch (Exception ex)
        {
            ShowToast("", L.T("Не получилось открыть фото"), ex.Message);
        }
    }

    private void PhotoRemove_Click(object sender, RoutedEventArgs e)
    {
        _settings.IslandPhoto = false;
        _settings.Save();
        try { File.Delete(PhotoPath); } catch { /* no photo file */ }
        ApplyPhoto();
        BuildThemeGallery();
    }

    /// <summary>Shows (or hides) the photo inside the island, under a tint that keeps the text readable.</summary>
    private void ApplyPhoto()
    {
        BitmapImage? img = null;
        if (_settings.IslandPhoto && File.Exists(PhotoPath))
        {
            try
            {
                img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.UriSource = new Uri(PhotoPath);
                img.EndInit();
                img.Freeze();
            }
            catch { img = null; }
        }
        PhotoImage.Source = img;
        PhotoHost.Visibility = img != null ? Visibility.Visible : Visibility.Collapsed;
        ApplyGlass();
    }

    private bool HasPhoto => PhotoHost.Visibility == Visibility.Visible;
}
