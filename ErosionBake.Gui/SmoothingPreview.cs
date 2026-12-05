using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake.Gui;

internal static class SmoothingPreview
{
    internal static (BitmapSource Before, BitmapSource After) Create(string path, GradientSmoothing options, double heightScale)
    {
        var image = HeightmapIO.Read(path);
        // Smooth at source resolution so radius means the same in preview and bake.
        var smoothed = Filter.Bake(image.Pixels, image.Width, image.Height,
            new Settings { Strength = 0 }, smoothGradients: true, smoothing: options).Heights;
        return (Relief(image.Pixels, image.Width, image.Height, heightScale), Relief(smoothed, image.Width, image.Height, heightScale));
    }

    internal static BitmapSource Relief(float[] values, int width, int height, double heightScale)
    {
        double scale = Math.Min(1, 800.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        var bytes = new byte[w * h * 3];
        for (int py = 0; py < h; py++) for (int px = 0; px < w; px++)
        {
            int x = Math.Min(width - 1, (int)((px + .5) * width / w));
            int y = Math.Min(height - 1, (int)((py + .5) * height / h));
            int x0 = Math.Max(0, x - 1), x1 = Math.Min(width - 1, x + 1);
            int y0 = Math.Max(0, y - 1), y1 = Math.Min(height - 1, y + 1);
            double units = Math.Min(width, height) * heightScale;
            double dx = x0 == x1 ? 0 : ((double)values[y * width + x1] - values[y * width + x0]) * units / (x1 - x0);
            double dy = y0 == y1 ? 0 : ((double)values[y1 * width + x] - values[y0 * width + x]) * units / (y1 - y0);
            double light = (-dx * .75 - dy * .35 + .56) / Math.Sqrt(1 + dx * dx + dy * dy);
            byte v = (byte)Math.Round(Math.Clamp(.12 + .88 * light, 0, 1) * 255);
            int i = (py * w + px) * 3; bytes[i] = bytes[i + 1] = bytes[i + 2] = v;
        }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, bytes, w * 3);
        bitmap.Freeze(); return bitmap;
    }

    internal static void Show(Window owner, BitmapSource before, BitmapSource after, int radius)
    {
        var panel = new Grid { Margin = new Thickness(16) };
        panel.ColumnDefinitions.Add(new ColumnDefinition()); panel.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(string label, BitmapSource bitmap, int column)
        {
            var section = new DockPanel { Margin = new Thickness(6) };
            var title = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(title, Dock.Top); section.Children.Add(title);
            section.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
            Grid.SetColumn(section, column); panel.Children.Add(section);
        }
        Add("Original · shaded relief", before, 0); Add($"Smoothed · {radius} px radius · erosion disabled", after, 1);
        new Window { Owner = owner, Title = "Smoothing preview — identical lighting", Width = 1100, Height = 650,
            MinWidth = 500, MinHeight = 300, Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }
}
