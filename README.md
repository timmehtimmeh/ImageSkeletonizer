# ImageSkeletonizer

<img src="src/ImageSkeletonizer/Assets/icon.svg" width="96" alt="ImageSkeletonizer icon" align="right" />

Turns greyscale line drawings (PNG, JPG, GIF, WebP or BMP from a tablet, scans, text) into **single-line SVG paths** for a
drag-knife / blade cutter such as the Bambu Lab H2D cutting module. Every drawn line — however thick, and
including lettering — becomes **one** path down its centre, not an outline with two sides.

![screenshot](docs/screenshot.png)

## Features

- Drag & drop an image onto the window, or use **Open…**
- **Projects** (`.isk`): save the image, settings and your edited lines in one file and continue editing later;
  project files show a preview of the drawing in Explorer, Finder and Linux file managers
- Drop an SVG exported earlier to reuse its settings on a new image (see below)
- Opens PNG, JPG, GIF, WebP (lossy, lossless and transparent) and BMP; animated GIFs use their first frame
- Automatic (Otsu) or manual threshold; inverted (light-on-dark) drawings; transparent PNG/GIF/WebP images are composited on white
- Skeletonization to a 1-px centre line (Zhang–Suen with the Lu–Wang correction, so the tips of diagonal
  strokes are not eroded), then graph tracing into continuous strokes
- Crossing lines (X, +, letters like *A*, *B*, *&*) continue straight through the crossing, so they stay
  long continuous cuts instead of being chopped into pieces
- Cleans up thinning artefacts: forks at the ends of thick strokes, small spurs, and pinholes inside strokes
  (which would otherwise become little loops, i.e. doubled cuts)
