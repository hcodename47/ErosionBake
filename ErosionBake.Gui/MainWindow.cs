using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ErosionBake.Gui;

internal sealed class MainWindow : Window
{
    internal readonly Dictionary<string, TextBox> Editors = new();
    private readonly TextBox input = new(), output = new(), ridge = new(), threads = new() { Text = "-1", Width = 80 };
    private readonly CheckBox smoothGradients = new()
    {
        Content = "Smooth gradients before erosion",
        ToolTip = "Softens small height steps from banding while limiting smoothing across sharp edges.",
        Margin = new(0, 8, 0, 4)
    };
    private readonly CheckBox floatOutput = new() { Content = "32-bit float TIFF (preserve heights outside 0–1)", Margin = new(0, 8, 0, 4) };
    private readonly CheckBox ridgeEnabled = new() { Content = "Also save a ridge map", Margin = new(0, 8, 0, 4) };
    private readonly StackPanel form = new();
    private readonly TextBlock status = new() { Text = "Choose an input heightmap and an output file to begin.", TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progress = new() { Height = 5, Margin = new(0, 10, 0, 10), Visibility = Visibility.Collapsed };
    private bool busy;
    internal readonly Slider SmoothingRadius = new() { Minimum = 0, Maximum = 128, Value = 8, TickFrequency = 1, IsSnapToTickEnabled = true };
    internal readonly Slider EdgeProtection = new() { Minimum = 0, Maximum = 100, Value = 100 * (1 - Math.Log2(4) / 6), TickFrequency = 1 };
    private const string OutputFilter = "16-bit PNG (*.png)|*.png|TIFF (*.tif;*.tiff)|*.tif;*.tiff";

    // Metadata controls presentation only. Settings remains the source of truth for values and validation.
    private static readonly Dictionary<string, string> Hints = new()
    {
        ["Strength"] = "Erosion amount. 0 applies only the optional gradient smoothing; range 0–100.",
        ["Scale"] = "Feature width and depth; range 0.0001–100.",
        ["HeightScale"] = "Vertical terrain extent relative to the shorter image side; at least 0.000001.",
        ["Octaves"] = "Layers of finer gullies, 0–12. More layers take longer.",
        ["GullyWeight"] = "Peak/valley sharpening versus gully carving; 0–1.",
        ["Detail"] = "Extends fine details onto gentler slopes; must be positive.",
        ["RidgeRounding"] = "Rounding near ridges; 0–100.",
        ["CreaseRounding"] = "Rounding near creases; 0–100.",
        ["HeightOffset"] = "Height bias: -1 only lowers, +1 only raises.",
        ["PreserveExtrema"] = "Blend toward preserving peaks and valleys; 0–1.",
        ["Seed"] = "Repeatable pattern variation; any 32-bit whole number.",
        ["FadeCenter"] = "Painted height at the valley/peak classification midpoint; any finite number.",
        ["FadeRange"] = "Distance from midpoint to full valley/peak classification; at least 0.000001.",
        ["Lacunarity"] = "Frequency multiplier between layers; 1–4.",
        ["Gain"] = "Strength multiplier between layers; 0–1.",
        ["InputRounding"] = "Rounding multiplier for the input slope mask; 0–100.",
        ["OctaveRounding"] = "Rounding multiplier between layers; 0–100.",
        ["InputOnset"] = "Input slope influence on erosion onset; 0–100.",
        ["OctaveOnset"] = "Gully slope influence on each layer's onset; 0–100.",
        ["RidgeInputOnset"] = "Input slope influence on the ridge signal; 0–100.",
        ["RidgeOctaveOnset"] = "Gully slope influence on ridge layers; 0–100.",
        ["AssumedSlope"] = "Slope magnitude used to shape gullies; 0–100.",
        ["AssumedSlopeMix"] = "Blend actual slope toward assumed slope; 0–1.",
        ["CellScale"] = "Noise cell scale; 0.01–100.",
        ["Normalization"] = "Noise normalization blend; 0–1."
    };
    private static readonly string[] ArtistSettings = ["Strength", "Scale", "HeightScale", "Octaves", "GullyWeight", "Detail",
        "RidgeRounding", "CreaseRounding", "HeightOffset", "PreserveExtrema", "Seed", "FadeCenter", "FadeRange"];

    public MainWindow()
    {
        Title = "Erosion Bake";
        Width = 860; Height = 880; MinWidth = 650; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
        var root = new DockPanel { Margin = new Thickness(24), Background = Background };
        Content = root;
        var footer = new StackPanel { Margin = new(0, 16, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var bake = Button("Bake heightmap", async () => await BakeAsync());
        bake.HorizontalAlignment = HorizontalAlignment.Right; bake.FontWeight = FontWeights.SemiBold;
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Button("Preview erosion", async () => await PreviewErosionAsync()));
        actions.Children.Add(bake);
        footer.Children.Add(actions); footer.Children.Add(progress); footer.Children.Add(status);
        root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        form.Children.Add(new TextBlock { Text = "Heightmap erosion baker", FontSize = 27, FontWeight = FontWeights.SemiBold });
        form.Children.Add(new TextBlock { Text = "Choose a painted heightmap, adjust the look, and bake. Your input stays safe.", Margin = new(0, 4, 0, 18), TextWrapping = TextWrapping.Wrap });
        AddPath("Input heightmap", input, BrowseInput);
        form.Children.Add(smoothGradients);
        var smoothingControls = new StackPanel { Margin = new(0, 0, 0, 8), IsEnabled = false };
        AddSlider(smoothingControls, "Smoothing radius", SmoothingRadius, v => $"{v:F0} px",
            "Wider radii blend wider bands and soften more terrain detail. Zero preserves the input.");
        AddSlider(smoothingControls, "Edge protection", EdgeProtection, v => $"{v:F0}%",
            "Higher values preserve smaller height steps. Lower values blend larger bands and intentional terraces.");
        smoothingControls.Children.Add(Button("Preview smoothing", async () => await PreviewSmoothingAsync()));
        form.Children.Add(smoothingControls);
        smoothGradients.Checked += (_, _) => smoothingControls.IsEnabled = true;
        smoothGradients.Unchecked += (_, _) => smoothingControls.IsEnabled = false;
        AddPath("Eroded heightmap", output, () => BrowseOutput(output, floatOutput.IsChecked == true));
        form.Children.Add(floatOutput);
        form.Children.Add(ridgeEnabled);
        AddPath("Ridge map", ridge, () => BrowseOutput(ridge, false));
        ridge.IsEnabled = false;
        ridgeEnabled.Checked += (_, _) => ridge.IsEnabled = true;
        ridgeEnabled.Unchecked += (_, _) => ridge.IsEnabled = false;
        form.Children.Add(new TextBlock { Text = "Output: 16-bit PNG/TIFF by default. Float output requires .tif or .tiff. Existing files require confirmation.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 12) });
        var toolbar = new WrapPanel();
        toolbar.Children.Add(Button("Import JSON…", Import));
        toolbar.Children.Add(Button("Export JSON…", Export));
        toolbar.Children.Add(Button("Reset settings", () => { SetSettings(new()); SmoothingRadius.Value = 8;
            EdgeProtection.Value = 100 * (1 - Math.Log2(4) / 6); smoothGradients.IsChecked = false; status.Text = "Default settings restored."; }));
        form.Children.Add(toolbar);
        form.Children.Add(new TextBlock { Text = "Erosion settings", FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new(0, 14, 0, 8) });
        var main = new StackPanel(); form.Children.Add(main);
        var advanced = new StackPanel();
        foreach (var name in ArtistSettings) AddSetting(main, typeof(Settings).GetProperty(name)!);
        foreach (var property in typeof(Settings).GetProperties().Where(p => !ArtistSettings.Contains(p.Name))) AddSetting(advanced, property);
        form.Children.Add(new Expander { Header = "Advanced filter settings", Content = advanced, Margin = new(0, 14, 0, 12) });
        var workers = new StackPanel { Orientation = Orientation.Horizontal };
        workers.Children.Add(new TextBlock { Text = "CPU workers", Width = 180, VerticalAlignment = VerticalAlignment.Center });
        workers.Children.Add(threads);
        workers.Children.Add(new TextBlock { Text = "  -1 = automatic; otherwise a positive whole number", FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        form.Children.Add(workers);
        form.Children.Add(new TextBlock { Text = "Numbers use a decimal point. JSON presets contain filter settings only; paths and CPU workers stay in this window.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(0, 12, 0, 8) });
        SetSettings(new());
        Closing += (_, e) => { if (busy) { e.Cancel = true; status.Text = "Processing in progress. Please wait until it finishes before closing."; } };
    }

    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new(14, 7, 14, 7), Margin = new(0, 0, 8, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    private void AddPath(string label, TextBox box, Action browse)
    {
        form.Children.Add(new TextBlock { Text = label, Margin = new(0, 6, 0, 4) });
        var row = new DockPanel();
        var button = Button("Browse…", browse); DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button); box.MinWidth = 150; box.Padding = new(5); box.Margin = new(0, 0, 8, 0); row.Children.Add(box);
        form.Children.Add(row);
    }

    private void AddSetting(Panel panel, PropertyInfo property)
    {
        string label = Regex.Replace(property.Name, "([a-z])([A-Z])", "$1 $2");
        var row = new DockPanel { Margin = new(0, 3, 12, 3) };
        row.Children.Add(new TextBlock { Text = label, Width = 180, VerticalAlignment = VerticalAlignment.Center });
        var editor = new TextBox { Width = 110, Padding = new(4), ToolTip = Hints.GetValueOrDefault(property.Name, property.Name) };
        System.Windows.Automation.AutomationProperties.SetName(editor, label);
        Editors.Add(property.Name, editor); row.Children.Add(editor);
        row.Children.Add(new TextBlock { Text = Hints.GetValueOrDefault(property.Name), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(row);
    }

    internal void SetSettings(Settings settings)
    {
        foreach (var property in typeof(Settings).GetProperties())
            Editors[property.Name].Text = Convert.ToString(property.GetValue(settings), CultureInfo.InvariantCulture)!;
    }

    internal Settings ReadSettings()
    {
        var settings = new Settings();
        foreach (var property in typeof(Settings).GetProperties())
        {
            try { property.SetValue(settings, Convert.ChangeType(Editors[property.Name].Text.Trim(), property.PropertyType, CultureInfo.InvariantCulture)); }
            catch (Exception) { throw new ArgumentException($"{property.Name}: enter a valid {(property.PropertyType == typeof(int) ? "whole number" : "number using a decimal point")}."); }
        }
        settings.Validate();
        return settings;
    }

    private void BrowseInput()
    {
        var dialog = new OpenFileDialog { Title = "Choose input heightmap", Filter = "Heightmaps (*.png;*.tif;*.tiff;*.bmp)|*.png;*.tif;*.tiff;*.bmp|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        input.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(output.Text)) output.Text = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, Path.GetFileNameWithoutExtension(dialog.FileName) + "-eroded.png");
        if (string.IsNullOrWhiteSpace(ridge.Text)) ridge.Text = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, Path.GetFileNameWithoutExtension(dialog.FileName) + "-ridges.png");
    }

    private void BrowseOutput(TextBox target, bool floating)
    {
        if (ReferenceEquals(target, ridge)) ridgeEnabled.IsChecked = true;
        var dialog = new SaveFileDialog { Title = "Choose output file", Filter = floating ? "Float TIFF (*.tif)|*.tif" : OutputFilter,
            DefaultExt = floating ? ".tif" : ".png", FileName = Path.GetFileName(target.Text), OverwritePrompt = false };
        if (dialog.ShowDialog(this) == true) target.Text = dialog.FileName;
    }

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = "JSON settings (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { var settings = SettingsFile.Read(dialog.FileName); SetSettings(settings); status.Text = $"Imported {dialog.FileName}"; }
        catch (Exception e) { ShowError(e); }
    }

    private void Export()
    {
        try
        {
            var settings = ReadSettings();
            var dialog = new SaveFileDialog { Filter = "JSON settings (*.json)|*.json", DefaultExt = ".json", FileName = "settings.json" };
            if (dialog.ShowDialog(this) != true) return;
            foreach (var path in new[] { input.Text, output.Text, ridge.Text }.Where(p => !string.IsNullOrWhiteSpace(p)))
                if (string.Equals(Path.GetFullPath(path), dialog.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Settings must be saved separately from input and output images.");
            SettingsFile.Write(dialog.FileName, settings); status.Text = $"Exported {dialog.FileName}";
        }
        catch (Exception e) { ShowError(e); }
    }

    private async Task BakeAsync()
    {
        if (busy) return;
        try
        {
            var settings = ReadSettings();
            var request = BakeRequest.Create(input.Text, output.Text, ridgeEnabled.IsChecked == true ? ridge.Text : null,
                floatOutput.IsChecked == true, threads.Text, smoothGradients.IsChecked == true, ReadSmoothing());
            var existing = new[] { request.Output, request.Ridge }.Where(p => p != null && File.Exists(p)).ToArray();
            if (existing.Length > 0 && MessageBox.Show(this, "Replace these existing files?\n\n" + string.Join("\n", existing), "Replace output files", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            busy = true; form.IsEnabled = false; progress.Visibility = Visibility.Visible; progress.IsIndeterminate = true;
            status.Text = "Baking on CPU… Large images and more octaves take longer.";
            var watch = Stopwatch.StartNew();
            var result = await Task.Run(() => request.Run(settings));
            status.Text = $"Saved {request.Output}\n{result.Width} × {result.Height} in {watch.Elapsed.TotalSeconds:F1}s. Height range {result.Min:G6} to {result.Max:G6}."
                + (request.Ridge != null ? $"\nRidge map: {request.Ridge}" : "")
                + (result.Clipped > 0 ? $"\nClamped {result.Clipped:N0} pixels to 0–1. Choose float TIFF to preserve the full height range." : "");
        }
        catch (Exception e) { ShowError(e); }
        finally { busy = false; form.IsEnabled = true; progress.IsIndeterminate = false; progress.Visibility = Visibility.Collapsed; }
    }

    private void ShowError(Exception e)
    {
        string message = e is AggregateException a ? a.Flatten().InnerExceptions[0].Message : e.Message;
        status.Text = message;
        MessageBox.Show(this, message, "Please check your settings", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    internal GradientSmoothing ReadSmoothing() => new()
    {
        Radius = (int)SmoothingRadius.Value,
        EdgeThreshold = Math.Pow(2, 6 * (1 - EdgeProtection.Value / 100)) / 255
    };

    private static void AddSlider(Panel panel, string label, Slider slider, Func<double, string> format, string hint)
    {
        var row = new DockPanel { Margin = new(0, 4, 8, 4) };
        row.Children.Add(new TextBlock { Text = label, Width = 180, VerticalAlignment = VerticalAlignment.Center });
        var value = new TextBlock { Width = 65, TextAlignment = TextAlignment.Right, Text = format(slider.Value) };
        DockPanel.SetDock(value, Dock.Right); row.Children.Add(value);
        slider.ToolTip = hint;
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, _) => value.Text = format(slider.Value);
        row.Children.Add(slider); panel.Children.Add(row);
        panel.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap });
    }

    private async Task PreviewSmoothingAsync()
    {
        if (busy) return;
        try
        {
            string path = Path.GetFullPath(input.Text.Trim());
            var options = ReadSmoothing();
            double heightScale = ReadSettings().HeightScale;
            busy = true; form.IsEnabled = false;
            progress.Visibility = Visibility.Visible; progress.IsIndeterminate = true;
            status.Text = "Preparing shaded smoothing preview…";
            var previews = await Task.Run(() => SmoothingPreview.Create(path, options, heightScale));
            SmoothingPreview.Show(this, previews.Before, previews.After, options.Radius);
            status.Text = "Preview finished. Adjust the sliders and preview again, or bake the heightmap.";
        }
        catch (Exception e) { ShowError(e); }
        finally { busy = false; form.IsEnabled = true; progress.IsIndeterminate = false; progress.Visibility = Visibility.Collapsed; }
    }

    private async Task PreviewErosionAsync()
    {
        if (busy) return;
        try
        {
            var settings = ReadSettings();
            var options = ReadSmoothing();
            bool smooth = smoothGradients.IsChecked == true;
            int workers = BakeRequest.ParseThreads(threads.Text);
            string path = input.Text.Trim();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new ArgumentException("Choose an existing input heightmap to preview.");
            busy = true; form.IsEnabled = false;
            progress.Visibility = Visibility.Visible; progress.IsIndeterminate = true;
            status.Text = "Preparing erosion preview on CPU at source resolution… Large images and more octaves take longer.";
            var watch = Stopwatch.StartNew();
            var preview = await Task.Run(() => ErosionPreview.Create(path, settings, smooth, options, workers));
            var elapsed = watch.Elapsed.TotalSeconds;
            new ErosionPreviewWindow(preview) { Owner = this }.ShowDialog();
            status.Text = $"Preview finished in {elapsed:F1}s. No files saved. Adjust settings and preview again, or bake the heightmap.";
        }
        catch (Exception e) { ShowError(e); }
        finally { busy = false; form.IsEnabled = true; progress.IsIndeterminate = false; progress.Visibility = Visibility.Collapsed; }
    }
}
