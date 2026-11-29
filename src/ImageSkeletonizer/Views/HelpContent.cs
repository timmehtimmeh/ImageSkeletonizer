namespace ImageSkeletonizer.Views;

/// <summary>The text of the Help window: sections of (term, explanation) entries.</summary>
public static class HelpContent
{
    public sealed record Entry(string Term, string Text);

    public sealed record Section(string Title, string? Intro, IReadOnlyList<Entry> Entries)
    {
        /// <summary>Short label for the section's tab.</summary>
        public string Tab { get; init; } = Title;
    }

    private static readonly Dictionary<string, string> TabNames = new()
    {
        ["Settings: 1 · Ink detection"] = "Ink detection",
        ["Settings: 2 · Line tracing"] = "Line tracing",
        ["Settings: 3 · Smoothing & curves"] = "Smoothing & curves",
        ["Settings: 4 · SVG export"] = "SVG export",
        ["Joining lines by dragging a node"] = "Joining lines",
        ["Drawing new lines"] = "Drawing lines",
        ["Changing settings after editing"] = "Re-tracing after edits",
        ["Undo and redo"] = "Undo & redo",
        ["Keyboard and mouse"] = "Keyboard & mouse",
    };

    public static IReadOnlyList<Section> Sections { get; } = WithTabs(new List<Section>
    {
        new("Getting started",
            "ImageSkeletonizer turns line drawings into SVG paths for laser cutters and engravers, blade cutters, pen plotters, or any cutting or engraving software that imports SVG. Every drawn line, however thick, becomes one path down its middle, so the machine cuts or engraves it once instead of going round both sides – or, in outline mode, a closed path around the edges of the ink.",
            new List<Entry>
            {
                new("1. Open a drawing", "Click Open… (Ctrl+O) or drag a PNG, JPG, GIF, WebP or BMP onto the window. Transparent backgrounds count as white paper; an animated GIF uses its first frame."),
                new("2. Check the lines", "The coloured lines are the cuts. Each colour is one separate cut; a green ring marks where a cut starts and a red dot where it ends. The status bar shows how many cuts and nodes there are."),
                new("3. Adjust", "Change the settings on the left (the preview updates by itself), then fix individual lines with the editing tools: move, add or delete nodes, draw lines, join lines, or add suggested lines."),
                new("4. Export or save", "Export SVG… writes the cut for your cutter, sized in millimetres. Save project keeps the image, settings and your edits so you can carry on later."),
                new("The settings panel", "At the top, choose what to cut: centre lines or outlines. The settings below are grouped into four sections that start folded away; click a section's title to open or close it. Ask before re-tracing and Reset to defaults are always shown at the bottom."),
            }),

        new("Files", null, new List<Entry>
        {
            new("Open… (Ctrl+O)", "Opens a drawing or a saved project (.isk). You can also drag a file onto the window or pass it on the command line."),
            new("Save project (Ctrl+S)", "Saves everything about the current job in one .isk file: the original image, the settings, every line exactly as edited (moved nodes, reshaped curves, deleted, drawn, joined and suggested lines) and a ready-made cut.svg. Opening it later restores the lines as saved; nothing is re-traced. Once the project has a name, Ctrl+S saves straight to it."),
            new("Save as… (Ctrl+Shift+S)", "Saves the project under a new name."),
            new("• in the window title", "There are changes that have not been saved to the project yet."),
            new("Export SVG…", "Saves the cut as an SVG sized in millimetres (see SVG export below), one path per cut. The settings that produced it are stored inside the SVG."),
            new("Load settings…", "Reads the settings stored in an SVG exported by this app (you can also drag the SVG onto the window). Only the settings are loaded, never the SVG's lines. With an image open it is re-traced with them; otherwise they are used for the next image. Dropping an image and an SVG together opens the image with the SVG's settings."),
            new(".isk files", "A project is an ordinary zip file (project.json, image/…, cut.svg), so any unzip tool can take the image or the SVG out of it."),
            new("Closing with unsaved changes", "Closing the window (or Ctrl+Q) asks Save / Don't Save / Cancel. Save only closes if the save succeeds."),
            new("Remembered settings", "Your settings, the display options, the window size and position and the last folder are remembered between sessions automatically (settings.json in %APPDATA%\\ImageSkeletonizer on Windows, ~/.config/ImageSkeletonizer on Linux and macOS). Delete that file to start fresh."),
        }),

        new("Updates", "Image Skeletonizer can look for new versions on GitHub (timmehtimmeh/ImageSkeletonizer → Releases).", new List<Entry>
        {
            new("Automatic check", "About 8 seconds after the app starts, and every 6 hours while it runs, it asks GitHub whether there's a newer release. If there isn't (or it can't reach GitHub), you won't hear about it."),
            new("The update window", "Shows what changed in every version since yours, newest first. Update now downloads the installer, closes the app (asking to save your work first) and installs the new version: on Windows the setup upgrades the installed app in place, on a Mac the new app replaces the old one and starts. On Linux, Download page opens the release in your browser."),
            new("Skip this version / Later", "Skip this version: that version isn't offered again (a newer one still is). Later: asked again next time the app starts."),
            new("Check for updates", "The button at the top of this help window checks right away and tells you the result, including for a version you skipped."),
            new("Turning it off", "Untick Check for updates automatically in the update window (it appears with the result of Check for updates)."),
            new("Private repository", "GitHub hides the releases of a private repository from the app, so while the repository is private the check finds nothing."),
        }),

        new("Thumbnails & file icons", "Project files show a preview of their drawing in the file manager. This is set up for your user account only; no administrator rights are needed.", new List<Entry>
        {
            new("Windows", "When the app starts it registers .isk files for your account: Explorer shows the drawing as the file's thumbnail (Medium icons or larger), and double-clicking a project opens it in Image Skeletonizer. A small thumbnail helper is kept in %LOCALAPPDATA%\\ImageSkeletonizer. Works with 64-bit Intel/AMD Windows."),
            new("macOS", "Every project you save gets a Finder icon showing its drawing. The icon stays with the file on Mac disks but is lost when the file is copied to a non-Mac drive, zipped or uploaded; open and save it again to bring it back."),
            new("Linux", "When the app starts it adds an .isk file type, a thumbnailer, a menu entry and icons under ~/.local/share. GNOME Files, Nemo, Caja and Thunar (with tumbler) then show previews. GNOME runs thumbnailers in a sandbox that only sees system folders, so there the app must live under /usr (for example /usr/local/bin). KDE Dolphin doesn't use these thumbnailers."),
            new("Projects from before v1.11", "They have no stored preview. Open and save them once to add it (Linux renders them from the image anyway)."),
            new("Turning it off", "Run the app once with --unregister-file-type to remove the registration and stop it coming back; --register-file-type turns it on again."),
        }),

        new("Viewing", null, new List<Entry>
        {
            new("Zoom", "Mouse wheel, centred on the pointer."),
            new("Pan", "Drag empty space, or drag with the right or middle mouse button anywhere."),
            new("Fit", "The Fit button or double-click empty space shows the whole drawing."),
            new("Original", "Shows your drawing behind the cut lines (faded while the lines are shown)."),
            new("Ink mask", "Shows which pixels count as ink after thresholding (blue). Useful when tuning ink detection."),
            new("Skeleton px", "Shows the one-pixel centre line the cut lines are traced from (red)."),
            new("Paths", "Shows the cut lines. Editing and suggestions only work while they are shown."),
            new("Color paths", "Gives each cut its own colour so you can see where one cut ends and the next begins."),
            new("Start/end", "Marks where each cut starts (green ring) and ends (red dot). Closed shapes only have a start."),
            new("Status bar", "Image size, the threshold used, the number of cuts and nodes, manual edits, timings and messages about what just happened."),
        }),

        new("Settings: 1 · Ink detection", "Decides which pixels are ink. The Ink mask view shows the result.", new List<Entry>
        {
            new("Automatic threshold (Otsu)", "Picks the split between ink and paper automatically. Turn it off to set the threshold yourself, for example for faint pencil."),
            new("Threshold (0–255)", "Pixels darker than this count as ink (0 = black, 255 = white). Only used when the automatic threshold is off."),
            new("Light lines on dark background", "Treats light pixels as ink, for white-on-black drawings."),
            new("Pre-blur (px)", "Blurs the image slightly before deciding what is ink. Smooths ragged or noisy edges; keep it at 0 for fine pen lines (it can make thin lines disappear)."),
            new("Fill holes under (px²)", "Pinholes inside a stroke smaller than this area are filled, so they don't become tiny loops (double cuts). Lower it if the insides of small letters (e, o, P) get filled in."),
            new("Ignore specks under (px²)", "Ink blobs smaller than this are ignored (dust, stray pixels). Lower it if tiny deliberate dots disappear."),
        }),

        new("Settings: 2 · Line tracing", "Turns the ink into centre lines and decides how they connect – or, in outline mode, cuts around the ink instead.", new List<Entry>
        {
            new("Centre line / Outline", "Centre line (the default) makes each drawn line, letter or stroke a single cut down its middle. Outline cuts around the edges of the ink instead: every inked shape becomes a closed cut around its outside, and every hole in it (the inside of an o or a loop) another closed cut – for cutting the drawing out as shapes, such as stickers or stencils. In outline mode the settings for branches, forks, crossings, snapping and dots don't apply and are greyed out, and suggested lines are off. Ink detection, smoothing (Smooth, Fit tolerance, Corner angle), Drop paths under and the export settings still apply."),
            new("Prune branches under (px)", "Removes side branches shorter than this that end in a loose end. Thinning leaves these little forks at line ends and corners. A short real line that gets removed can be brought back with a suggested line."),
            new("…or shorter than × half line width", "Also removes side branches shorter than this number × half the line's width where the branch starts. Because it scales with the line, it cleans up the bigger forks on thick marker lines without eating short real branches on thin pen lines. Example: on a 6 px wide line, 2.0 removes forks up to 6 px long. The hint under the setting works this out for your drawing."),
            new("Merge forks closer than × half line width", "Where two thick lines cross, thinning doesn't make one crossing point but two forks a short way apart, joined by a tiny link. Forks closer together than this number × half the line's width (and never less than 3 px) are merged into one crossing, so each line carries straight on through it instead of being cut into pieces. Example: on a 6 px wide line, 2.0 merges forks up to 6 px apart. 0 = never merge."),
            new("Continue paths straight through crossings", "At a junction, a cut carries on along the branch that continues most straight, so crossing lines (X, +, letters) stay long continuous cuts instead of being cut into pieces."),
            new("Max bend to continue (°)", "Branches are only continued through a junction if the direction changes by less than this angle."),
            new("Snap loose ends onto nearby lines", "After tracing, a line end that stops just short of (or just past) another line is moved onto the closest line, so the two cuts meet exactly instead of leaving a tiny gap or overlap. If it's within reach of several lines, it goes to the closest. If it meets another line near that line's end, the two become one cut; if it meets the other end of its own line, the line is closed. A junction where several line ends meet counts as one loose end when it only touches those lines: the whole junction moves, so the lines stay connected. Lines it is already connected to a short way off (for example through a nearby fork) are left out, so a shape that's joined up isn't short-circuited. Where exactly two line ends meet and nothing else, the two lines are combined into one cut. Small cut-out dots are never snapped to. Applied to every new trace and every time you change a setting."),
            new("Snap ends within (px)", "How close (in image pixels) an end must be to another line to be snapped. The Snap ends button uses the same distance, also when automatic snapping is off. 2–4 px suits most pen drawings; larger values start pulling apart lines that only nearly touch on purpose."),
            new("Join lines that touch into single cuts", "The last step of tracing (on by default): wherever line ends touch, the lines are joined into one cut, each with the line that carries on most smoothly – the same as the Join all at ends button. Unlike Max bend, it joins everything that touches, even round sharp corners, so the cutter makes fewer, longer cuts. At a point where three lines end, the two that line up best become one and the third stays separate."),
            new("Drop paths under (px)", "Cut lines shorter than this are left out."),
            new("Optimize cut order", "Reorders and reverses the cuts so the cutter travels less between them."),
            new("Cut dots around their edge", "Filled dots (eyes, nostrils, full stops) have no centre line and would disappear. With this on they are cut around their edge instead, even when a dot's soft edge touches a nearby line."),
            new("Follow each dot's shape", "On: the cut follows the dot's real outline (ovals, teardrops). Off: a perfect circle of the same size."),
            new("Dot if no longer than × width", "A blob counts as a dot if its centre line is no longer than this many times its thickness. Raise it to catch longer ovals; lower it if short dashes turn into dots."),
            new("Dot cut size (% of dot)", "Size of the cut around each dot compared with the drawn dot (100 % = its own size)."),
        }),

        new("Settings: 3 · Smoothing & curves", null, new List<Entry>
        {
            new("Smooth lines (fit curves)", "Smooths out pixel stair-steps and fits each line with smooth curves: few nodes and clean cuts. Off: straight segments along the raw centre line."),
            new("Smoothing strength", "How strongly the stair-steps are smoothed before the curves are fitted."),
            new("Curve fit tolerance (px)", "How far a curve may stray from the traced line. Larger = fewer nodes and smoother curves; smaller = follows the drawing more closely."),
            new("Keep corners sharper than (°)", "Bends sharper than this angle stay sharp corner nodes; gentler bends are rounded. Lower it to keep more corners; 180 rounds everything."),
            new("Simplify tolerance (px)", "Only with smoothing off: drops points that lie within this distance of a straight line."),
        }),

        new("Settings: 4 · SVG export", null, new List<Entry>
        {
            new("Output width (mm)", "Physical width of the exported SVG. The height follows from the image's proportions. A new image starts at its size at 96 dpi (at most 300 mm); the first image after starting the app uses the width you used last time."),
            new("Output height (mm)", "Shown for information: set by the width and the image's proportions."),
            new("Line width in file (mm)", "Line thickness written into the SVG. It only changes how the file looks; the cutter follows the centre of each line."),
            new("Ask before re-tracing over my edits", "When on, changing a setting asks before it replaces changes you made to traced lines (see “Changing settings after editing”)."),
            new("Reset to defaults", "Puts all processing settings back to their defaults (the output size is kept)."),
        }),

        new("Editing lines", "Click a line to edit it. Its nodes appear: circles are smooth nodes (the curve flows through), squares are corners.", new List<Entry>
        {
            new("Select a line", "Click it. Esc deselects."),
            new("Select a node", "Click it. Its blue handles appear (and the facing handles of its neighbours)."),
            new("Move a node", "Drag it; its handles move with it."),
            new("Reshape a curve", "Drag a blue handle. On a smooth node the opposite handle turns with it. Hold Alt (Option on a Mac) to move one handle on its own; the node becomes a corner."),
            new("Add a node", "Double-click on a line. The shape doesn't change."),
            new("Delete a node", "Select it and press Delete or Backspace (or Delete node). The curve is refitted across the gap."),
            new("Delete a line", "Select it and press Shift+Delete (or Delete path)."),
            new("Smooth / corner", "Press [[S]] or [[C]], use the Smooth / Corner buttons, or double-click the node. Making a straight corner smooth pulls out new handles."),
            new("Snap ends (button)", "Moves loose ends that are within the snap distance of another line onto the closest line, including on lines you have edited or drawn. Hover over the button first: orange rings show each end that would move, with a line to where it goes (purple: onto the line, green: joins another line's end), green rings mark lines meeting end to end that become one cut, and a red ✕ marks a doubled-up piece that would be removed; the bar at the bottom counts them. One click, one undo step."),
            new("Join all at ends / Join at ends (J)", "Where line ends meet, makes lines into single cuts, pairing each line with the one that carries on most smoothly (at a T, the two that line up best join and the third stays separate). With nothing selected the button reads Join all at ends and works on the whole drawing; with a line selected it reads Join at ends and joins just that line, at both ends, or only at its selected end node – use this to choose a different pairing than the smoothest. Hover over the button to see the joins in green, drawn along the joined lines. Useful where Max bend is low and lines stop at every junction."),
            new("Extend a line quickly", "Select an end node and Ctrl+click beyond it to add straight segments. With nothing selected, Ctrl+click starts a new line."),
        }),

        new("Joining lines by dragging a node", "While you drag, a ring shows where the node will land and a label next to the pointer says what will happen. The whole drag is one undo step.", new List<Entry>
        {
            new("End onto another line's end", "Join lines: the two become one cut with a corner where they meet."),
            new("End onto its own line's other end", "Close shape: the line becomes a closed loop."),
            new("End onto the middle of another line", "Attach: the end sits exactly on the other line, so they meet with no gap or overlap. They stay two separate cuts and the other line is not changed."),
            new("…while holding Shift", "Split & continue (orange ring): the other line is split where you drop, and your line carries on along whichever half continues straightest, as one cut. The other half stays a separate cut. A closed shape is used up completely. You can press or release Shift during the drag; the label updates."),
            new("A middle node onto a node", "Snaps exactly onto that node; the lines are not joined."),
            new("Why not one cut at a T?", "A cut is one continuous stroke, so a line meeting the middle of another (a T) always needs two cuts. Split & continue makes the main stroke flow through the junction."),
        }),

        new("Drawing new lines", "Turn on ✎ Draw lines (or press [[D]]).", new List<Entry>
        {
            new("Freehand", "Drag to draw. The stroke is smoothed into curves as soon as you let go; a single stroke is a complete line."),
            new("Point to point", "Click to place points (straight segments). Finish with a double-click, Enter or a right-click. You can mix clicks and drags in one line."),
            new("Start or end on a line's end", "The new line continues that line, as one cut."),
            new("Start or end on the middle of a line", "The new line attaches exactly to it (two cuts that meet precisely). Hold Shift when you start or finish there to split that line and continue along it instead."),
            new("Close a shape", "Click your first point again."),
            new("Take back a point", "Backspace, Delete or Ctrl+Z while drawing removes the last point."),
            new("Stop drawing", "Esc finishes the line being drawn; Esc again (or [[D]]) leaves the tool. Right-drag or middle-drag pans while drawing."),
            new("A label shows what will happen", "Near a line, a ring and label show Continue this line / Join lines / Attach to line / Split & continue / Close shape before you click."),
        }),

        new("Suggested lines", "Sometimes part of the drawing gets no cut line: a short branch (like a mouth line off a snout) removed by pruning, a line running close beside another, or a line you deleted.", new List<Entry>
        {
            new("Use", "Hover near the part with no line: a dashed blue line follows it, joined to the line it grows from, with “Click to add this line”. Click to add it (one undo step)."),
            new("Where it works", "In normal editing over empty space (not over an existing line), and in the draw tool (a click adds the suggestion; dragging still draws freehand)."),
            new("Switch off", "Untick Suggest missing lines in the edit toolbar."),
        }),

        new("Changing settings after editing", "Changing a setting re-traces the drawing and rebuilds the traced lines.", new List<Entry>
        {
            new("Lines you added are kept", "Lines drawn with the draw tool, started with Ctrl+click, or added from suggestions carry over to the new trace. If the new trace now draws one of them itself, it is dropped so the cutter doesn't cut it twice (the status bar says so)."),
            new("Changes to traced lines are replaced", "Moved nodes, reshaped curves, deleted lines, and lines you joined to, extended from or split & continued into a traced line belong to the traced lines and are rebuilt. If you have made such changes, the app asks first: Re-trace, or Cancel (which puts the setting back)."),
            new("Attaching doesn't count", "Attaching a line to the middle of a traced line leaves the traced line untouched, so it is not an edit to it."),
            new("Undo it", "A re-trace is an undo step: Ctrl+Z brings back the previous settings and lines."),
        }),

        new("Undo and redo", null, new List<Entry>
        {
            new("Undo / redo", "Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z), or the ↶ / ↷ buttons. Hovering a button shows which step it will undo or redo."),
            new("What is covered", "Every edit and every settings change (which restores both the settings and the lines). The history keeps 100 steps, is cleared when another image or project is opened, and is not stored in project files."),
        }),

        new("Keyboard and mouse", "On a Mac use Cmd instead of Ctrl and Option instead of Alt.", new List<Entry>
        {
            new("Ctrl+O / Ctrl+S / Ctrl+Shift+S", "Open / Save project / Save as."),
            new("Ctrl+Q", "Quit (asks about unsaved changes)."),
            new("Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z", "Undo / redo / redo. While drawing, Ctrl+Z removes the last point."),
            new("F1", "Open this help."),
            new("[[D]]", "Draw tool on/off."),
            new("Delete, Backspace", "Delete the selected node (while drawing: remove the last point)."),
            new("Shift+Delete", "Delete the selected line."),
            new("[[J]]", "Join at ends: the selected line (or its selected end) with the line that continues it; with nothing selected, all lines meeting end to end across the drawing."),
            new("[[S]] / [[C]]", "Make the selected node smooth / a corner."),
            new("Esc", "Deselect; in the draw tool finish the line, then leave the tool."),
            new("Enter", "Finish the line being drawn."),
            new("Double-click", "On a line: add a node. On a node: smooth ⇄ corner. On empty space: fit to view. In the draw tool: finish the line."),
            new("Ctrl+click", "Extend the selected end node, or start a new line."),
            new("Alt+drag a handle", "Move one handle on its own (makes a corner)."),
            new("Shift while dropping / starting / finishing", "Split & continue instead of attach."),
            new("Mouse wheel / right- or middle-drag", "Zoom / pan."),
        }),

        new("Tips", null, new List<Entry>
        {
            new("Faint pencil missing", "Turn off Automatic threshold and raise Threshold until the Ink mask covers the lines."),
            new("Forks at the ends of thick lines", "Raise “…or shorter than × half line width”."),
            new("Crossing lines broken into pieces", "Make sure Continue paths straight through crossings is on; raise Merge forks or Max bend if needed."),
            new("Insides of small letters filled", "Lower Fill holes under."),
            new("Too many nodes / wobbly curves", "Raise Curve fit tolerance or Smoothing strength."),
            new("Corners rounded off", "Lower Keep corners sharper than."),
            new("Short dashes turned into dots", "Lower Dot if no longer than × width."),
            new("A short line is missing", "Hover over it for a suggested line, or lower Prune branches under."),
            new("Thin lines disappear", "Set Pre-blur to 0 and check Ignore specks under."),
        }),
    });

    private static List<Section> WithTabs(List<Section> sections) =>
        sections.Select(s => TabNames.TryGetValue(s.Title, out var t) ? s with { Tab = t } : s).ToList();
}
