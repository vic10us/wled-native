using Avalonia.Data.Converters;

namespace WledNative.App.ViewModels;

public static class Ui
{
    /// <summary>Dims a light's strip preview when it's off.</summary>
    public static readonly IValueConverter OnOpacity = new FuncValueConverter<bool, double>(on => on ? 1.0 : 0.25);
}
