using System.Globalization;
using System.IO;

namespace ErosionBake.Gui;

internal sealed record BakeRequest(string Input, string Output, string? Ridge, bool Floating, int Threads, bool SmoothGradients,
    GradientSmoothing Smoothing)
{
    public static BakeRequest Create(string input, string output, string? ridge, bool floating, string threads,
        bool smoothGradients = false, GradientSmoothing? smoothing = null)
    {
        if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output) || ridge != null && string.IsNullOrWhiteSpace(ridge))
            throw new ArgumentException("Choose an input image and a path for each enabled output.");
        input = Path.GetFullPath(input.Trim()); output = Path.GetFullPath(output.Trim());
        ridge = ridge == null ? null : Path.GetFullPath(ridge.Trim());
        if (!File.Exists(input)) throw new ArgumentException("The input image does not exist.");
        var paths = new[] { input, output, ridge }.Where(p => p != null).ToArray();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new ArgumentException("Input, eroded heightmap and ridge map must have distinct paths.");
        ValidateOutput(output, floating);
        if (ridge != null) ValidateOutput(ridge, false);
        int workers = ParseThreads(threads);
        smoothing ??= new();
        smoothing.Validate();
        return new(input, output, ridge, floating, workers, smoothGradients, smoothing);
    }

    internal static int ParseThreads(string threads)
    {
        if (!int.TryParse(threads.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int workers) || workers != -1 && workers < 1)
            throw new ArgumentException("CPU workers must be -1 (automatic) or a positive whole number.");
        return workers;
    }

    private static void ValidateOutput(string path, bool floating)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".tif" or ".tiff") || floating && extension == ".png")
            throw new ArgumentException("Output must be PNG or TIFF. Float output requires .tif or .tiff.");
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new ArgumentException("The output folder does not exist. Choose an existing folder.");
    }

    public BakeResult Run(Settings settings)
    {
        var image = HeightmapIO.Read(Input);
        var result = Filter.Bake(image.Pixels, image.Width, image.Height, settings, Ridge != null, Threads, SmoothGradients, Smoothing);
        long clipped = HeightmapIO.Write(Output, result.Heights, image.Width, image.Height, Floating);
        if (Ridge != null) HeightmapIO.Write(Ridge, result.Ridges!, image.Width, image.Height);
        return new(image.Width, image.Height, result.Heights.Min(), result.Heights.Max(), clipped);
    }
}

internal sealed record BakeResult(int Width, int Height, float Min, float Max, long Clipped);
