using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using WledNative.App.Services;
using WledNative.App.ViewModels;
using WledNative.App.Views;
using WledNative.Core.Storage;

namespace WledNative.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = new AppSettingsStore();
            var updates = new UpdateService(store.Load().UpdateUrl);
            var vm = new MainViewModel(store, updates);
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.ShutdownRequested += (_, _) => { vm.Shutdown(); updates.OnShutdown(); };
            vm.Start();
            updates.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
