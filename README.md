# ImageSkeletonizer

<img src="src/ImageSkeletonizer/Assets/icon.svg" width="96" alt="ImageSkeletonizer icon" align="right" />

A desktop app for Windows, macOS and Linux that turns line drawings – tablet sketches, scans, lettering – into SVG
paths for laser cutters and engravers, blade cutters (vinyl and craft cutters), pen plotters, or any cutting,
engraving or design software that imports SVG.

- **Centre line** (the default): every drawn line, however thick, becomes **one** path down its middle, so the
  machine cuts, scores or engraves it once instead of going round both sides.
- **Outline**: cuts around the edges of the ink instead, for stickers, stencils and cut-out shapes.

You can fix up the result by hand, save your work as a project, and export an SVG sized in millimetres.

![The app with the sample drawing traced into centre lines](docs/screenshot.png)

*The sample drawing, [`docs/sample-drawing.jpg`](docs/sample-drawing.jpg), traced into centre lines. Try it yourself.*

## Features

- **Opens** PNG, JPG, GIF, WebP and BMP (drag & drop or **Open…**). Transparent images are put on white; animated
  GIFs use their first frame.
- **Centre-line tracing** that keeps lines whole: crossings (X, +, letters such as *A*, *B*, *&*) carry straight on
  through, the little forks that thinning leaves at line ends are cleaned up, nearby loose ends are snapped onto the
  line they run into, and lines that touch are joined into single cuts.
- **Outline mode**: every inked shape, and every hole in it, becomes a closed cut traced between pixels.
- **Filled dots** (eyes, nostrils, full stops) are cut around their edge instead of shrinking to a point.
- **Smooth curves**: lines are smoothed and fitted with Bézier curves; sharp bends stay sharp corners.
- **Editing**: move, add and delete nodes, reshape curves with handles, draw new lines, join lines, snap loose ends,
  accept suggested lines for parts of the drawing that have no cut yet – all with undo and redo.
- **Live preview** with layers (original, ink mask, skeleton pixels, paths), a colour per cut and start/end markers,
  so you see exactly how many cuts there will be.
- **Projects** (`.isk`): image, settings and edited lines in one file. They show a preview of the drawing in
  Explorer, Finder and Linux file managers.
- **SVG export** in millimetres. The settings used are stored inside the SVG, so a later image can reuse them.
- **Updates**: the app checks GitHub for new releases and can install them.
- **Command line** tool (`imgskel`) using the same engine.
- **Help** (**F1**): every option explained, with a tab per topic and search.

## Installing

