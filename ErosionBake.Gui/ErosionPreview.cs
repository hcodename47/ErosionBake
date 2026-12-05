using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake.Gui;

internal sealed record ErosionPreview(BitmapSource BeforeRelief, BitmapSource AfterRelief,
    BitmapSource BeforeHeight, BitmapSource AfterHeight, int Width, int Height, float Min, float Max, long Clipped,
    bool Smoothed)
{
    internal static ErosionPreview Create(string path, Settings settings, bool smooth, GradientSmoothing options, int threads,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = HeightmapIO.Read(path);
        // Evaluate at source resolution: downsampling before filtering changes slopes and smoothing radius.
        var result = Filter.Bake(image.Pixels, image.Width, image.Height, settings,
            threads: threads, smoothGradients: smooth, smoothing: options, cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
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

internal sealed class ErosionPreviewPane : DockPanel
{
    internal readonly ComboBox ViewMode = new() { Width = 180, HorizontalAlignment = HorizontalAlignment.Left,
        ItemsSource = new[] { "Shaded relief", "Heightmap" }, SelectedIndex = 0 };
    internal readonly Image Before = new() { Stretch = Stretch.Uniform };
    internal readonly Image After = new() { Stretch = Stretch.Uniform };

    private ErosionPreview? preview;
    internal ErosionPreview? Current => preview;
    internal string Status => summary.Text;
    private readonly TextBlock summary = new() { Text = "Choose an input heightmap to see the preview.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 10) };
    internal readonly TextBlock Details = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) };
    private readonly TextBlock afterTitle = new() { Text = "After erosion", Margin = new(0, 0, 0, 8) };

    internal ErosionPreviewPane()
    {
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top); Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Erosion preview", FontSize = 18, FontWeight = FontWeights.SemiBold });
        header.Children.Add(summary);
        System.Windows.Automation.AutomationProperties.SetName(ViewMode, "Preview view");
        header.Children.Add(ViewMode);
        DockPanel.SetDock(Details, Dock.Bottom); Children.Add(Details);
        var images = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        images.ColumnDefinitions.Add(new ColumnDefinition()); images.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(TextBlock title, Image image, int column)
        {
            var section = new DockPanel { Margin = new Thickness(6) };
            DockPanel.SetDock(title, Dock.Top); section.Children.Add(title);
            section.Children.Add(new Border { Background = Brushes.DarkSlateGray, Child = image });
            Grid.SetColumn(section, column); images.Children.Add(section);
        }
        Add(new TextBlock { Text = "Original", Margin = new(0, 0, 0, 8) }, Before, 0);
        Add(afterTitle, After, 1);
        Children.Add(images);
        ViewMode.SelectionChanged += (_, _) => UpdateView();
        UpdateView();
    }

    internal void SetPreview(ErosionPreview value)
    {
        preview = value;
        summary.Text = $"{value.Width} × {value.Height} · source resolution · no files saved";
        afterTitle.Text = value.Smoothed ? "After smoothing + erosion" : "After erosion";
        Details.Text = $"Height range: {value.Min:G6} to {value.Max:G6}. "
            + (value.Clipped > 0 ? $"{value.Clipped:N0} pixels outside 0–1; use float TIFF to preserve them.\n" : "\n")
            + "Identical relief lighting. Heightmap: 0–1 = black–white. Display limited to 800 px; fine details may be hidden.";
        UpdateView();
    }

    internal void SetStatus(string text, bool clear = false)
    {
        summary.Text = text;
        if (clear) { preview = null; Details.Text = ""; UpdateView(); }
    }

    private void UpdateView()
    {
        Before.Source = ViewMode.SelectedIndex == 0 ? preview?.BeforeRelief : preview?.BeforeHeight;
        After.Source = ViewMode.SelectedIndex == 0 ? preview?.AfterRelief : preview?.AfterHeight;
    }
}
