# Heightmap erosion baker

A Windows app and command-line tool that bake the erosion filter into a heightmap. 
It runs on the CPU with multiple workers.
It requires no GPU, rendering window, engine installation, or graphics setup.
Windows image codecs handle image loading and 16-bit encoding.

## Run the app

The built package is `dist/ErosionBake-Windows.zip`. Extract the **whole folder**.
It requires the **.NET 10 Desktop Runtime for Windows** (x64 for this build):
[runtime download](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
The SDK is only needed to rebuild the source.

Double-click **`ErosionBake.exe`** to open the app. No terminal is needed.

1. Browse for your input heightmap. The app suggests a separate `-eroded.png`
   output beside it, or you can browse to choose your own output file.
2. Expand **Gradient smoothing** and optionally enable **Smooth gradients before erosion** to soften shallow
   height steps from banding. **Smoothing radius** (0–128 pixels) blends wider
   bands as it increases; zero preserves the input. **Edge protection** preserves
   smaller height steps as it increases. Lower it to blend coarser bands, at the
   cost of smoothing intentional terraces. Start at radius 8; try 16–24 for wide
   bands. Set **Strength** to zero to preview or bake only the smoothing.
   Adjust the erosion settings. Hover over each control for an explanation;
   expand **Advanced filter settings** for the remaining shader controls.
3. Optionally enable a ridge map, or choose **32-bit float TIFF** and a `.tif`
   output to preserve heights outside 0–1.
4. The preview on the right compares the original and the result and updates
   automatically about half a second after you stop editing. Controls stay
   editable while it computes; new edits cancel outdated work. Invalid or
   incomplete values show guidance in the preview without interrupting typing.
   Switch between **Shaded relief** (identical lighting on both sides) and
   **Heightmap** (black–white for heights 0–1). The preview includes enabled
   smoothing and all current erosion settings. It runs at source resolution on
   the CPU, so large maps take about as long as a bake; only the displayed images
   are reduced to at most 800 pixels per side. Fine details may be hidden at this
   display size. The preview reports the result's height range and pixels outside
   0–1. It saves no files and needs only an input image, without output paths.
   Uncheck **Auto update** to pause, and use **Refresh** for manual updates.
5. Click **Bake heightmap**. The window stays responsive while baking and shows
   the saved paths, image dimensions, height range, elapsed time, and any clipping.

**Import JSON** loads existing CLI presets. **Export JSON** saves all 25 filter
settings in exactly the CLI format. Smoothing controls are separate from these
erosion presets and are available in the Windows app. Paths, output format, and CPU workers are
chosen separately in the app and are not part of these presets. Invalid presets
are rejected without changing the current controls. **Reset** restores
the filter defaults. Numbers use a decimal point.

The compact controls are grouped into collapsible **Files**, **Erosion settings**,
**Gradient smoothing**, **Advanced filter settings**, and **CPU workers** sections.
Drag the divider between settings and preview to resize the panels.
Each erosion number has a slider beside its input field. Sliders use practical
editing ranges: strength 0–1, scale 0.005–1, height scale 0.01–2, octaves 0–12,
weights 0–1, and height offset -1–1. Hover for the range of any slider.
Numeric fields retain full precision and accept the filter's wider valid ranges;
the slider rests at its endpoint when a typed or imported value is outside its
range. Integer settings snap to whole numbers. Slider changes update the live preview.

The app asks before replacing existing outputs and prevents the selected input
and outputs from sharing a path. Output folders must already exist. While a
bake is running, wait for it to finish before closing the app. Closing during a
preview cancels it.

## Run from the command line

The original **`erosion.exe`** command-line tool is also included and works as
before. Both interfaces use the same erosion filter and image codecs.

Open a terminal in the extracted folder:

```powershell
.\erosion.exe "drawn.png" "eroded.png"
.\erosion.exe "drawn.png" "eroded.png" --strength 0.3 --scale 0.12 --ridge "ridges.png"
```

`Examples` contains a synthetic, smooth input, its eroded heightmap, a ridge map,
and the settings used. To generate another example:

```powershell
.\erosion.exe --demo "MyExamples"
```

## Images and height values

- Input: grayscale PNG, TIFF, BMP, or other images supported by the installed
  Windows codecs. Prefer **16-bit grayscale PNG/TIFF** for hand-painted heights.
  Eight-bit inputs work but their steps can show up as slope artifacts.
- Colour input uses the **red channel**, ignoring alpha. Grayscale 8/16-bit
  samples are read directly as numerical heights, without a colour-profile or
  gamma transform. RGB48 input retains its 16-bit red-channel precision.
- Output: **16-bit grayscale PNG or TIFF** by default. No automatic contrast
  stretching or normalization is applied. Values below 0 or above 1 are clamped,
  and the tool reports how many pixels were affected.
- For unclipped output, use `eroded.tif --float` to write an **uncompressed
  32-bit floating-point TIFF**. Float TIFF input is also supported.
- Dimensions and top-to-bottom orientation are preserved, including rectangular,
  odd-sized, and single-row/column images. There is no power-of-two requirement
  or imposed resolution cap. Available memory and codec limits still apply;
  the program keeps the full input and output in memory.
- The shorter image dimension spans one horizontal terrain unit, with square
  pixels. Rectangular images extend farther along the longer axis. Erosion
  features keep their proportions. Changing resolution does not intentionally
  change their world-space scale; very fine details may alias at low resolution.
- Slopes use central finite differences internally and one-sided differences
  at edges. Edges do not wrap; seamless tiling is not guaranteed.

The input image is never overwritten. Existing output files are replaced.
Output directories must already exist, except when using `--demo`.

## Artist controls

| Option | Default | Effect |
|---|---:|---|
| `--strength` | 0.22 | Larger values give stronger erosion. Zero preserves the input exactly. |
| `--scale` | 0.15 | Larger values make wider and deeper features. |
| `--height-scale` | 0.25 | Vertical terrain extent relative to the shorter image dimension. A smaller value makes erosion larger relative to the painted height range. |
| `--octaves` | 5 | Layers of successively finer gullies (0–12). More layers take longer and may exceed the input resolution. |
| `--gully-weight` | 0.5 | Balance between sharpening peaks/valleys and carving gullies (0–1). |
| `--detail` | 1.5 | Larger values extend fine details onto less steep slopes. |
| `--ridge-rounding` | 0.1 | Rounding near ridges. |
| `--crease-rounding` | 0 | Rounding near creases. |
| `--height-offset` | -0.65 | Downward/upward bias (-1–1); -1 only lowers, +1 only raises. |
| `--preserve-extrema` | 0 | Blend offset toward preserving peaks/valleys (0–1); does not guarantee exact bounds. |
| `--seed` | 0 | Deterministic variation of the gully pattern. |
| `--fade-center` | 0.5 | Painted height at the midpoint between valley and peak classification. |
| `--fade-range` | 0.3 | Distance from fade-center at which classification reaches valley (-1) or peak (+1). |

The fade target is `clamp((input - fade-center) / fade-range, -1, 1)`.
These controls adapt the shader's procedural terrain input to your drawn map.
They do not change the original image's elevation range before baking.

Try `--height-offset 0` for an unbiased raise/lower result, or
`--preserve-extrema 1` to reduce changes at flat peaks and valleys.
Flat regions can change elevation: the supplied filter deliberately fades to
a peak/valley target and applies an offset even where it adds no gullies.

`--ridge` writes a separate 16-bit map with dark creases and bright ridges.
It is a geometric signal from the filter, not a simulated water-flow map.

For all controls, including the shader's onset, assumed slope, normalization,
cell scale, lacunarity, gain, and per-octave rounding, run:

```powershell
.\erosion.exe --help
```

Save and reuse settings:

```powershell
.\erosion.exe drawn.png eroded.png --save-settings look.json
.\erosion.exe another.png another-eroded.png --settings look.json --strength 0.3
```

JSON property names are shown in `Examples/settings.json`. Unknown properties
are rejected. Command-line options override JSON values. Number options use a
decimal point. `--threads 4` limits CPU workers; automatic is the default.

## Algorithm and differences from the demo

Optional gradient smoothing uses three separable box passes to approximate a
Gaussian with a user-selected pixel radius. Each scanline is split at original
height steps that exceed the edge-protection threshold, so protected edges do
not erode over repeated passes. Running sums keep cost independent of radius.
The radius is measured in source pixels, including in the preview. Larger radii
soften terrain details and image boundaries; they cannot distinguish intentional
terracing from banding. Edge protection ranges from a threshold of 64/255 at 0%
to 1/255 at 100% (default: 4/255). These are normalized height differences,
independent of the file's bit depth. Preview lighting uses the current HeightScale.

`ErosionBake/ErosionFilter.cs` ports `PhacelleNoise` and `ErosionFilter` from
`Docs/Erosion/bufferA.txt`, preserving the octave accumulation, slope-directed
gullies, masks, rounding, and ridge signal. The unused output slope/debug
channels are omitted. The demo's procedural base terrain is replaced with the
loaded image and numerical derivatives. The static erosion parameter defaults
match Buffer A; the new height/fade mapping is listed above.

This is a procedural erosion-shaped filter, evaluated once per pixel. It does
not simulate droplets, sediment transport, or time-stepped water. Repeatedly
running it on its own output is a separate artistic operation.

The hash in the Common tab was replaced with a new seeded integer hash. The
gully arrangement therefore differs from the Shadertoy demo. CPU double
precision and finite-difference input slopes also prevent a pixel-identical
match. Camera, shading, trees, animation, and supplemental demo noise are not
baked into the heightmap.

See `THIRD_PARTY_NOTICES.txt` for attribution and the MPL 2.0 source notice.
The executable package includes the modified source under `Source`.

## Build and verify

Requires the .NET 10 SDK on Windows; no NuGet packages or network are needed:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This builds and tests the app, creates the example maps, and packages
`dist/ErosionBake-Windows.zip`. Build outputs, `dist/`, and `TestOutput/` stay
local and are ignored by Git. Upload the ZIP manually as a GitHub Release asset
when publishing a release. The repository contains source, build scripts, and
documentation. Alternatively:

```powershell
dotnet build ErosionBake -c Release
.\ErosionBake\bin\Release\net10.0-windows\erosion.exe --self-test
```

The build also tests all GUI settings, JSON round trips, invalid inputs, source
protection, and background PNG/ridge/float TIFF baking against the shared filter.
To run these checks separately after building the GUI:

```powershell
dotnet build ErosionBake.Gui -c Release
dotnet .\ErosionBake.Gui\bin\Release\net10.0-windows\ErosionBake.dll --self-test
```

The filter self-tests check closed-form filter equations, octave amplitude,
determinism across worker counts, tiny/rectangular rasters, degenerate
parameters, 16-bit PNG/TIFF precision, RGB16 red-channel selection, clipping,
and lossless float TIFF round trips. They do not establish a pixel-for-pixel
match to the GPU demo.
