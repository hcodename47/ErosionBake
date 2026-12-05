using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake.Gui;

internal sealed record ErosionPreview(BitmapSource BeforeRelief, BitmapSource AfterRelief,
    BitmapSource BeforeHeight, BitmapSource AfterHeight, int Width, int Height, float Min, float Max, long Clipped,
    bool Smoothed)
{
    internal static ErosionPreview Create(string path, Settings settings, bool smooth, GradientSmoothing options, int threads)
    {
        var image = HeightmapIO.Read(path);
        // Evaluate at source resolution: downsampling before filtering changes slopes and smoothing radius.
        var result = Filter.Bake(image.Pixels, image.Width, image.Height, settings,
            threads: threads, smoothGradients: smooth, smoothing: options);
        return new(SmoothingPreview.Relief(image.Pixels, image.Width, image.Height, settings.HeightScale),
            SmoothingPreview.Relief(result.Heights, image.Width, image.Height, settings.HeightScale),
            Heightmap(image.Pixels, image.Width, image.Height), Heightmap(result.Heights, image.Width, image.Height),
            image.Width, image.Height, result.Heights.Min(), result.Heights.Max(),
            result.Heights.LongCount(v => v < 0 || v > 1), smooth);
    }

    internal static BitmapSource Heightmap(float[] values, int width, int height)
    {
        double scale = Math.Min(1, 800.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        var bytes = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int sx = Math.Min(width - 1, (int)((x + .5) * width / w));
            int sy = Math.Min(height - 1, (int)((y + .5) * height / h));
            bytes[y * w + x] = (byte)Math.Round(Math.Clamp(values[sy * width + sx], 0, 1) * 255);
        }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, bytes, w);
        bitmap.Freeze();
        return bitmap;
    }
}

internal sealed class ErosionPreviewWindow : Window
{
    internal readonly ComboBox ViewMode = new() { Width = 180, HorizontalAlignment = HorizontalAlignment.Left,
        ItemsSource = new[] { "Shaded relief", "Heightmap" }, SelectedIndex = 0 };
    internal readonly Image Before = new() { Stretch = Stretch.Uniform };
    internal readonly Image After = new() { Stretch = Stretch.Uniform };

    internal ErosionPreviewWindow(ErosionPreview preview)
    {
        Title = "Erosion preview";
        Width = 1100; Height = 700; MinWidth = 540; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
        var root = new DockPanel { Margin = new Thickness(20), Background = Background };
        Content = root;
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Erosion preview", FontSize = 24, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock
        {
            Text = $"{preview.Width} × {preview.Height} · current settings at source resolution · no files saved",
            Margin = new Thickness(0, 6, 0, 12), TextWrapping = TextWrapping.Wrap
        });
        System.Windows.Automation.AutomationProperties.SetName(ViewMode, "Preview view");
        header.Children.Add(ViewMode);
        var details = new TextBlock
        {
            Text = $"Result height range: {preview.Min:G6} to {preview.Max:G6}. "
                + (preview.Clipped > 0 ? $"{preview.Clipped:N0} pixels outside 0–1; 16-bit output clamps these. Float TIFF preserves them.\n" : "\n")
                + "Relief uses identical lighting and Height scale. Heightmap displays 0–1 as black–white, clamped without contrast stretching. Display limited to 800 px; fine details may be hidden.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(details, Dock.Bottom); root.Children.Add(details);
        var images = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        images.ColumnDefinitions.Add(new ColumnDefinition()); images.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(string label, Image image, int column)
        {
            var section = new DockPanel { Margin = new Thickness(6) };
            var title = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(title, Dock.Top); section.Children.Add(title);
            section.Children.Add(new Border { Background = Brushes.DarkSlateGray, Child = image });
            Grid.SetColumn(section, column); images.Children.Add(section);
        }
        Add("Original", Before, 0);
        Add(preview.Smoothed ? "After smoothing + erosion" : "After erosion", After, 1);
        root.Children.Add(images);
        void UpdateView()
        {
            Before.Source = ViewMode.SelectedIndex == 0 ? preview.BeforeRelief : preview.BeforeHeight;
            After.Source = ViewMode.SelectedIndex == 0 ? preview.AfterRelief : preview.AfterHeight;
        }
        ViewMode.SelectionChanged += (_, _) => UpdateView();
        UpdateView();
    }
}