Download the file for your system from the [releases](https://github.com/timmehtimmeh/ImageSkeletonizer/releases) (or [build it yourself](#building-from-source)):

| System | File | |
|---|---|---|
| Windows 10/11, 64-bit | `ImageSkeletonizer-<version>-Windows-Setup.exe` | Installs for your user only (no administrator rights) into `%LOCALAPPDATA%\Programs\ImageSkeletonizer`, with a Start menu shortcut, an optional desktop shortcut, `.isk` thumbnails and double-click, and an uninstaller in **Settings → Apps**. Installing a newer version over it upgrades in place. |
| Mac with Apple silicon (M1 and later), macOS 12 or later (14+ recommended) | `ImageSkeletonizer-<version>-macOS-AppleSilicon.zip` | Unzip and drag **ImageSkeletonizer.app** into **Applications**. |
| Intel Mac, macOS 12 or later (14+ recommended) | `ImageSkeletonizer-<version>-macOS-Intel.zip` | Same. |
| Linux, 64-bit | `ImageSkeletonizer-<version>-Linux-x64.tar.gz` | Unpack it and run `./ImageSkeletonizer`. On first start it adds a menu entry, the `.isk` file type and thumbnails for your user. |

The downloads aren't signed with a paid Microsoft or Apple certificate, so the first launch needs one extra step:

- **Windows:** SmartScreen may say *"Windows protected your PC"*. Click **More info → Run anyway**.
- **macOS:** open the app once with right-click (or Control-click) → **Open → Open**. On macOS 15 and later, if that
  doesn't offer Open, go to **System Settings → Privacy & Security** and click **Open Anyway**. If macOS says the app
  *"is damaged"*, that's the same check; clear it in Terminal with `xattr -cr /Applications/ImageSkeletonizer.app`
  and open it again.

Uninstalling keeps your settings and your projects.

## Quick start

1. **Open a drawing**: **Open…** (Ctrl+O), or drag it onto the window. To try things out, use
   [`docs/sample-drawing.jpg`](docs/sample-drawing.jpg).
2. **Choose what to cut** at the top of the settings panel: **Centre line** or **Outline**.
3. **Check the preview**: each colour is one separate cut. Adjust settings if needed; the preview updates by itself.
4. **Fix things by hand** where needed (see [Editing lines](#editing-lines)).
5. **Export SVG…** for your cutter, laser or engraving software, or **Save project** (Ctrl+S) to carry on later.

## Settings

The panel on the left always shows the **centre line / outline** choice. The settings below it are in four sections
that start folded away; click a section's title to open it. Hover over any setting for an explanation.

### What to cut

| | |
|---|---|
| **Centre line** | Each drawn line, letter or stroke becomes a single cut down its middle. |
| **Outline** | Each inked shape becomes a closed cut around its outside edge, and each hole in it (the inside of an *o*, a loop) another closed cut. The centre-line settings (branches, forks, crossings, snapping, joining, dots) and suggested lines don't apply and are greyed out. |

![The sample drawing in outline mode](docs/outline-mode.png)

*The same sample in outline mode: the bear, the letters and the strokes become closed cuts around their edges.*

### 1 · Ink detection

| Setting | What it does |
|---|---|
| Automatic threshold (Otsu) | Picks the split between ink and paper automatically. Turn off to set **Threshold** yourself, e.g. for faint pencil. |
| Light lines on dark background | For inverted drawings. |
| Pre-blur (px) | Softens ragged or noisy edges before the split. Keep at 0 for fine pen lines. |
| Fill holes under (px²) | Pinholes inside a stroke smaller than this are filled, so they don't become little loops (doubled cuts). Lower it if the insides of small letters (*e*, *o*) get filled in. |
| Ignore specks under (px²) | Dust and specks smaller than this are ignored. |

### 2 · Line tracing (centre lines)

| Setting | What it does |
|---|---|
| Prune branches under (px) / …or shorter than × half line width | Removes short side branches that end in a free end – the forks thinning leaves at line ends and corners. A branch goes if it's shorter than the pixel value, or shorter than this number × half the line's width. The second part scales with the line; the note under the setting gives its value in pixels for the open drawing. |
| Merge forks closer than × half line width | Where two thick lines cross, thinning makes two forks a short way apart instead of one crossing point. Forks closer than this number × half the line's width (at least 3 px) become one crossing, so the lines carry straight on through it. |
| Continue paths straight through crossings / Max bend to continue (°) | At a junction, branches that line up within this angle are traced as one line. |
| Snap loose ends onto nearby lines / Snap ends within (px) | A line end that stops just short of (or just past) another line within this distance is moved onto the closest line, so the cuts meet exactly. Ends meeting another line's end join it; a junction that only touches its own lines moves as a whole, unless it's already connected to that line a short way off. Default 3 px. |
| Join lines that touch into single cuts | The last step of tracing: wherever line ends touch, the lines become one cut, each with the line that carries on most smoothly. Unlike Max bend it joins everything that touches, so there are far fewer separate cuts. |
| Drop paths under (px) | Cuts shorter than this are left out. |
| Optimize cut order (less travel) | Orders and turns the cuts so the cutter or laser head travels less between them. |
| Cut dots (eyes, nostrils) around their edge | Filled dots are cut around their outline (traced between pixels and smoothed) instead of shrinking to a point. |
| Follow each dot's shape | Off: a perfect circle of the same size instead. |
| Dot if no longer than × width | How elongated a blob may be and still count as a dot (2.5 accepts round and slightly oval dots). |
| Dot cut size (% of dot) | Size of the dot cut relative to the drawn dot. |

### 3 · Smoothing & curves

| Setting | What it does |
|---|---|
| Smooth lines (fit curves) | Smooths away pixel stair-steps and fits Bézier curves (the SVG uses real curves, so files stay small and cut smoothly). Off: straight segments. |
| Smoothing strength | How much the stair-steps are smoothed before fitting. |
| Curve fit tolerance (px) | How far a curve may stray from the traced line. Larger = fewer nodes, smoother curves. |
| Keep corners sharper than (°) | Bends sharper than this stay sharp corners; 180 rounds everything. |
| Simplify tolerance (px) | With smoothing off: how much the straight segments are thinned out. |

### 4 · SVG export

| Setting | What it does |
|---|---|
| Output width / height (mm) | Physical size of the SVG; the height follows the drawing's proportions. |
| Line width in file (mm) | Stroke width written to the SVG (for viewing; cutters and lasers follow the path itself). Some laser software treats thin strokes as cut lines, so set this to what yours expects. |

At the bottom, **Ask before re-tracing over my edits** and **Reset to defaults** are always shown.

## Editing lines

Click a line in the preview to edit it. The toolbar above the preview has the editing tools; the hint line under it
says what you can do with the current selection.

| Action | How |
|---|---|
| Select a line | Click it. Its nodes appear: circles are smooth nodes, squares are corners. |
| Show a node's handles | Click the node. |
| Move a node | Drag it. Its handles move with it. |
| Reshape a curve | Drag a blue handle. On a smooth node the opposite handle turns with it; hold **Alt** to move one handle on its own. |
| Add a node | Double-click on a line. The curve's shape doesn't change. |
| Delete a node / line | **Delete** / **Shift+Delete** (or **Delete node** / **Delete path**). A deleted node's gap is refitted. |
| Smooth / corner node | **S** / **C**, the **Smooth** / **Corner** buttons, or double-click the node. |
| Join two lines by dragging | Drag an end node onto another line's end: they become one cut. Onto the middle of a line: the end attaches there and the lines stay separate cuts; hold **Shift** to split that line and carry on along it as one cut. A label at the cursor shows what will happen. |
| Join all at ends (**J**) | With nothing selected: wherever line ends meet, lines become single cuts, each with the line that carries on most smoothly. With a line selected (**Join at ends**): just that line, or only its selected end node – use this to choose a different pairing. Hover over the button to see the joins in green first. |
| Snap ends | Moves loose ends within the snap distance onto the nearest line, and combines lines whose ends already meet with nothing else there. Hover over it to see what would move (orange rings), what joins (green) and any doubled-up piece that would be removed (red ✕). |
| Draw new lines | **✎ Draw lines** (**D**). Drag to draw freehand, or click point to point and finish with a double-click, **Enter** or a right-click. Starting or ending on a line joins or attaches to it (**Shift** splits it instead). **Backspace** takes back a point, **Esc** finishes. |
| Add a missing line | With **Suggest missing lines** on, hover near part of the drawing that has no cut: a dashed blue line follows it; click to add it. |
| Extend a line quickly | Select an end node and **Ctrl+click** to add nodes beyond it. With nothing selected, **Ctrl+click** starts a new line. |
| Undo / redo | **Ctrl+Z** / **Ctrl+Y** (or **Ctrl+Shift+Z**). The tooltip names the step. Up to 100 steps. |
| Pan / zoom / fit | Drag empty space (or the right or middle button), mouse wheel, double-click empty space. **Esc** deselects. |

### Changing settings after editing

Changing a setting re-traces the drawing:

- **Lines you added are kept** (drawn, started with Ctrl+click, or accepted suggestions), unless the new trace now
  draws them itself.
- **Changes to traced lines are replaced** (moved nodes, reshaped curves, deleted or joined lines). If you've made
  such changes, the app asks first; **Cancel** puts the setting back. This question can be turned off and on with
  **Ask before re-tracing over my edits**.
- Either way, **Ctrl+Z** brings back the previous settings and lines.

## Projects

**Save project** (Ctrl+S) stores everything in one `.isk` file: the original image (byte for byte), the settings,
every line exactly as it is now, a small preview picture and a ready-to-use `cut.svg`. Open it again with **Open…**,
by dragging it onto the window, or by double-clicking it, and you're back where you left off – the lines are restored,
not re-traced. **Save as…** (Ctrl+Shift+S) picks a new name. A **•** in the window title means unsaved changes, and
closing the app asks whether to save them. The undo history isn't stored.

An `.isk` file is an ordinary zip archive (`thumbnail.png`, `project.json`, `image/<name>`, `cut.svg`).

### Thumbnails and file icons

Project files show a preview of their drawing in the file manager, set up per user without administrator rights:

| System | What you get |
|---|---|
| **Windows** (x64) | Explorer thumbnails (Medium icons and larger), and double-click opens the project. The app registers a small thumbnail handler (embedded in the app) under `HKCU` when it starts, or the installer does. |
| **macOS** | Every saved project gets a Finder icon of its drawing. Mac file icons are lost when a file is copied to a non-Mac drive, zipped or uploaded; open and save the project again to restore it. |
| **Linux** | Thumbnails in GNOME Files, Nemo, Caja and Thunar, plus an `.isk` file type, menu entry and icon under `~/.local/share`. GNOME only runs thumbnailers from system folders, so install the app under `/usr` (e.g. `/usr/local/bin`) for previews there. KDE Dolphin doesn't use these thumbnailers. |

`ImageSkeletonizer --unregister-file-type` removes the registration and keeps it off; `--register-file-type` turns
it back on. Projects saved before v1.11 have no stored preview until they're saved again.

## Exported SVGs

**Export SVG…** writes the cut at the output size in millimetres, with real curves (`C` commands). Every SVG also
records how it was made, in the standard `<metadata>` element (renderers and cutting software ignore it), including
how many hand edits were made (`manualEdits`, when there are any):

```xml
<metadata id="imageskeletonizer-settings">
  <isk:settings xmlns:isk="https://github.com/timmehtimmeh/ImageSkeletonizer/settings/1" formatVersion="1"
                generator="ImageSkeletonizer 1.16.2" created="2026-11-28T16:04:57-08:00">
    <isk:source file="sample-drawing.jpg" width="1408" height="1000" thresholdUsed="128" />
    <isk:raster autoThreshold="true" threshold="128" invert="false" blurSigma="0" fillHolesArea="12" minSpeckArea="12" />
    <isk:vector minSpurLength="8" spurWidthFactor="2" ... traceOutlines="false" ... snapEndsDistance="3" joinTouchingEnds="true" ... />
    <isk:svg widthMm="120" strokeWidthMm="0.2" decimals="2" />
    <isk:result paths="62" closedPaths="4" nodes="531" />
  </isk:settings>
</metadata>
```

To **reuse the settings** of an earlier cut, drag its SVG onto the window or use **Load settings…**. Only the settings
are loaded, never the paths: an open image is re-traced with them straight away; otherwise they apply to the next
image you open. Dropping an image and an SVG together opens the image with the SVG's settings.

## Updates

About 8 seconds after it starts, and every 6 hours while it runs, the app checks the
[GitHub releases](https://github.com/timmehtimmeh/ImageSkeletonizer/releases) for a newer version. If there is one,
it shows what changed in every version since yours and offers **Update now** (downloads the installer, closes the
app after asking to save, and installs it), the release page, **Skip this version** or **Later**. **Check for
updates** at the top of the help window checks on demand; automatic checks can be switched off in the update window.
The check needs the repository's releases to be public.

## Remembered settings

Settings, preview options, the window's size and position and the last folder are saved automatically to:

- Windows: `%APPDATA%\ImageSkeletonizer\settings.json`
- macOS and Linux: `~/.config/ImageSkeletonizer/settings.json`

**Reset to defaults** resets the processing settings. Delete the file to start completely fresh.

## Command line

`imgskel` (the `ImageSkeletonizer.Cli` project) converts an image to an SVG with the same engine:

```bash
dotnet run --project src/ImageSkeletonizer.Cli -c Release -- drawing.png drawing.svg --width-mm 120
```

| Option | |
|---|---|
| `--width-mm <mm>` | Width of the SVG (default 100). |
| `--outline` | Cut around the edges of the ink instead of along the middle of each line. |
| `--threshold <0-255>` | Manual threshold (default: automatic). |
| `--invert` | Light lines on a dark background. |
| `--blur <px>` | Pre-blur (default 0). |
| `--fill-holes <px²>` | Fill gaps inside strokes smaller than this (default 12). |
| `--spur <px>` | Prune side branches shorter than this (default 8). |
| `--no-join` | Don't continue lines through junctions. |
| `--snap-ends <px>` | Snap loose ends within this distance onto the nearest line (default 3, 0 = off). |
| `--no-join-ends` | Don't join lines whose ends touch into single cuts. |
| `--no-smooth` | Straight segments instead of curves. |
| `--fit <px>` | Curve fit tolerance (default 1). |
| `--corner <°>` | Bends sharper than this stay corners (default 60, 180 = never). |
| `--no-dots` / `--round-dots` | Don't cut dots / cut them as perfect circles. |
| `--suggest-at <x,y>` | Also add the line the app would suggest near this pixel. |

The app itself accepts files to open (`ImageSkeletonizer drawing.png`, or `drawing.png previous-cut.svg` to use an
SVG's settings), plus `--thumbnail <in> <out.png> [size]`, `--register-file-type` and `--unregister-file-type`.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (Windows: `winget install Microsoft.DotNet.SDK.10`).
In an IDE, use **Visual Studio 2026** (Visual Studio 2022 can't build .NET 10 projects), JetBrains Rider, or VS Code
with the C# extension – or just the `dotnet` commands below. An older SDK fails with *NETSDK1045: The current .NET SDK
does not support targeting .NET 10.0*. The UI uses [Avalonia](https://avaloniaui.net) 11.3 (MIT) with ReactiveUI.

```bash
dotnet run --project src/ImageSkeletonizer -c Release     # run the app
dotnet test                                                # run the tests
```

A self-contained single-file build for one platform (`win-x64`, `osx-arm64`, `osx-x64`, `linux-x64`, …):

```bash
dotnet publish src/ImageSkeletonizer -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

### Installers and releases

```bash
installers/build-installers.sh            # Windows installer, both Mac apps and Linux into dist/ (or --windows / --macos / --linux)
installers/build-installers.sh --dmg      # on a Mac: also drag-to-Applications .dmg files
installers/publish-release.sh             # create the GitHub release for the current version
```

- Building the installers needs [NSIS](https://nsis.sourceforge.io) (`winget install NSIS.NSIS` or
  `apt install nsis`) and `zip`, and runs on Linux, macOS, WSL or Git Bash. The .NET 10 SDK signs the Mac program
  from any system; on a Mac the script also signs the whole app bundle.
- To publish a release: add a `## <version>` section to `CHANGELOG.md`, set `<Version>` in `Directory.Build.props`,
  build the installers, then run `publish-release.sh` (needs the [GitHub CLI](https://cli.github.com), signed in
  with `gh auth login`). It creates the `v<version>` release with that changelog section as its notes and the
  installers attached – which is what the app's update check reads.
- The Windows thumbnail handler (`native/IskThumbnail`, C++) is prebuilt in
  `src/ImageSkeletonizer/Assets/native/win-x64`. To rebuild it, install MinGW-w64 and run
  `native/IskThumbnail/build.sh`.

## How it works

1. **Ink detection**: the image is turned to grey (transparency on white), optionally blurred, and split into ink and
   paper (Otsu's method or a manual threshold). Pinholes are filled and specks removed.
2. **Centre lines**: the ink is thinned to a one-pixel skeleton (Zhang–Suen with the Lu–Wang correction, so the tips
   of diagonal strokes aren't eaten away). The skeleton is read as a graph – line ends and junctions are nodes, the
   pixel runs between them are edges – and every skeleton pixel is visited exactly once, so each drawn line becomes
   one path, never two parallel ones. Short branches are pruned relative to the line's width, nearby forks of thick
   crossings are merged, and lines are continued through junctions where they line up.
3. **Clean-up**: loose ends near other lines are snapped onto them, and lines that touch are joined into single cuts.
4. **Dots** are found on the solid core of the ink (blobs about as long as they are wide) and traced around their edge
   with marching squares on the grey levels.
5. **Outline mode** skips steps 2–4 and traces every edge of the ink the same way, between pixels.
6. **Curves**: Taubin smoothing removes pixel stair-steps without shrinking shapes, then Schneider's algorithm fits
   cubic Bézier curves, keeping sharp bends as corners.
7. **Output**: the cuts are ordered to reduce travel and written as SVG in millimetres, with the settings in its
   metadata.

## Project layout

- `src/ImageSkeletonizer.Core` – the engine: image loading, ink detection, thinning, graph tracing, outlines, dots,
  smoothing and curve fitting, snapping and joining, line suggestions, SVG writing and reading, `.isk` projects, the
  update check's logic (no UI dependencies)
- `src/ImageSkeletonizer` – the Avalonia desktop app
- `src/ImageSkeletonizer.Cli` – the command-line tool
- `tests/ImageSkeletonizer.Tests` – xUnit tests
- `installers` – the Windows installer (NSIS), the macOS app bundle files and the build and release scripts
- `native/IskThumbnail` – the Windows Explorer thumbnail handler for `.isk` files
- `docs` – README pictures and the sample drawing
- `CHANGELOG.md` – what changed in each version (also the release notes)

## License

MIT – see [LICENSE](LICENSE).
