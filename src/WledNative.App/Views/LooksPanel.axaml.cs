using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using WledNative.App.ViewModels;

namespace WledNative.App.Views;

public partial class LooksPanel : UserControl
{
    // A short dwell before previewing, so sweeping the pointer across the grid doesn't flicker the lights.
    private readonly DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private LookItemViewModel? _pending;

    public LooksPanel()
    {
        InitializeComponent();
        _dwell.Tick += (_, _) =>
        {
            _dwell.Stop();
            if (_pending is not null && DataContext is DeviceViewModel vm) vm.PreviewLook(_pending);
        };
    }

    private void OnLookEnter(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is not LookItemViewModel look) return;
        _pending = look;
        _dwell.Stop();
        _dwell.Start();
    }

    private void OnLookExit(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is not LookItemViewModel look) return;
        if (_pending == look) { _pending = null; _dwell.Stop(); }
        if (DataContext is DeviceViewModel vm) vm.EndPreview(look);
    }
}
