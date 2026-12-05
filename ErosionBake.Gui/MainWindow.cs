using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ErosionBake.Gui;

internal sealed class MainWindow : Window
{
    internal readonly Dictionary<string, TextBox> Editors = new();
    internal readonly Dictionary<string, Slider> SettingSliders = new();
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
    internal readonly ErosionPreviewPane Preview = new();
    internal TextBox InputEditor => input;
    internal CheckBox AutoPreview => autoPreview;
    private readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private CancellationTokenSource? previewCancellation;
    private Task previewTask = Task.CompletedTask;
    private bool previewRunning, closed, forceRefresh;
    private long previewVersion;
    private readonly CheckBox autoPreview = new() { Content = "Auto update", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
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

    // Useful dragging ranges, independent of the wider limits accepted by Settings and JSON presets.
    private static readonly Dictionary<string, (double Min, double Max, double Step)> SliderRanges = new()
    {
        ["Strength"] = (0, 1, .005),
        ["Scale"] = (.005, 1, .005),
        ["HeightScale"] = (.01, 2, .01),
        ["Octaves"] = (0, 12, 1),
        ["GullyWeight"] = (0, 1, .01),
        ["Detail"] = (.1, 4, .05),
        ["RidgeRounding"] = (0, 1, .01),
        ["CreaseRounding"] = (0, 1, .01),
        ["HeightOffset"] = (-1, 1, .01),
        ["PreserveExtrema"] = (0, 1, .01),
        ["Seed"] = (0, 10000, 1),
        ["FadeCenter"] = (0, 1, .01),
        ["FadeRange"] = (.01, 1, .01),
        ["Lacunarity"] = (1, 4, .05),
        ["Gain"] = (0, 1, .01),
        ["InputRounding"] = (0, 2, .01),
        ["OctaveRounding"] = (0, 4, .05),
        ["InputOnset"] = (0, 5, .05),
        ["OctaveOnset"] = (0, 5, .05),
        ["RidgeInputOnset"] = (0, 5, .05),
        ["RidgeOctaveOnset"] = (0, 5, .05),
        ["AssumedSlope"] = (0, 3, .01),
        ["AssumedSlopeMix"] = (0, 1, .01),
        ["CellScale"] = (.05, 3, .01),
        ["Normalization"] = (0, 1, .01)
    };

    public MainWindow()
    {
        Title = "Erosion Bake";
        Width = 1280; Height = 820; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
        Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
        var root = new DockPanel { Margin = new Thickness(12), Background = Background };
        Content = root;
        var footer = new DockPanel { Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var bake = Button("Bake heightmap", async () => await BakeAsync());
        bake.HorizontalAlignment = HorizontalAlignment.Right; bake.FontWeight = FontWeights.SemiBold;
        DockPanel.SetDock(bake, Dock.Right); footer.Children.Add(bake);
        var feedback = new StackPanel(); feedback.Children.Add(progress); feedback.Children.Add(status); footer.Children.Add(feedback);
        var heading = new TextBlock { Text = "Heightmap erosion baker", FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380), MinWidth = 300 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });
        root.Children.Add(layout);
        layout.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.LightGray };
        Grid.SetColumn(splitter, 1); layout.Children.Add(splitter);
        var previewArea = new DockPanel { Margin = new(8, 0, 0, 0) };
        Grid.SetColumn(previewArea, 2); layout.Children.Add(previewArea);
        var previewTools = new WrapPanel { Margin = new(0, 0, 0, 10) };
        previewTools.Children.Add(autoPreview);
        previewTools.Children.Add(Button("Refresh", () => { QueuePreview(); forceRefresh = true; previewTimer.Stop(); StartPreview(); }));
        DockPanel.SetDock(previewTools, Dock.Top); previewArea.Children.Add(previewTools);
        previewArea.Children.Add(Preview);
        var files = Section("Files", true);
        AddPath(files, "Input heightmap", input, BrowseInput);
        AddPath(files, "Eroded heightmap", output, () => BrowseOutput(output, floatOutput.IsChecked == true));
        files.Children.Add(floatOutput);
        files.Children.Add(ridgeEnabled);
        AddPath(files, "Ridge map", ridge, () => BrowseOutput(ridge, false));
        ridge.IsEnabled = false;
        ridgeEnabled.Checked += (_, _) => ridge.IsEnabled = true;
        ridgeEnabled.Unchecked += (_, _) => ridge.IsEnabled = false;
        var toolbar = new WrapPanel { Margin = new(0, 8, 0, 4) };
        toolbar.Children.Add(Button("Import JSON…", Import));
        toolbar.Children.Add(Button("Export JSON…", Export));
        toolbar.Children.Add(Button("Reset", () => { SetSettings(new()); SmoothingRadius.Value = 8;
            EdgeProtection.Value = 100 * (1 - Math.Log2(4) / 6); smoothGradients.IsChecked = false; status.Text = "Default settings restored."; }));
        form.Children.Add(toolbar);
        var main = Section("Erosion settings", true);
        foreach (var name in ArtistSettings) AddSetting(main, typeof(Settings).GetProperty(name)!);
        var smoothingSection = Section("Gradient smoothing", false);
        smoothingSection.Children.Add(smoothGradients);
        var smoothingControls = new StackPanel { Margin = new(0, 0, 0, 8), IsEnabled = false };
        AddSlider(smoothingControls, "Smoothing radius", SmoothingRadius, v => $"{v:F0} px",
            "Wider radii blend wider bands and soften more terrain detail. Zero preserves the input.");
        AddSlider(smoothingControls, "Edge protection", EdgeProtection, v => $"{v:F0}%",
            "Higher values preserve smaller height steps. Lower values blend larger bands and intentional terraces.");
        smoothingSection.Children.Add(smoothingControls);
        smoothGradients.Checked += (_, _) => smoothingControls.IsEnabled = true;
        smoothGradients.Unchecked += (_, _) => smoothingControls.IsEnabled = false;
        var advanced = Section("Advanced filter settings", false);
        foreach (var property in typeof(Settings).GetProperties().Where(p => !ArtistSettings.Contains(p.Name))) AddSetting(advanced, property);
        var performance = Section("CPU workers", false);
        var workers = new StackPanel { Orientation = Orientation.Horizontal };
        workers.Children.Add(threads);
        workers.Children.Add(new TextBlock { Text = "  -1 = automatic", VerticalAlignment = VerticalAlignment.Center });
        performance.Children.Add(workers);
        form.Children.Add(new TextBlock { Text = "Hover for help and slider ranges. Type precise values, including values beyond slider ranges. Numbers use a decimal point.", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 8, 0, 8) });
        SetSettings(new());
        input.TextChanged += (_, _) => QueuePreview(true);
        threads.TextChanged += (_, _) => QueuePreview();
        foreach (var editor in Editors.Values) editor.TextChanged += (_, _) => QueuePreview();
        SmoothingRadius.ValueChanged += (_, _) => QueuePreview();
        EdgeProtection.ValueChanged += (_, _) => QueuePreview();
        smoothGradients.Checked += (_, _) => QueuePreview();
        smoothGradients.Unchecked += (_, _) => QueuePreview();
        autoPreview.Checked += (_, _) => QueuePreview();
        autoPreview.Unchecked += (_, _) => { forceRefresh = false; previewTimer.Stop(); previewVersion++; previewCancellation?.Cancel(); Preview.SetStatus("Auto update paused. Click Refresh to update."); };
        previewTimer.Tick += (_, _) => { previewTimer.Stop(); StartPreview(); };
        Loaded += (_, _) => QueuePreview();
        Closed += (_, _) => { closed = true; previewTimer.Stop(); previewVersion++; previewCancellation?.Cancel(); };
        Closing += (_, e) => { if (busy) { e.Cancel = true; status.Text = "Processing in progress. Please wait until it finishes before closing."; } };
    }

    private StackPanel Section(string title, bool expanded)
    {
        var panel = new StackPanel { Margin = new(4, 6, 8, 8) };
        form.Children.Add(new Expander { Header = title, IsExpanded = expanded, Content = panel,
            FontSize = 12, Margin = new(0, 4, 0, 4), Padding = new(2), HorizontalContentAlignment = HorizontalAlignment.Stretch });
        return panel;
    }

    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new(8, 4, 8, 4), Margin = new(4, 0, 4, 0), FontSize = 12 };
        button.Click += (_, _) => action();
        return button;
    }

    private void AddPath(Panel panel, string label, TextBox box, Action browse)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new(0, 4, 0, 3) });
        var row = new DockPanel();
        var button = Button("Browse…", browse); DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button); box.MinWidth = 80; box.Padding = new(3); box.ToolTip = label; row.Children.Add(box);
        panel.Children.Add(row);
    }

    private void AddSetting(Panel panel, PropertyInfo property)
    {
        string label = Regex.Replace(property.Name, "([a-z])([A-Z])", "$1 $2");
        var (min, max, step) = SliderRanges[property.Name];
        var row = new Grid { Margin = new(0, 3, 4, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(115) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        row.ToolTip = Hints.GetValueOrDefault(property.Name, property.Name)
            + FormattableString.Invariant($"\nSlider: {min} to {max}. Type a value for full precision or a wider range.");
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var editor = new TextBox { Padding = new(3), ToolTip = row.ToolTip };
        System.Windows.Automation.AutomationProperties.SetName(editor, label);
        Editors.Add(property.Name, editor); Grid.SetColumn(editor, 2); row.Children.Add(editor);
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, SmallChange = step,
            LargeChange = step * 10, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center,
            Margin = new(3, 0, 8, 0), ToolTip = row.ToolTip };
        System.Windows.Automation.AutomationProperties.SetName(slider, label + " slider");
        SettingSliders.Add(property.Name, slider); Grid.SetColumn(slider, 1); row.Children.Add(slider);
        bool syncing = false;
        editor.TextChanged += (_, _) =>
        {
            if (syncing) return;
            bool valid = double.TryParse(editor.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value) && (property.PropertyType != typeof(int) || value == Math.Truncate(value));
            slider.IsEnabled = valid;
            if (!valid) return;
            // The thumb can hit an endpoint without rewriting an imported or precisely typed value.
            syncing = true;
            try { slider.Value = Math.Clamp(value, min, max); }
            finally { syncing = false; }
        };
        slider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                double value = Math.Clamp(min + Math.Round((slider.Value - min) / step) * step, min, max);
                editor.Text = value.ToString("0.######", CultureInfo.InvariantCulture);
            }
            finally { syncing = false; }
        };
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
            previewTimer.Stop(); previewVersion++; previewCancellation?.Cancel();
            await previewTask;
            status.Text = "Baking on CPU… Large images and more octaves take longer.";
            var watch = Stopwatch.StartNew();
            var result = await Task.Run(() => request.Run(settings));
            status.Text = $"Saved {request.Output}\n{result.Width} × {result.Height} in {watch.Elapsed.TotalSeconds:F1}s. Height range {result.Min:G6} to {result.Max:G6}."
                + (request.Ridge != null ? $"\nRidge map: {request.Ridge}" : "")
                + (result.Clipped > 0 ? $"\nClamped {result.Clipped:N0} pixels to 0–1. Choose float TIFF to preserve the full height range." : "");
        }
        catch (Exception e) { ShowError(e); }
        finally { busy = false; form.IsEnabled = true; progress.IsIndeterminate = false; progress.Visibility = Visibility.Collapsed; QueuePreview(); }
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
        row.Children.Add(new TextBlock { Text = label, Width = 115, VerticalAlignment = VerticalAlignment.Center });
        var value = new TextBlock { Width = 65, TextAlignment = TextAlignment.Right, Text = format(slider.Value) };
        DockPanel.SetDock(value, Dock.Right); row.Children.Add(value);
        slider.ToolTip = hint;
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, _) => value.Text = format(slider.Value);
        row.Children.Add(slider); panel.Children.Add(row);
    }

    private void QueuePreview(bool clear = false)
    {
        previewVersion++;
        previewCancellation?.Cancel();
        previewTimer.Stop();
        if (closed) return;
        Preview.SetStatus(string.IsNullOrWhiteSpace(input.Text) ? "Choose an input heightmap to see the preview."
            : autoPreview.IsChecked == true ? "Settings changed — waiting to update…" : "Auto update paused. Click Refresh to update.", clear);
        if (!busy && autoPreview.IsChecked == true) previewTimer.Start();
    }

    private void StartPreview()
    {
        if (!previewRunning) previewTask = RefreshPreviewAsync();
    }

    internal async Task RefreshPreviewAsync()
    {
        if (busy || previewRunning || closed) return;
        previewTimer.Stop();
        forceRefresh = false;
        long version = previewVersion;
        using var cancellation = new CancellationTokenSource();
        previewCancellation = cancellation;
        previewRunning = true;
        try
        {
            string path = input.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                Preview.SetStatus("Choose an input heightmap to see the preview.", true);
                return;
            }
            if (!File.Exists(path)) throw new ArgumentException("Choose an existing input heightmap to preview.");
            var settings = ReadSettings();
            var options = ReadSmoothing();
            bool smooth = smoothGradients.IsChecked == true;
            int workers = BakeRequest.ParseThreads(threads.Text);
            Preview.SetStatus("Updating at source resolution… You can keep editing.");
            var preview = await Task.Run(() => ErosionPreview.Create(path, settings, smooth, options, workers, cancellation.Token));
            if (version == previewVersion && !closed && !cancellation.IsCancellationRequested) Preview.SetPreview(preview);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (version == previewVersion && !closed)
                Preview.SetStatus("Preview needs attention: " + (e is AggregateException a ? a.Flatten().InnerExceptions[0].Message : e.Message));
        }
        finally
        {
            previewRunning = false;
            previewCancellation = null;
            if (version != previewVersion && !closed && !busy && (autoPreview.IsChecked == true || forceRefresh)) previewTimer.Start();
        }
    }
}
