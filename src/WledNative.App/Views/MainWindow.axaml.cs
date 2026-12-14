using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using WledNative.App.ViewModels;

namespace WledNative.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm) vm.PropertyChanged += OnVmChanged;
        };
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ShowCommandPalette) && sender is MainViewModel { ShowCommandPalette: true })
            Dispatcher.UIThread.Post(() => PaletteBox.Focus(), DispatcherPriority.Input);
    }

    private void OnPaletteBackdrop(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.ClosePaletteCommand.Execute(null);
    }

    // Clicks inside the palette card must not reach the backdrop.
    private void OnPaletteCardPressed(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    private void OnCommandDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainViewModel vm) _ = vm.RunCommandCommand.ExecuteAsync(null);
    }
}
