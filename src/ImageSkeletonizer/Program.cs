using Avalonia;
using Avalonia.ReactiveUI;
using ImageSkeletonizer.Core;

namespace ImageSkeletonizer;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Modes that run without a window.
        if (args.Length > 0)
        {
            switch (args[0])
            {
                case "--thumbnail":
                    // Used by Linux file managers (freedesktop thumbnailer): --thumbnail <input> <output.png> [size]
                    if (args.Length < 3) return 2;
                    int size = args.Length > 3 && int.TryParse(args[3], out var s) ? s : 256;
                    return ProjectThumbnail.WriteThumbnail(args[1], args[2], size) ? 0 : 1;
                case "--register-file-type":
                case "--unregister-file-type":
                {
                    if (OperatingSystem.IsWindows()) AttachConsole(-1); // print into the terminal that started us
                    bool on = args[0] == "--register-file-type";
                    var settings = AppSettings.Load() ?? new AppSettings();
                    settings.IntegrateWithFileManager = on;
                    settings.Save();
                    if (on) FileAssociations.EnsureRegistered();
                    Console.WriteLine(on ? "Registered .isk project files for this user." : FileAssociations.Unregister());
                    return 0;
                }
            }
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUI();
}
