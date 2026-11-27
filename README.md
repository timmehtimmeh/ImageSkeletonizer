# ImageSkeletonizer

<img src="src/ImageSkeletonizer/Assets/icon.svg" width="96" alt="ImageSkeletonizer icon" align="right" />

Turns greyscale line drawings (PNG, JPG, GIF, WebP or BMP from a tablet, scans, text) into **single-line SVG paths** for a
drag-knife / blade cutter such as the Bambu Lab H2D cutting module. Every drawn line — however thick, and
including lettering — becomes **one** path down its centre, not an outline with two sides.

![screenshot](docs/screenshot.png)

## Features

- Drag & drop an image onto the window, or use **Open image…**
- Drop an SVG exported earlier to reuse its settings on a new image (see below)
- Opens PNG, JPG, GIF, WebP (lossy, lossless and transparent) and BMP; animated GIFs use their first frame
- Automatic (Otsu) or manual threshold; inverted (light-on-dark) drawings; transparent PNG/GIF/WebP images are composited on white
- Skeletonization to a 1-px centre line, then graph tracing into continuous strokes
- Crossing lines (X, +, letters like *A*, *B*, *&*) continue straight through the crossing, so they stay
  long continuous cuts instead of being chopped into pieces
- Cleans up thinning artefacts: forks at the ends of thick strokes, small spurs, and pinholes inside strokes
  (which would otherwise become little loops, i.e. doubled cuts)
- Optional smoothing: Taubin smoothing (removes pixel stair-steps without shrinking shapes), Douglas–Peucker
  simplification, and Chaikin curve rounding. Line end points stay put.
- Live preview with layers (original, ink mask, skeleton pixels, paths), a different colour per path, and
  start/end markers, so you can see exactly how many cuts there will be. Mouse wheel zooms, drag pans, double-click fits.
- Cut-order optimisation to reduce travel between strokes
- SVG export sized in millimetres (set the output width; height follows the aspect ratio)
- A command-line tool (`imgskel`) using the same engine for batch work

## Why the old Python script produced double lines

`cv2.findContours` traces the *boundary* of a shape. A one-pixel-wide skeleton line has a boundary on both
sides, so the contour walks out along the line and back again, which shows up as two paths (and two cuts).
This project instead treats the skeleton as a graph (line ends and junctions are nodes, the pixel runs between
them are edges) and visits every skeleton pixel exactly once.

## Building and running

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download). The UI uses **Avalonia 11.3.x** (MIT licensed)
with ReactiveUI.

```bash
dotnet run --project src/ImageSkeletonizer -c Release
```

Self-contained Windows build:

```bash
dotnet publish src/ImageSkeletonizer -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

(Use `linux-x64`, `osx-arm64`, etc. for other platforms.)

Command line:

```bash
dotnet run --project src/ImageSkeletonizer.Cli -c Release -- drawing.png drawing.svg --width-mm 120
```

Tests:

```bash
dotnet test
```

## Settings guide

| Setting | What it does |
|---|---|
| Automatic threshold | Picks the ink/paper split with Otsu's method. Turn off to set it manually for faint pencil. |
| Pre-blur | Softens ragged edges before thresholding. Keep at 0 for fine pen lines. |
| Fill holes under | Pinholes inside a stroke smaller than this (px²) are filled so they don't become loops. Lower it if small closed letters (*e*, *o*, *a*) get filled in. |
| Prune branches under / × stroke width | Removes short side branches that end in a free end, either below a fixed length or relative to the local stroke width. |
| Merge crossings within × width | Thick crossings thin into two nearby junctions; this treats them as one so lines continue straight through. |
| Continue paths straight through crossings / Max bend | At a junction, branches that line up within this angle are joined into one path. |
| Smoothing strength / Curve rounding / Simplify | See *Features*. Turn **Smooth lines** off to get the raw centre line. |
| Output width (mm) | Physical size written to the SVG. |

## Settings stored in the SVG

Every exported SVG records how it was made, so you can reproduce or tweak a cut later. The settings sit in
the standard SVG `<metadata>` element (renderers and cutting software ignore it), plus a one-line comment
you can read in any text editor:

```xml
<metadata id="imageskeletonizer-settings">
  <isk:settings xmlns:isk="https://github.com/timmehtimmeh/ImageSkeletonizer/settings/1" formatVersion="1"
                generator="ImageSkeletonizer 1.1.0" created="2026-11-26T20:23:47-08:00">
    <isk:source file="drawing.png" width="1400" height="900" thresholdUsed="139" />
    <isk:raster autoThreshold="true" threshold="128" invert="false" blurSigma="0" fillHolesArea="64" minSpeckArea="12" />
    <isk:vector minSpurLength="8" spurWidthFactor="2" ... smooth="true" smoothPasses="6" curveRounds="2" />
    <isk:svg widthMm="120" strokeWidthMm="0.2" decimals="2" />
    <isk:result paths="30" closedPaths="2" points="1664" />
  </isk:settings>
</metadata>
```

### Reusing settings from an earlier cut

Drag an SVG that this app exported onto the window, or use **Load settings…**. Only the **settings** are
loaded, never the SVG's paths:

- If an image is open, it is re-processed straight away with those settings.
- If no image is open yet, the settings (including the output width) are applied to the next image you open or drop.
- Dropping an image and an SVG together opens the image with the SVG's settings.

From the command line the same works: `ImageSkeletonizer drawing.png previous-cut.svg`.

`SvgMetadata.Read(svgText)` in the core library parses the settings back into the option objects.

## Project layout

- `src/ImageSkeletonizer.Core` — image loading, thresholding, thinning, graph tracing, smoothing, SVG writer (no UI dependencies)
- `src/ImageSkeletonizer` — Avalonia desktop app
- `src/ImageSkeletonizer.Cli` — command-line front end
- `tests/ImageSkeletonizer.Tests` — xUnit tests that check every line, crossing and ring comes out as the expected number of single paths

## License

MIT — see [LICENSE](LICENSE).
