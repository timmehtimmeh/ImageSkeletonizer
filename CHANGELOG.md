# Changelog

Each `## <version>` section becomes the notes of that version's GitHub release
(`installers/publish-release.sh`), and the app shows them when it offers an update.

## 1.16.3
- **Linux download**: a single-file program for 64-bit Linux (`ImageSkeletonizer-<version>-Linux-x64.tar.gz`).
- The app and its help describe it for laser cutters and engravers, blade cutters, pen plotters and any cutting or
  engraving software that imports SVG.
- New sample drawing (`docs/sample-drawing.jpg`) and README pictures; the README is rewritten for the current app.

## 1.16.2
- The settings panel is tidier: the four settings sections start folded away (click a title to open one), while the
  **centre line / outline** choice stays visible at the top.

## 1.16.1
- New tracing setting **Join lines that touch into single cuts** (on): as the last step of tracing, lines whose ends
  touch are joined into one cut, smoothest continuation first – the same as **Join all at ends**, automatically, on
  every trace. Unlike Max bend it joins everything that touches, so there are far fewer separate cuts (the sample
  drawing with Max bend 0: 1,152 → 582). Command line: `--no-join-ends` turns it off.

## 1.16.0
- **Outline mode**: under Line tracing, choose **Outline – cut around the edges of the ink** instead of centre lines.
  Every inked shape becomes a closed cut around its outside edge, and every hole in it another closed cut, traced
  between pixels from the grey levels and smoothed like centre lines. Good for stickers, stencils and cut-out shapes.
  Settings that only apply to centre lines are greyed out meanwhile. Command line: `--outline`.

## 1.15.2
- **Join all at ends** works on the whole drawing when nothing is selected: wherever line ends meet, lines are paired
  into single cuts, smoothest continuation first. With a line selected it still joins just that line (or just its
  selected end), which lets you choose a different pairing.
- Hover over the button to preview the joins: each is drawn in green along the joined line through its meeting point.

## 1.15.1
- **Snap ends** no longer moves a junction onto lines it's already connected to a short way off. It used to collapse
  the two forks of a crossing that were linked through a third point, and delete the link between them.
- **Snap ends** now combines two lines whose ends meet (with nothing else ending there) into one cut.
- New **Join at ends** button (J): joins the selected line with the line that continues it most smoothly where their
  ends meet – at the selected end node only, or at both ends.
- Building needs the .NET 10 SDK; Visual Studio 2022 can't build .NET 10 projects (use Visual Studio 2026, Rider, VS
  Code or `dotnet build`).

## 1.15.0
- **Update check**: shortly after it starts and every 6 hours, the app looks for a newer release on GitHub. If there
  is one, it shows what changed in every version since yours and offers to **Update now** (downloads the installer,
  closes the app – asking to save first – and installs it), open the release page, skip that version, or ask later.
- **Help → Check for updates** checks on demand; the update window has the switch for automatic checks.
- On Windows the setup upgrades the installed app in place; on a Mac the new app replaces the old one and starts.

## 1.14.1
- **Snap ends** now also closes gaps between two junctions, such as the two forks a thick crossing leaves behind.
  Line ends that meet at one point count as a single loose end while they only touch each other, and move together
  onto the nearest line or junction, so the lines stay connected.
- Short pieces that would then only double another line (and be cut twice) are removed. The hover preview marks
  them with a red ✕ and counts them.

## 1.14.0
- New **Snap loose ends onto nearby lines** setting (on, 3 px): after every trace, a line end within the distance of
  another line moves onto the closest line, so cuts meet exactly. Ends that meet another line's end join it into one
  cut; an end meeting its own line's other end closes it. Cut-out dots are never snapped to.
- New **Snap ends** button for edited lines. Hover over it to see which ends would move and where.
- Clearer names for two tracing settings: **…or shorter than × half line width** and **Merge forks closer than ×
  half line width**, with a note giving the value in pixels for the open drawing.
- More precise "nearest point on a line" for all line-editing tools.
- Command line: `--snap-ends <px>`.

## 1.13.0
- Runs on .NET 10 (the current long-term-support .NET; .NET 8 support ended in November 2026).

## 1.12.0
- Installers: a Windows setup (per user, no administrator rights, Start menu shortcut, uninstaller) and macOS apps
  for Apple silicon and Intel Macs.
- On macOS, double-clicking a project in Finder opens it in the app.

## 1.11.1
- The help window shows keys as keycaps.

## 1.11.0
- Project files (`.isk`) show a preview of their drawing in Windows Explorer, macOS Finder and Linux file managers.
- The help window has a tab for each topic, searchable across all of them.

## 1.10.0
- Drawn lines join an existing line when they start or end on it.
- Help window explaining every option, the Shift behaviour and shortcuts (F1).
- The hint text under the edit toolbar wraps instead of being cut off.

## 1.9.0
- Dropping a line's end on the middle of another line attaches it there; with Shift held it splits that line and
  continues along it as one cut.

## 1.8.0
- Lines you added survive a re-trace, and the app asks before a settings change replaces your edits.
- Lines whose ends meet are joined into one cut; dragging an end onto another end joins them.
- Tooltips on every setting.

## 1.7.1
- Asks whether to save unsaved changes when closing.

## 1.7.0
- Projects (`.isk`): save the image, the settings and all your edited lines in one file and carry on later.

## 1.0 – 1.6
- Converts line drawings (PNG, JPG, GIF, WebP, BMP) into single-line SVG cut paths: every drawn line becomes one
  path down its middle, with optional smoothing.
- Filled dots (eyes, nostrils) are cut around their outline.
- Node editing with Bézier handles, undo and redo, a draw tool, and suggested lines for parts of the drawing that
  have no cut yet.
- Settings are stored in exported SVGs and can be loaded from them; the last used settings are remembered.
