// Phacelle Noise and Advanced Terrain Erosion Filter
// Copyright (c) 2025 Rune Skovbo Johansen
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// CPU port of Docs/Erosion/bufferA.txt (PhacelleNoise / ErosionFilter).
// Changes: double precision, independent seeded integer hash, raster gradients,
// configurable height/fade mapping, and parallel CPU evaluation. No demo code
// or hash from the unlicensed Common/Image tabs is included.
namespace ErosionBake;

public sealed record Settings
{
    public double Strength { get; init; } = 0.22;
    public double Scale { get; init; } = 0.15;
    public int Octaves { get; init; } = 5;
    public double Lacunarity { get; init; } = 2;
    public double Gain { get; init; } = 0.5;
    public double GullyWeight { get; init; } = 0.5;
    public double Detail { get; init; } = 1.5;
    public double RidgeRounding { get; init; } = 0.1;
    public double CreaseRounding { get; init; } = 0;
    public double InputRounding { get; init; } = 0.1;
    public double OctaveRounding { get; init; } = 2;
    public double InputOnset { get; init; } = 1.25;
    public double OctaveOnset { get; init; } = 1.25;
    public double RidgeInputOnset { get; init; } = 2.8;
    public double RidgeOctaveOnset { get; init; } = 1.5;
    public double AssumedSlope { get; init; } = 0.7;
    public double AssumedSlopeMix { get; init; } = 1;
    public double CellScale { get; init; } = 0.7;
    public double Normalization { get; init; } = 0.5;
    public double HeightOffset { get; init; } = -0.65;
    public double PreserveExtrema { get; init; } = 0;
    public double HeightScale { get; init; } = 0.25;
    public double FadeCenter { get; init; } = 0.5;
    public double FadeRange { get; init; } = 0.3;
    public int Seed { get; init; } = 0;

    public void Validate()
    {
        foreach (var property in typeof(Settings).GetProperties())
            if (property.GetValue(this) is double value && !double.IsFinite(value))
                throw new ArgumentException($"{property.Name} must be finite.");
        if (Scale < 0.0001 || Scale > 100 || CellScale < 0.01 || CellScale > 100 ||
            HeightScale < 0.000001 || FadeRange < 0.000001)
            throw new ArgumentException("Scale [0.0001,100], cell-scale [0.01,100], height-scale/fade-range >= 0.000001 required.");
        if (Octaves < 0 || Octaves > 12 || Lacunarity < 1 || Lacunarity > 4 || Gain < 0 || Gain > 1)
            throw new ArgumentException("Octaves [0,12], lacunarity [1,4], gain [0,1] required.");
        foreach (var value in new[] { GullyWeight, Normalization, AssumedSlopeMix, PreserveExtrema })
            if (value < 0 || value > 1) throw new ArgumentException("Weights, normalization and mix values must be in [0,1].");
        if (HeightOffset < -1 || HeightOffset > 1 || Detail <= 0)
            throw new ArgumentException("Height-offset must be in [-1,1]; detail must be positive.");
        foreach (var value in new[] { Strength, RidgeRounding, CreaseRounding, InputRounding,
            OctaveRounding, InputOnset, OctaveOnset, RidgeInputOnset, RidgeOctaveOnset, AssumedSlope })
            if (value < 0 || value > 100) throw new ArgumentException("Strength, rounding, onset and assumed-slope must be in [0,100].");
    }
}

public sealed record GradientSmoothing
{
    public int Radius { get; init; } = 8;
    public double EdgeThreshold { get; init; } = 4.0 / 255;

    public void Validate()
    {
        if (Radius < 0 || Radius > 128 || !double.IsFinite(EdgeThreshold) || EdgeThreshold <= 0)
            throw new ArgumentException("Smoothing radius must be 0–128 pixels and edge threshold must be finite and positive.");
    }
}

public static class Filter
{
    private const double Tau = 6.28318530717959;
    private static double Clamp(double x) => Math.Clamp(x, 0, 1);
    private static double Mix(double a, double b, double t) => a + (b - a) * t;
    private static double Ease(double x) { x = 1 - Clamp(x); return 1 - x * x; }
    private static double SmoothStart(double t, double smoothing) =>
        t >= smoothing ? t - 0.5 * smoothing : 0.5 * t * t / smoothing;

