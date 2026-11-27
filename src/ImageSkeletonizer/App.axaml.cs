using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
            // Allow "ImageSkeletonizer drawing.png" from the command line / "Open with".
            if (desktop.Args is { Length: > 0 } args && File.Exists(args[0]))
                _ = vm.LoadImageAsync(args[0]);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
