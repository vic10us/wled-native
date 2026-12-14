using WledNative.Core.Storage;

namespace WledNative.App.Services;

/// <summary>Favorites and hidden effects, shared by all devices and persisted in settings.</summary>
public sealed class UserPrefs(AppSettings settings)
{
    private readonly HashSet<string> _favEffects = new(settings.FavoriteEffects, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hidden = new(settings.HiddenEffects, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _favLooks = new(settings.FavoriteLooks, StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public bool IsFavoriteEffect(string name) => _favEffects.Contains(name);
    public bool IsHidden(string name) => _hidden.Contains(name);
    public bool IsFavoriteLook(string name) => _favLooks.Contains(name);
    public int HiddenCount => _hidden.Count;

    public void SetFavoriteEffect(string name, bool on) => Toggle(_favEffects, name, on);
    public void SetHidden(string name, bool on) => Toggle(_hidden, name, on);
    public void SetFavoriteLook(string name, bool on) => Toggle(_favLooks, name, on);
    public void UnhideAll() { _hidden.Clear(); Changed?.Invoke(); }

    private void Toggle(HashSet<string> set, string name, bool on)
    {
        if (on ? set.Add(name) : set.Remove(name)) Changed?.Invoke();
    }

    public void WriteTo(AppSettings s)
    {
        s.FavoriteEffects = _favEffects.Order().ToList();
        s.HiddenEffects = _hidden.Order().ToList();
        s.FavoriteLooks = _favLooks.Order().ToList();
    }
}