    // New integer mixing implementation, independent of the Common tab's hash.
    private static uint Scramble(uint x)
    {
        unchecked
        {
            x ^= x >> 16; x *= 0x7feb352d;
            x ^= x >> 15; x *= 0x846ca68b;
            return x ^ (x >> 16);
        }
    }

    internal static (double Cos, double Sin, double Dx, double Dy) Phacelle(
        double x, double y, double nx, double ny, double frequency, double normalization, int seed)
    {
        double sx = -ny * frequency * Tau, sy = nx * frequency * Tau;
        double ix = Math.Floor(x), iy = Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        double cx = 0, cy = 0, weights = 0;
        for (int i = -1; i <= 2; i++)
        for (int j = -1; j <= 2; j++)
        {
            uint key;
            unchecked { key = (uint)(long)(ix + i) * 0x9e3779b9u ^ (uint)(long)(iy + j) * 0x85ebca6bu ^ (uint)seed; }
            double rx = Scramble(key) / 4294967296.0 - 0.5;
            double ry = Scramble(key ^ 0xa511e9b3u) / 4294967296.0 - 0.5;
            double vx = fx - i - rx, vy = fy - j - ry;
            double weight = Math.Max(0, Math.Exp(-(vx * vx + vy * vy) * 2) - 0.01111);
            double phase = vx * sx + vy * sy + 0.25 * Tau;
            var (sin, cos) = Math.SinCos(phase);
            cx += cos * weight; cy += sin * weight; weights += weight;
        }
        cx /= weights; cy /= weights;
        double magnitude = Math.Max(1 - normalization, Math.Sqrt(cx * cx + cy * cy));
        // At normalization=1 a vanishing phase vector has no defined direction.
        if (magnitude <= 1e-15) return (0, 0, sx, sy);
        return (cx / magnitude, cy / magnitude, sx, sy);
    }

