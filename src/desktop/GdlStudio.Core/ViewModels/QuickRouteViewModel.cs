using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Kleiner Schnellknopf am Kanalzug: schaltet die Route des Kanals auf ein Ziel ein oder aus
/// (Eingang → Subgroup, Subgroup → Ausgang). Läuft über dieselben Regeln und dasselbe Undo
/// wie die Routing-Matrix.
/// </summary>
public sealed class QuickRouteViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;

    public QuickRouteViewModel(MixerViewModel mixer, StripViewModel source, StripModel target, string label)
    {
        _mixer = mixer;
        Source = source;
        Target = target;
        Label = label;
        ToggleCommand = new RelayCommand(Toggle);
    }

    public StripViewModel Source { get; }
    public StripModel Target { get; }
    public string Label { get; }
    public string TargetColor => Target.ColorHex;
    public RelayCommand ToggleCommand { get; }

    /// <summary>Aktiv, wenn eine eingeschaltete Route (beliebiger Abgriff) zum Ziel existiert.</summary>
    public bool IsOn
    {
        get => _mixer.Session.RoutesFrom(Source.Id).Any(r => r.Target == Target.Id && r.Enabled);
        set { if (value != IsOn) Toggle(); }
    }

    public string ToolTip => IsOn
        ? $"{Source.Name} → {Target.Name}: an (antippen zum Trennen)"
        : $"{Source.Name} → {Target.Name}: aus (antippen zum Verbinden)";

    public void Toggle() => _mixer.ToggleQuickRoute(Source, Target);

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(ToolTip));
    }

    /// <summary>Kurzbeschriftung für Ausgänge ("STR", "REC" …), sonst die ersten drei Buchstaben.</summary>
    public static string ShortLabel(StripModel target) =>
        GasRoles.ShortLabel(target.Role) ?? new string(target.Name.Where(char.IsLetterOrDigit).Take(3).ToArray()).ToUpperInvariant();
}
