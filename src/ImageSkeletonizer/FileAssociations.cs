using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using ImageSkeletonizer.Core;
using Microsoft.Win32;
using SkiaSharp;

namespace ImageSkeletonizer;

/// <summary>
/// Makes project files (.isk) show a preview of their image in the file manager. Everything is per user; nothing
/// needs administrator rights.
/// <list type="bullet">
/// <item><b>Windows:</b> an Explorer thumbnail handler (native/IskThumbnail, embedded in the app) is extracted to
/// %LOCALAPPDATA%\ImageSkeletonizer and registered under HKCU\Software\Classes, together with the .isk file type
/// (icon, "open with ImageSkeletonizer").</item>
/// <item><b>Linux:</b> a MIME type, a freedesktop thumbnailer that runs <c>ImageSkeletonizer --thumbnail</c>, a
/// desktop entry and icons are written under ~/.local/share.</item>
/// <item><b>macOS:</b> nothing to register; every saved project gets a custom Finder icon instead
/// (<see cref="ApplyFileIcon"/>).</item>
/// </list>
/// </summary>
public static class FileAssociations
{
    public const string ProgId = "ImageSkeletonizer.Project";
    public const string MimeType = "application/x-imageskeletonizer-project";
    public const string HandlerClsid = "{7FE9A0C3-3E02-4C0A-A954-6203FD056742}";
    private const string ThumbnailProviderShellEx = "{e357fccd-a995-4576-b01f-234630154e96}";
    private const string TypeName = "ImageSkeletonizer project";

