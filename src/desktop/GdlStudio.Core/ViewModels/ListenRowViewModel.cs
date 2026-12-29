using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Eine Zeile im Control Room: ob eine Quelle in einem Mix liegt – PERSONAL (MAIN, dein Kopfhörer) oder
/// STREAM (OBS). Umschalten in einem Mix lässt den anderen und die Abhöre unberührt.
/// Mikrofon-Zeilen (nur Personal) = Mithören: eigene Stimme auf MAIN, nie im Stream, Mausrad = Pegel.
/// Gruppen-Zeilen = Route der Gruppe auf MAIN bzw. Stream, Mausrad = Pegel dieser Route.
/// </summary>
public sealed class ListenRowViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    private readonly StripModel? _target;
    private (bool, double, double, string, bool) _last;

    public ListenRowViewModel(MixerViewModel mixer, StripViewModel strip, StripModel? target, bool forStream)
    {
        _mixer = mixer;
        Strip = strip;
        _target = target;
        IsStream = forStream;
        IsMic = strip.Kind == StripKind.Input && GasRoles.IsMic(strip.Model.Role);
        ToggleCommand = new RelayCommand(Toggle);
        _last = State();
    }

    public StripViewModel Strip { get; }
    public bool IsMic { get; }
    public bool IsStream { get; }
    public string Name => IsMic ? $"{Strip.Name} (mithören)" : Strip.Name;
    public string ColorHex => Strip.Model.ColorHex;
    public RelayCommand ToggleCommand { get; }

    private RouteModel? Route => _target is null ? null : _mixer.Session.RoutesFrom(Strip.Id).FirstOrDefault(r => r.Target == _target.Id && r.Enabled);

    public bool IsOn => IsMic ? Strip.Model.Sidetone.Enabled && !Strip.Model.Mute : Route is not null;

    /// <summary>„AN“ bei 0 dB, sonst der Pegel; „–“ wenn aus.</summary>
    public string LevelText => IsMic
        ? (Strip.Model.Sidetone.Enabled ? Db(Strip.Model.Sidetone.GainDb) : "–")
        : Route is { } r ? (Math.Abs(r.GainDb) > 0.05 ? Db(r.GainDb) : "AN") : "–";

    private static string Db(double v) => $"{v:+0;−0;0} dB";

    public string ToolTip => IsMic
        ? (Strip.Model.Mute ? $"{Strip.Name} ist stummgeschaltet – Mithören erst nach MUTE aus.\n" : "")
          + $"Mithören: deine Stimme einmal sauber auf MAIN ({LevelText}), nie im Stream.\nKlick = an/aus · Mausrad = lauter/leiser"
        : $"{Strip.Name} {(IsStream ? "im STREAM (OBS)" : "auf MAIN (dein Kopfhörer)")}: {LevelText}\nKlick = an/aus · Mausrad = Pegel. Der andere Mix bleibt, wie er ist.";

    public void Toggle()
    {
        if (IsMic) _mixer.SetSidetone(Strip, !Strip.Model.Sidetone.Enabled);
        else if (_target is not null) _mixer.ToggleQuickRoute(Strip, _target);
        Poll(force: true);
    }

    /// <summary>Mausrad: Mithören- bzw. Routenpegel in 1-dB-Schritten.</summary>
    public void Wheel(int steps)
    {
        if (IsMic) _mixer.SetSidetone(Strip, true, Math.Clamp(Math.Round(Strip.Model.Sidetone.GainDb) + steps, -40, 6));
        else if (Route is { } r) _mixer.SetRouteGain(r, Math.Clamp(Math.Round(r.GainDb) + steps, -40, 10));
        Poll(force: true);
    }

    private (bool, double, double, string, bool) State() =>
        (IsOn, Strip.Model.Sidetone.GainDb, Route?.GainDb ?? double.NaN, Strip.Name, Strip.Model.Mute);

    /// <summary>Gleicht die Anzeige ab (Routing, Undo, Matrix); meldet nur bei Änderung.</summary>
    public void Poll(bool force = false)
    {
        var now = State();
        if (!force && now.Equals(_last)) return;
        _last = now;
        OnPropertyChanged(string.Empty);
    }
}