    internal static (double Delta, double Magnitude, double Ridge) Evaluate(
        double x, double y, double dx, double dy, double fade, Settings s)
    {
        double strength = s.Strength * s.Scale;
        fade = Math.Clamp(fade, -1, 1);
        double freq = 1 / (s.Scale * s.CellScale);
        double slope = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-10);
        double rounding = Mix(s.CreaseRounding, s.RidgeRounding, Clamp(fade + 0.5)) * s.InputRounding;
        double mask = Ease(SmoothStart(slope * s.InputOnset, rounding * s.InputOnset));
        double ridgeMask = Ease(slope * s.RidgeInputOnset), ridgeFade = fade;
        double gx = Mix(dx, dx / slope * s.AssumedSlope, s.AssumedSlopeMix);
        double gy = Mix(dy, dy / slope * s.AssumedSlope, s.AssumedSlopeMix);
        double delta = 0, magnitude = 0, roundingMult = 1;
        for (int octave = 0; octave < s.Octaves; octave++)
        {
            double len = Math.Sqrt(gx * gx + gy * gy);
            double nx = len > 1e-10 ? gx / len : gx;
            double ny = len > 1e-10 ? gy / len : gy;
            var p = Phacelle(x * freq, y * freq, nx, ny, s.CellScale, s.Normalization, s.Seed);
            double zx = p.Dx * -freq, zy = p.Dy * -freq;
            double sloping = Math.Abs(p.Sin);
            gx += Math.Sign(p.Sin) * zx * strength * s.GullyWeight;
            gy += Math.Sign(p.Sin) * zy * strength * s.GullyWeight;
            double faded = Mix(fade, p.Cos * s.GullyWeight, mask);
            delta += faded * strength;
            magnitude += strength;
            fade = faded;
            rounding = Mix(s.CreaseRounding, s.RidgeRounding, Clamp(p.Cos + 0.5)) * roundingMult;
            double newMask = Ease(SmoothStart(sloping * s.OctaveOnset, rounding * s.OctaveOnset));
            mask = (1 - Math.Pow(1 - Clamp(mask), s.Detail)) * newMask;
            ridgeFade = Mix(ridgeFade, p.Cos, ridgeMask);
            ridgeMask *= Ease(sloping * s.RidgeOctaveOnset);
            strength *= s.Gain; freq *= s.Lacunarity; roundingMult *= s.OctaveRounding;
        }
        return (delta, magnitude, ridgeFade * (1 - ridgeMask));
    }

    public static (float[] Heights, float[]? Ridges) Bake(float[] input, int width, int height,
        Settings s, bool ridges = false, int threads = -1, bool smoothGradients = false,
        GradientSmoothing? smoothing = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        s.Validate();
        if (width < 1 || height < 1 || input.Length != checked(width * height))
            throw new ArgumentException("Invalid raster dimensions.");
        if (input.Any(v => !float.IsFinite(v))) throw new ArgumentException("Heightmap contains NaN or infinity.");
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken };
        if (smoothGradients)
        {
            smoothing ??= new();
            smoothing.Validate();
            input = SmoothGradients(input, width, height, parallel, smoothing);
        }
        float[] output = new float[input.Length];
        float[]? ridge = ridges ? new float[input.Length] : null;
        // One unit along the shorter image dimension: isotropic, resolution-independent cells.
        double pixelsPerUnit = Math.Min(width, height);
        Parallel.For(0, height, parallel, y =>
        {
            int y0 = Math.Max(y - 1, 0), y1 = Math.Min(y + 1, height - 1);
            for (int x = 0; x < width; x++)
            {
                if ((x & 63) == 0) cancellationToken.ThrowIfCancellationRequested();
                int index = y * width + x;
                if (s.Strength == 0 || s.Octaves == 0)
                {
                    output[index] = input[index];
                    if (ridge != null) ridge[index] = 0.5f;
                    continue;
                }
                int x0 = Math.Max(x - 1, 0), x1 = Math.Min(x + 1, width - 1);
                double dx = x0 == x1 ? 0 : ((double)input[y * width + x1] - input[y * width + x0])
                    * s.HeightScale * pixelsPerUnit / (x1 - x0);
                double dy = y0 == y1 ? 0 : ((double)input[y1 * width + x] - input[y0 * width + x])
                    * s.HeightScale * pixelsPerUnit / (y1 - y0);
                double fade = Math.Clamp((input[index] - s.FadeCenter) / s.FadeRange, -1, 1);
                var result = Evaluate((x + 0.5) / pixelsPerUnit, (y + 0.5) / pixelsPerUnit, dx, dy, fade, s);
                double offset = Mix(s.HeightOffset, -fade, s.PreserveExtrema) * result.Magnitude;
                output[index] = (float)(input[index] + (result.Delta + offset) / s.HeightScale);
                if (!float.IsFinite(output[index])) throw new ArgumentException("Parameters produced non-finite heights; reduce the parameter magnitudes.");
                if (ridge != null) ridge[index] = (float)Clamp(result.Ridge * 0.5 + 0.5);
            }
        });
        return (output, ridge);
    }

    private static float[] SmoothGradients(float[] original, int width, int height, ParallelOptions parallel,
        GradientSmoothing options)
    {
        if (options.Radius == 0) return original;
        var current = (float[])original.Clone();
        var next = new float[original.Length];
        // Three separable box passes approximate a Gaussian. Running sums make cost
        // independent of radius. Split scanlines at original sharp edges so repeated
        // passes cannot gradually erase protected cliffs. No wrapping at image edges.
        for (int pass = 0; pass < 3; pass++)
        {
            BlurLines(width, height, 1, width);
            (current, next) = (next, current);
            BlurLines(height, width, width, 1);
            (current, next) = (next, current);
        }
        return current;

        void BlurLines(int length, int lines, int stride, int lineStride)
        {
            Parallel.For(0, lines, parallel, line =>
            {
                int offset = line * lineStride;
                int start = 0;
                while (start < length)
                {
                    int end = start + 1;
                    while (end < length && Math.Abs((double)original[offset + end * stride]
                        - original[offset + (end - 1) * stride]) < options.EdgeThreshold) end++;
                    double sum = 0;
                    int left = start, right = start;
                    for (int p = start; p < end; p++)
                    {
                        int targetRight = Math.Min(end, p + options.Radius + 1);
                        int targetLeft = Math.Max(start, p - options.Radius);
                        while (right < targetRight) sum += current[offset + right++ * stride];
                        while (left < targetLeft) sum -= current[offset + left++ * stride];
                        next[offset + p * stride] = (float)(sum / (right - left));
                    }
                    start = end;
                }
            });
        }
    }
}