    /// <summary>Registers the file type if the user hasn't turned it off. Safe to call on every start.</summary>
    public static void EnsureRegistered()
    {
        try
        {
            if (OperatingSystem.IsWindows()) RegisterWindows();
            else if (OperatingSystem.IsLinux()) RegisterLinux();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"File type registration failed: {ex.Message}");
        }
    }

    /// <summary>Removes everything <see cref="EnsureRegistered"/> added. Returns a short report.</summary>
    public static string Unregister()
    {
        if (OperatingSystem.IsWindows()) return UnregisterWindows();
        if (OperatingSystem.IsLinux()) return UnregisterLinux();
        return "Nothing is registered on this system.";
    }

    // ------------------------------------------------------------------------------------------- Windows

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows()
    {
        // Only x64 Explorer can load the bundled handler.
        if (RuntimeInformation.OSArchitecture != Architecture.X64) return;
        var dll = ExtractHandlerDll();
        var exe = Environment.ProcessPath;
        bool changed = false;

        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");

        // The handler COM class.
        using (var clsid = classes.CreateSubKey($@"CLSID\{HandlerClsid}"))
        {
            changed |= Set(clsid, null, "ImageSkeletonizer project thumbnail handler");
            using var inproc = clsid.CreateSubKey("InprocServer32");
            changed |= Set(inproc, null, dll);
            changed |= Set(inproc, "ThreadingModel", "Apartment");
        }

        // .isk -> our ProgID (only if it isn't claimed by something else).
        using (var ext = classes.CreateSubKey(SkeletonProject.Extension))
        {
            var current = ext.GetValue(null) as string;
            if (string.IsNullOrEmpty(current)) changed |= Set(ext, null, ProgId);
            changed |= Set(ext, "Content Type", MimeType);
            changed |= Set(ext, "PerceivedType", "document");
            using var shellEx = ext.CreateSubKey($@"ShellEx\{ThumbnailProviderShellEx}");
            changed |= Set(shellEx, null, HandlerClsid);
        }

        using (var prog = classes.CreateSubKey(ProgId))
        {
            changed |= Set(prog, null, TypeName);
            using (var shellEx = prog.CreateSubKey($@"ShellEx\{ThumbnailProviderShellEx}"))
                changed |= Set(shellEx, null, HandlerClsid);
            if (exe != null && Path.GetFileNameWithoutExtension(exe) != "dotnet")
            {
                using (var icon = prog.CreateSubKey("DefaultIcon")) changed |= Set(icon, null, $"\"{exe}\",0");
                using (var cmd = prog.CreateSubKey(@"shell\open\command")) changed |= Set(cmd, null, $"\"{exe}\" \"%1\"");
            }
        }

        if (changed) SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [SupportedOSPlatform("windows")]
    private static string UnregisterWindows()
    {
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        classes.DeleteSubKeyTree($@"CLSID\{HandlerClsid}", false);
        classes.DeleteSubKeyTree(ProgId, false);
        using (var ext = classes.OpenSubKey(SkeletonProject.Extension, true))
        {
            if (ext != null)
            {
                ext.DeleteSubKeyTree($@"ShellEx\{ThumbnailProviderShellEx}", false);
                if (ext.GetValue(null) as string == ProgId) ext.DeleteValue("", false);
            }
        }
        using (var ext = classes.OpenSubKey(SkeletonProject.Extension))
        {
            if (ext != null && ext.ValueCount <= 2 && ext.SubKeyCount <= 1)
                classes.DeleteSubKeyTree(SkeletonProject.Extension, false);
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        foreach (var f in OldHandlerDlls(null)) TryDelete(f);
        return "Removed the .isk file type and thumbnail handler from the registry (HKCU).";
    }

    [SupportedOSPlatform("windows")]
    private static bool Set(RegistryKey key, string? name, string value)
    {
        if (key.GetValue(name) as string == value) return false;
        key.SetValue(name, value);
        return true;
    }

    private static string HandlerFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "ImageSkeletonizer");

    /// <summary>
    /// Writes the embedded handler to a file named after its content hash. A new version gets a new name, because
    /// Explorer keeps the old one loaded (and locked) until it restarts.
    /// </summary>
    private static string ExtractHandlerDll()
    {
        var bytes = Resource("IskThumbnail.dll") ?? throw new InvalidOperationException("handler not embedded");
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant();
        Directory.CreateDirectory(HandlerFolder);
        var path = Path.Combine(HandlerFolder, $"IskThumbnail-{hash}.dll");
        if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, true);
        }
        foreach (var f in OldHandlerDlls(path)) TryDelete(f); // fails harmlessly while Explorer still has it loaded
        return path;
    }

    private static IEnumerable<string> OldHandlerDlls(string? keep) =>
        Directory.Exists(HandlerFolder)
            ? Directory.GetFiles(HandlerFolder, "IskThumbnail-*.dll").Where(f => !string.Equals(f, keep, StringComparison.OrdinalIgnoreCase))
            : Enumerable.Empty<string>();

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    // ------------------------------------------------------------------------------------------- Linux

    private static string DataHome
    {
        get
        {
            var x = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            return !string.IsNullOrEmpty(x) ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }
    }

    private static string MimeIconName => MimeType.Replace('/', '-');
    private static string LinuxMimeXml => Path.Combine(DataHome, "mime", "packages", "imageskeletonizer.xml");
    private static string LinuxThumbnailer => Path.Combine(DataHome, "thumbnailers", "imageskeletonizer.thumbnailer");
    private static string LinuxDesktop => Path.Combine(DataHome, "applications", "imageskeletonizer.desktop");
    private static string LinuxAppIcon => Path.Combine(DataHome, "icons", "hicolor", "256x256", "apps", "imageskeletonizer.png");
    private static string LinuxMimeIcon => Path.Combine(DataHome, "icons", "hicolor", "256x256", "mimetypes", MimeIconName + ".png");

    /// <summary>The command that starts this app, quoted for a desktop-entry Exec line.</summary>
    private static string? LinuxCommand()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return null;
        static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$") + "\"";
        if (Path.GetFileNameWithoutExtension(exe) == "dotnet") // started as `dotnet ImageSkeletonizer.dll`
            return $"{Q(exe)} {Q(Path.Combine(AppContext.BaseDirectory, "ImageSkeletonizer.dll"))}";
        return Q(exe);
    }

    private static void RegisterLinux()
    {
        var cmd = LinuxCommand();
        if (cmd == null) return;
        var ext = SkeletonProject.Extension.TrimStart('.');

        bool mimeChanged = WriteIfChanged(LinuxMimeXml, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">
              <mime-type type="{MimeType}">
                <comment>{TypeName}</comment>
                <sub-class-of type="application/zip"/>
                <glob pattern="*.{ext}" weight="60"/>
                <icon name="{MimeIconName}"/>
              </mime-type>
            </mime-info>

            """);

        WriteIfChanged(LinuxThumbnailer, $"""
            [Thumbnailer Entry]
            Exec={cmd} --thumbnail %i %o %s
            MimeType={MimeType};

            """);

        bool desktopChanged = WriteIfChanged(LinuxDesktop, $"""
            [Desktop Entry]
            Type=Application
            Name=ImageSkeletonizer
            Comment=Turn line drawings into single-line SVG cut paths
            Exec={cmd} %F
            Icon=imageskeletonizer
            Terminal=false
            Categories=Graphics;VectorGraphics;
            MimeType={MimeType};image/png;image/jpeg;image/gif;image/webp;

            """);

        var icon = Resource("icon-256.png");
        bool iconChanged = false;
        if (icon != null)
        {
            iconChanged |= WriteIfChanged(LinuxAppIcon, icon);
            iconChanged |= WriteIfChanged(LinuxMimeIcon, icon);
        }

        if (mimeChanged) Run("update-mime-database", Path.Combine(DataHome, "mime"));
        if (desktopChanged) Run("update-desktop-database", Path.Combine(DataHome, "applications"));
        if (iconChanged) Run("gtk-update-icon-cache", "-f", "-t", Path.Combine(DataHome, "icons", "hicolor"));
    }

    private static string UnregisterLinux()
    {
        foreach (var f in new[] { LinuxMimeXml, LinuxThumbnailer, LinuxDesktop, LinuxAppIcon, LinuxMimeIcon }) TryDelete(f);
        Run("update-mime-database", Path.Combine(DataHome, "mime"));
        Run("update-desktop-database", Path.Combine(DataHome, "applications"));
        return $"Removed the .isk MIME type, thumbnailer, desktop entry and icons from {DataHome}.";
    }

    private static bool WriteIfChanged(string path, string text) => WriteIfChanged(path, Encoding.UTF8.GetBytes(text));

    private static bool WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return true;
    }

    private static void Run(string tool, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            p?.WaitForExit(15000);
        }
        catch
        {
            // tool not installed: the desktop picks the files up on next login anyway
        }
    }

    // ------------------------------------------------------------------------------------------- macOS

    /// <summary>
    /// Gives a saved project a Finder icon showing its drawing (macOS only; no-op elsewhere). The icon travels with
    /// the file on Mac disks but is dropped when the file is copied to non-Apple file systems or uploaded.
    /// </summary>
    public static void ApplyFileIcon(string projectPath, byte[] imageBytes)
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var png = RenderFileIcon(imageBytes, 512);
            if (png != null) MacIcon.SetFileIcon(projectPath, png);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Could not set Finder icon: {ex.Message}");
        }
    }

    /// <summary>A square icon: the drawing on a white page, with a small app badge in the corner.</summary>
    public static byte[]? RenderFileIcon(byte[] imageBytes, int size)
    {
        using var src = SKBitmap.Decode(imageBytes);
        if (src == null) return null;
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);

        float margin = size * 0.06f;
        float box = size - 2 * margin;
        float scale = Math.Min(box / src.Width, box / src.Height);
        float w = src.Width * scale, h = src.Height * scale;
        var page = SKRect.Create((size - w) / 2, (size - h) / 2, w, h);

        using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 70), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, size * 0.012f) })
            c.DrawRect(SKRect.Create(page.Left, page.Top + size * 0.008f, page.Width, page.Height), shadow);
        using (var white = new SKPaint { Color = SKColors.White })
            c.DrawRect(page, white);
        using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
            c.DrawBitmap(src, page, paint);
        using (var border = new SKPaint { Color = new SKColor(0, 0, 0, 40), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, size / 256f) })
            c.DrawRect(page, border);

        var badgeBytes = Resource("icon-256.png");
        if (badgeBytes != null)
        {
            using var badge = SKBitmap.Decode(badgeBytes);
            float b = size * 0.24f;
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            c.DrawBitmap(badge, SKRect.Create(size - b - size * 0.02f, size - b - size * 0.02f, b, b), paint);
        }

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static class MacIcon
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";

        [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr r, IntPtr sel);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr r, IntPtr sel, IntPtr a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr r, IntPtr sel, IntPtr a, nuint b);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(IntPtr r, IntPtr sel, IntPtr a, IntPtr b, nuint c);

        public static void SetFileIcon(string path, byte[] png)
        {
            // AppKit is already loaded in the Avalonia app; load it explicitly in case we run headless.
            NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
            var pool = Send(Send(objc_getClass("NSAutoreleasePool"), sel_registerName("alloc")), sel_registerName("init"));
            var bytes = Marshal.AllocHGlobal(png.Length);
            var utf8 = Marshal.StringToCoTaskMemUTF8(Path.GetFullPath(path));
            try
            {
                Marshal.Copy(png, 0, bytes, png.Length);
                var data = Send(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), bytes, (nuint)png.Length);
                var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithData:"), data);
                if (image == IntPtr.Zero) return;
                var file = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), utf8);
                var ws = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
                SendBool(ws, sel_registerName("setIcon:forFile:options:"), image, file, 0);
                Send(image, sel_registerName("release"));
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
                Marshal.FreeHGlobal(bytes);
                Send(pool, sel_registerName("drain"));
            }
        }
    }

    // ------------------------------------------------------------------------------------------- shared

    private static byte[]? Resource(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var full = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + name, StringComparison.OrdinalIgnoreCase) || n == name);
        if (full == null) return null;
        using var s = asm.GetManifestResourceStream(full)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* in use */ }
    }
}