- Smoothing and curve fitting: Taubin smoothing removes pixel stair-steps without shrinking shapes, then each
  line is fitted with cubic Bézier curves (Schneider's algorithm). Sharp bends are detected and kept as corners.
  The SVG uses real curves (`C` commands), so files stay small and cut smoothly. Line end points stay put.
- **Node editing** of the result, with **undo/redo** (see below)
- **Suggested lines**: hovering near a part of the drawing that has no cut line shows a line traced from the
  drawing's skeleton; one click adds it
- Filled dots (eyes, nostrils, full stops) are cut around their edge. A dot has no line inside it, so
  skeletonizing would shrink it to a point; blobs about as long as they are wide are recognised and their
  outline is traced at sub-pixel precision (marching squares on the grey levels) and fitted with a smooth curve,
  so oval and irregular dots keep their shape. Works even when a dot's soft edge touches a nearby line.
  Optionally cut them as perfect circles instead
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

## Installing

Download the file for your system, or build it yourself (below):

| System | File | |
|---|---|---|
| Windows 10/11, 64-bit | `ImageSkeletonizer-<version>-Windows-Setup.exe` | Installs for your user only (no administrator rights) into `%LOCALAPPDATA%\Programs\ImageSkeletonizer`, with a Start menu shortcut, an optional desktop shortcut, `.isk` thumbnails and double-click, and an entry in **Settings → Apps** to uninstall. Installing a newer version over it upgrades in place. |
| Mac with Apple silicon (M1 and later), macOS 12 or later (14+ recommended) | `ImageSkeletonizer-<version>-macOS-AppleSilicon.zip` | Unzip and drag **ImageSkeletonizer.app** into **Applications**. |
| Intel Mac, macOS 12 or later (14+ recommended) | `ImageSkeletonizer-<version>-macOS-Intel.zip` | Same. |

The downloads aren't signed with a paid Microsoft or Apple certificate, so the first launch needs one extra step:

- **Windows:** SmartScreen may say *"Windows protected your PC"*. Click **More info → Run anyway**.
- **macOS:** open the app once with right-click (or Control-click) → **Open → Open**. On macOS 15 and later, if
  that doesn't offer Open, go to **System Settings → Privacy & Security** and click **Open Anyway** next to
  ImageSkeletonizer. If macOS says the app *"is damaged"*, that's the same quarantine check; clear it in Terminal
  with `xattr -cr /Applications/ImageSkeletonizer.app` and open it again.

Uninstalling keeps your settings (`settings.json`, see below) and of course your projects.

### Building the installers

```bash
installers/build-installers.sh            # both; or --windows / --macos
installers/build-installers.sh --dmg      # on a Mac: also make drag-to-Applications .dmg files
```

This needs the **.NET 10 SDK** (which also signs the macOS program, from any OS),
[NSIS](https://nsis.sourceforge.io) (`makensis`, e.g. `apt install nsis` or `winget install NSIS.NSIS`) for the
Windows installer, and `zip`. It runs on Linux, macOS, WSL or Git Bash and writes to `dist/`. On a Mac it also
seals the app bundle with an ad-hoc signature (`codesign`), which Linux can't do; `installers/macos/make-dmg.sh`
turns an existing `ImageSkeletonizer.app` into a `.dmg`.

## Updates

The app checks GitHub for a newer release about 8 seconds after it starts and every 6 hours. If there is one, it
shows the release notes of every version since yours and offers **Update now** (downloads the installer, closes the
app after asking to save, and installs it), the release page, **Skip this version** or **Later**. **Help → Check for
updates** checks on demand; automatic checks can be switched off in the update window. The check reads
`https://api.github.com/repos/timmehtimmeh/ImageSkeletonizer/releases`, which only works while the repository (or
at least its releases) is public.

### Publishing a release

1. Add a `## <version>` section to `CHANGELOG.md` and set `<Version>` in `Directory.Build.props`.
2. `installers/build-installers.sh` (builds the installers into `dist/`).
3. `installers/publish-release.sh` (needs the [GitHub CLI](https://cli.github.com), signed in with `gh auth login`):
   creates the `v<version>` tag and release, with that changelog section as the notes and the installers attached.
   The update check looks for files ending in `-Windows-Setup.exe`, `-macOS-AppleSilicon.zip` and
   `-macOS-Intel.zip`.

## Building and running

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (on Windows: `winget install Microsoft.DotNet.SDK.10`);
.NET 10 is the current long-term-support release. To work on it in an IDE, use **Visual Studio 2026** (version 18 or
later; Visual Studio 2022 can't target .NET 10), JetBrains Rider or VS Code with the C# extension – or just the
`dotnet` commands below from any terminal. An older SDK fails with *NETSDK1045: The current .NET SDK does not support
targeting .NET 10.0*. The UI uses **Avalonia 11.3.x** (MIT licensed)
with ReactiveUI.

```bash
dotnet run --project src/ImageSkeletonizer -c Release
```

Self-contained Windows build:

```bash
dotnet publish src/ImageSkeletonizer -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

(Use `linux-x64`, `osx-arm64`, etc. for other platforms; for installers see [Building the installers](#building-the-installers).)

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
| Centre line / Outline | **Centre line** (default): each drawn line becomes one cut down its middle. **Outline**: cuts around the edges of the ink instead – each inked shape becomes a closed cut, and each hole in it another (for stickers, stencils, cut-out shapes). In outline mode the centre-line settings (branches, forks, crossings, snapping, dots) don't apply. CLI: `--outline`. |
| Automatic threshold | Picks the ink/paper split with Otsu's method. Turn off to set it manually for faint pencil. |
| Pre-blur | Softens ragged edges before thresholding. Keep at 0 for fine pen lines. |
| Fill holes under | Pinholes inside a stroke smaller than this (px², default 12) are filled so they don't become loops. Lower it if the insides of small letters (*e*, *o*, *P*) get filled in. |
| Prune branches under / …or shorter than × half line width | Removes short side branches that end in a free end: shorter than a fixed length, or shorter than this number × half the line's width (on a 6 px wide line, 2.0 = 6 px). The second part scales with the line, so thick marker forks go without losing short branches on thin lines. |
| Merge forks closer than × half line width | Where thick lines cross, thinning makes two forks a short way apart instead of one crossing. Forks closer than this number × half the line's width (at least 3 px) become one crossing, so lines continue straight through. The app shows what the factor means in pixels for the current drawing. |
| Continue paths straight through crossings / Max bend | At a junction, branches that line up within this angle are joined into one path. |
| Snap loose ends onto nearby lines / within (px) | After every trace, a line end within this distance of another line is moved onto the closest line so the cuts meet exactly; ends that meet another line's end join it into one cut, a junction that only touches its own lines moves as a whole (unless it's already connected to that line a short way off), and two lines whose ends meet with nothing else there become one cut. Default 3 px. **Join all at ends** (J) pairs lines meeting at their ends into single cuts across the whole drawing, smoothest continuation first; with a line selected it joins just that line. Hovering either button previews the result. The **Snap ends** button does the same to edited lines, and hovering it previews which ends move and where. |
| Join lines that touch into single cuts | Last step of tracing (on by default): lines whose ends touch are joined into one cut, smoothest continuation first, ignoring Max bend. CLI: `--no-join-ends` turns it off. |
| Cut dots around their edge | Cut filled dots around their outline instead of losing them. |
| Follow each dot's shape | On: the cut follows the dot's real outline. Off: a perfect circle of the same size. |
| Dot if no longer than × width | How elongated a blob may be and still count as a dot (2.5 accepts round and slightly oval dots). Raise to catch longer ovals; lower if short dashes become circles. |
| Dot cut size | Size of the dot cut relative to the drawn dot (100% = the dot's own size). |
| Smoothing strength | Removes pixel stair-steps before curve fitting. |
| Curve fit tolerance | How far (px) a curve may stray from the traced line. Larger = fewer nodes, smoother curves. |
| Keep corners sharper than | Bends sharper than this angle stay sharp corner nodes; 180 rounds everything. |
| Simplify tolerance | With **Smooth lines** off: the raw centre line as straight segments, thinned out by this tolerance. |
| Output width (mm) | Physical size written to the SVG. |

## Editing paths by hand

After tracing you can fix up any path in the preview before exporting.

| Action | How |
|---|---|
| Select a path | Click it. Its nodes appear: circles are smooth nodes, squares are corners. |
| Show a node's handles | Click the node. Its blue handles (and the facing handles of its neighbours) appear. |
| Move a node | Drag it. Its handles move with it. |
| Join two lines | Drag an end node onto the end of another line (a green ring shows the snap) and let go: they become one line with a corner where they meet. Drop it on the other end of its own line to close the shape. Other nodes dropped on a node snap exactly onto it. |
| Attach to the middle of a line | Drag an end node onto the middle of another line: it attaches exactly there and the two stay separate cuts (the other line is not changed). Hold **Shift** while dropping to *split & continue*: the other line is split there and your line carries on along whichever half continues straightest, as one cut (the other half stays a separate cut). A label next to the cursor shows what will happen. |
| Reshape a curve | Drag a blue handle. On a smooth node the opposite handle turns with it; hold **Alt** to move one handle on its own (the node becomes a corner). |
| Add a node | Double-click on a path. The curve's shape is unchanged. |
| Delete a node | Select it, press **Delete** (or **Delete node**). The curve is refitted across the gap. |
| Delete a path | Select it, press **Shift+Delete** (or **Delete path**). |
| Smooth / corner | **S** / **C**, the **Smooth** / **Corner** buttons, or double-click the node. Making a straight corner smooth pulls out new handles. |
| Add a missing line | With **Suggest missing lines** on, hover near part of the drawing that has no cut line (for example a short mouth line that was pruned as a stray branch). A dashed blue line follows that part of the drawing and connects to the line it grows from; **click** to add it. Works in edit mode (over empty space) and in the draw tool. |
| Draw new lines | Turn on **✎ Draw lines** (or press **D**). **Drag** to draw a freehand line, which is smoothed into curves. Or **click** point to point for straight segments and finish with a double-click, **Enter** or a right-click; you can mix clicks and drags in one line. Starting or ending on the free end of an existing line continues it; starting or ending on the middle of a line attaches exactly to it (hold **Shift** to split that line and continue along it instead). A ring and a label show the snap; ending on your own first point closes the shape. **Backspace** takes back the last point, **Esc** finishes / leaves the tool. |
| Extend a path quickly | In edit mode, select an end node and **Ctrl+click** to add nodes beyond it. With nothing selected, **Ctrl+click** starts a new path. |
| Undo / redo | **Ctrl+Z** / **Ctrl+Y** (or **Ctrl+Shift+Z**), or the toolbar buttons. The tooltip names the step. |
| Pan / zoom / fit | Drag empty space (or use the right/middle button), mouse wheel, double-click empty space. **Esc** deselects. |

### Changing settings after editing

Changing a setting re-traces the drawing and rebuilds the traced lines.

- **Lines you added are kept**: lines drawn with the draw tool, started with Ctrl+click, or accepted from a
  suggestion carry over to the new trace. If the new trace now draws one of them itself (for example after
  lowering *Prune branches*), it is dropped so the cutter doesn't cut it twice; the status bar says so.
- **Changes to traced lines are replaced**: moved nodes, reshaped curves, deleted lines, and lines you joined to
  or extended from a traced line. If you have made such changes, the app asks first (**Re-trace** / **Cancel**).
  Cancel puts the setting back and leaves your lines alone. The question can be switched off with *Don't ask
  again* and back on with **Ask before re-tracing over my edits** at the bottom of the settings panel.
- Either way the re-trace is an undo step, so **Ctrl+Z** brings back the previous settings and lines.

The history holds the last 100 steps and is cleared when a new image is opened. Exported SVGs record how many
manual edits were made (`manualEdits`). Loading settings from such an SVG re-traces with its settings; the hand
edits themselves are not re-applied.

Every option in the app shows an explanation when you hover over it, and **? Help** (or **F1**) opens a
help window with a tab for each topic, searchable across all of them, that explains all options, editing, drawing, joining (including the Shift behaviour),
suggestions, re-tracing, shortcuts and tips.

## Projects: continue editing later

**Save project** (**Ctrl+S**) stores everything about the current job in one `.isk` file:

- the original image, byte for byte
- the settings that produced the lines, and the export size
- every line exactly as it is now: moved nodes, reshaped handles, smooth/corner nodes, deleted lines, lines you
  drew or added from suggestions
- a ready-to-use `cut.svg` of the current cut

Open it again with **Open…** (**Ctrl+O**), by dragging it onto the window, or from the command line, and you are
back where you left off: the lines are restored as saved, not re-traced. (Changing a setting afterwards re-traces
as usual, and **Ctrl+Z** brings the edited lines back.) Once a project has a file name, **Ctrl+S** saves to it
directly; **Save as…** (**Ctrl+Shift+S**) picks a new name. A **•** in the window title means there are unsaved
changes. Closing the app (or **Ctrl+Q**) with unsaved changes asks whether to save them first (**Save**,
**Don't Save** or **Cancel**). The undo history itself is not stored in the file.

The `.isk` file is an ordinary zip archive (`thumbnail.png`, `project.json`, `image/<name>`, `cut.svg`), so the
image and SVG can be pulled out with any unzip tool.

### Thumbnails and file icons

Project files show a preview of their drawing in the file manager. This is set up per user, without
administrator rights:

| System | What you get | How |
|---|---|---|
| **Windows** (x64) | Explorer thumbnails (Medium icons and larger); `.isk` opens in the app on double-click | When the app starts it copies a small thumbnail handler (`native/IskThumbnail`, a C++ COM DLL embedded in the app) to `%LOCALAPPDATA%\ImageSkeletonizer` and registers it under `HKCU\Software\Classes` |
| **macOS** | A Finder icon of the drawing on every saved project | Set with `NSWorkspace setIcon:forFile:` on each save. It is lost when the file is copied to a non-Mac drive, zipped or uploaded; open and save again to restore it |
| **Linux** | Thumbnails in GNOME Files, Nemo, Caja and Thunar (tumbler); `.isk` file type, menu entry and icon | When the app starts it writes a MIME type, `~/.local/share/thumbnailers/imageskeletonizer.thumbnailer` (runs `ImageSkeletonizer --thumbnail in out size`), a `.desktop` entry and icons under `~/.local/share` |

Notes:

- On GNOME, thumbnailers run in a sandbox that can only see system folders, so the app has to be installed under
  `/usr` (for example `/usr/local/bin`) for previews to appear there. KDE Dolphin doesn't use freedesktop
  thumbnailers.
- Projects saved before v1.11 have no stored preview; open and save them once (Linux renders them from the image
  anyway).
- `ImageSkeletonizer --unregister-file-type` removes the registration and stops the app re-adding it;
  `--register-file-type` turns it back on.
- The Windows handler is prebuilt in `src/ImageSkeletonizer/Assets/native/win-x64`. To rebuild it you need
  MinGW-w64 (`apt install g++-mingw-w64-x86-64`, or MSYS2 on Windows) and run `native/IskThumbnail/build.sh`.

## Remembered settings

The app remembers your settings between sessions: everything in the settings panel, the output width and line
width, the preview checkboxes, **Suggest missing lines**, the window size and position, and the folder you last
opened an image from. They are saved automatically a moment after each change (and when the window closes) to:

- Windows: `%APPDATA%\ImageSkeletonizer\settings.json`
- Linux: `~/.config/ImageSkeletonizer/settings.json`
- macOS: `~/.config/ImageSkeletonizer/settings.json` (.NET uses the same location as on Linux, not `~/Library`)

The remembered output width is used for the first image you open; later images start at their 96 dpi size as
before. **Reset to defaults** resets the processing settings (and that is remembered too). Delete the file to
start completely fresh.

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
    <isk:vector minSpurLength="8" spurWidthFactor="2" ... smooth="true" smoothPasses="6" fitTolerance="1" cornerAngle="60" />
    <isk:svg widthMm="120" strokeWidthMm="0.2" decimals="2" />
    <isk:result paths="30" closedPaths="2" nodes="178" manualEdits="3" />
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

- `src/ImageSkeletonizer.Core` — image loading, thresholding, thinning, graph tracing, smoothing, Bézier fitting and editing operations, line suggestions, SVG writer, `.isk` project files (no UI dependencies)
- `src/ImageSkeletonizer` — Avalonia desktop app
- `src/ImageSkeletonizer.Cli` — command-line front end
- `installers` — Windows installer (NSIS script), macOS app bundle files (`Info.plist`, icon) and the build scripts
- `native/IskThumbnail` — Windows Explorer thumbnail handler for `.isk` files (C++, WIC); its zip lookup (`IskZip.h`) has a native test, `test_zip.cpp`
- `tests/ImageSkeletonizer.Tests` — xUnit tests that check every line, crossing and ring comes out as the expected number of single paths

## License

MIT — see [LICENSE](LICENSE).
