using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ImageSkeletonizer.ViewModels;
using ImageSkeletonizer.Views;

namespace ImageSkeletonizer;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            desktop.MainWindow = new MainWindow { DataContext = vm };
            // Thumbnails / icon for .isk files in Explorer and Linux file managers (per user, quick when unchanged).
            if (vm.Settings.IntegrateWithFileManager) _ = Task.Run(FileAssociations.EnsureRegistered);
            // Command line / "Open with": images are opened, .svg files only contribute their settings.
            // e.g. ImageSkeletonizer drawing.png previous-cut.svg
            if (desktop.Args is { Length: > 0 } args)
                _ = OpenAllAsync(vm, args.Where(File.Exists).ToList());

            // macOS delivers files opened from Finder (double-click, "Open With", dropping on the Dock icon) as
            // activation events rather than command-line arguments.
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Activated += (_, e) =>
                {
                    if (e is not FileActivatedEventArgs files) return;
                    var paths = files.Files.Select(f => f.TryGetLocalPath()).OfType<string>().Where(File.Exists).ToList();
                    if (paths.Count == 0) return;
                    Dispatcher.UIThread.Post(() =>
                    {
                        desktop.MainWindow?.Activate();
                        _ = OpenAllAsync(vm, paths);
                    });
                };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task OpenAllAsync(MainWindowViewModel vm, List<string> paths)
    {
        foreach (var p in paths) await vm.OpenPathAsync(p);
    }
}
