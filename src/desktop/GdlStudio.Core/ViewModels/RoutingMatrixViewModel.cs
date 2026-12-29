using System.Collections.ObjectModel;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

public sealed class RouteCellViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    public StripModel Source { get; }
    public StripModel Target { get; }
    public RelayCommand ToggleCommand { get; }
    public RelayCommand CycleTapCommand { get; }

    internal RoutingMatrixViewModel? Owner { get; set; }
    internal MatrixRowViewModel? Row { get; set; }
    internal MatrixTargetViewModel? Column { get; set; }
    /// <summary>Abstand vor der Zelle, wenn hier ein neuer Zielbereich (Gruppen/AUX/Master) beginnt.</summary>
    public double Gap => Column?.Gap ?? 0;

    /// <summary>Maus über der Zelle: Zeile und Spalte hervorheben, Signalweg anzeigen.</summary>
    public void Hover() => Owner?.SetHover(this);

    public RouteCellViewModel(MixerViewModel mixer, StripModel source, StripModel target)
    {
        _mixer = mixer;
        Source = source;
        Target = target;
        ToggleCommand = new RelayCommand(Toggle, () => IsAllowedCell);
        CycleTapCommand = new RelayCommand(CycleTap, () => Route is not null);
    }

    public RouteModel? Route => _mixer.Session.Routes.FirstOrDefault(r => r.Source == Source.Id && r.Target == Target.Id);
    public bool IsActive => Route is { Enabled: true };

    /// <summary>Strukturell unmöglich (Diagonale, Ziel ist Eingang). Zyklen werden beim Klick geprüft.</summary>
    public bool IsAllowedCell => Source.Id != Target.Id && Target.Kind != StripKind.Input;

    public string GainText => Route is { } r ? FaderScale.Format(r.GainDb) : "";
    public string TapText => Route?.Tap switch { Tap.PreDsp => "PRE-DSP", Tap.PreFader => "PRE", Tap.PostFader => "POST", _ => "" };

    public string Tooltip => Route is { } r
        ? $"Signalpfad: {Source.Name} → {Target.Name}\nAbgriff: {TapText} · Pegel: {GainText} dB\nKlick: Route entfernen · Rechtsklick: Abgriff wechseln"
        : IsAllowedCell ? $"{Source.Name} → {Target.Name}\nKlick: Route anlegen (post-fader, 0 dB)" : "Nicht möglich";

    private void Toggle()
    {
        if (Route is { } r) _mixer.RemoveRoute(r);
        else _mixer.TryAddRoute(Source.Id, Target.Id);
        Owner?.SetHover(this);
    }

    private void CycleTap()
    {
        if (Route is not { } r) return;
        var next = r.Tap switch { Tap.PostFader => Tap.PreFader, Tap.PreFader => Tap.PreDsp, _ => Tap.PostFader };
        _mixer.SetRouteTap(r, next);
        Owner?.SetHover(this);
    }

    internal void Refresh() => OnPropertyChanged(string.Empty);
}

internal static class MatrixSections
{
    public static string Label(StripKind kind) => kind switch
    {
        StripKind.Input => "INPUTS",
        StripKind.Subgroup => "GRUPPEN",
        StripKind.Aux or StripKind.Fx => "AUX / FX",
        StripKind.Master => "AUSGÄNGE",
        _ => "",
    };

    public static int Order(StripKind kind) => kind switch
    {
        StripKind.Input => 0,
        StripKind.Subgroup => 1,
        StripKind.Aux or StripKind.Fx => 2,
        StripKind.Master => 3,
        _ => 4,
    };

    public const double SectionGap = 12;
}

/// <summary>Spaltenkopf der Matrix (Ziel). Hervorgehoben, solange die Maus in dieser Spalte steht.</summary>
public sealed class MatrixTargetViewModel : ObservableObject
{
    private bool _highlighted;
    public required StripModel Model { get; init; }
    public string Name => Model.Name;
    public string ColorHex => Model.ColorHex;
    /// <summary>Bereichsname über der ersten Spalte eines Bereichs, sonst leer.</summary>
    public string SectionLabel { get; init; } = "";
    public double Gap { get; init; }
    public bool IsHighlighted { get => _highlighted; internal set => Set(ref _highlighted, value); }
}

public sealed class MatrixRowViewModel : ObservableObject
{
    private bool _highlighted;
    public required StripModel Source { get; init; }
    public required IReadOnlyList<RouteCellViewModel> Cells { get; init; }
    public string Name => Source.Name;
    public string ColorHex => Source.ColorHex;
    /// <summary>Bereichsname vor der ersten Zeile eines Bereichs, sonst leer.</summary>
    public string SectionLabel { get; init; } = "";
    /// <summary>Höhe der Bereichsüberschrift (0 innerhalb eines Bereichs). Kopf- und Zellenliste nutzen denselben Wert.</summary>
    public double Gap => SectionLabel.Length > 0 ? 20 : 0;
    public bool HasSection => SectionLabel.Length > 0;
    public int ActiveCount => Cells.Count(c => c.IsActive);
    public string ActiveCountText => ActiveCount == 0 ? "–" : ActiveCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public bool IsHighlighted { get => _highlighted; internal set => Set(ref _highlighted, value); }
    internal void RefreshCount()
    {
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(ActiveCountText));
    }
}

/// <summary>Routing-Matrix Quelle × Ziel. Reine Navigation verändert nichts; nur Klicks auf Zellen.</summary>
public sealed class RoutingMatrixViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    private string _hoverText = "";
    public ObservableCollection<MatrixTargetViewModel> Targets { get; } = [];
    public ObservableCollection<MatrixRowViewModel> Rows { get; } = [];

    /// <summary>Signalweg der Zelle unter der Maus, z. B. "Music → Headphones · POST · 0.0 dB".</summary>
    public string HoverText { get => _hoverText; private set => Set(ref _hoverText, value); }
    public string SummaryText => $"{_mixer.Session.Routes.Count(r => r.Enabled)} Routen · Klick: an/aus · Rechtsklick: Abgriff POST → PRE → PRE-DSP · Mausrad: Pegel";

    public RoutingMatrixViewModel(MixerViewModel mixer)
    {
        _mixer = mixer;
        Build();
    }

    /// <summary>Neu aufbauen (andere Kanäle oder Reihenfolge, z. B. nach Profilwechsel).</summary>
    public void Rebuild() => Build();

    private string _filter = "";
    private bool _onlyActive;

    /// <summary>Suche nach Kanalnamen: zeigt passende Quellen und Ziele samt allem, womit sie verbunden sind.
    /// Hat ein Treffer keine Routen, bleibt die Gegenseite vollständig (zum Anlegen).</summary>
    public string FilterText
    {
        get => _filter;
        set { if (Set(ref _filter, value ?? "")) { Build(); OnPropertyChanged(nameof(FilterInfo)); } }
    }

    /// <summary>Nur Quellen und Ziele mit mindestens einer aktiven Route.</summary>
    public bool OnlyActive
    {
        get => _onlyActive;
        set { if (Set(ref _onlyActive, value)) { Build(); OnPropertyChanged(nameof(FilterInfo)); } }
    }

    public bool IsFiltered => _filter.Trim().Length > 0 || _onlyActive;
    public string FilterInfo => !IsFiltered ? "" : Rows.Count == 0 || Targets.Count == 0
        ? "Nichts gefunden"
        : $"{Rows.Count} von {_allSources} Quellen · {Targets.Count} von {_allTargets} Zielen";

    private int _allSources, _allTargets;

    private void Build()
    {
        var s = _mixer.Session;
        Targets.Clear();
        Rows.Clear();
        var allTargets = s.Strips.Where(x => x.Kind is StripKind.Subgroup or StripKind.Aux or StripKind.Fx or StripKind.Master)
                                 .OrderBy(x => MatrixSections.Order(x.Kind)).ToList();
        var allSources = s.Strips.Where(x => x.Kind is StripKind.Input or StripKind.Subgroup or StripKind.Aux or StripKind.Fx)
                                 .OrderBy(x => MatrixSections.Order(x.Kind)).ToList();
        _allSources = allSources.Count;
        _allTargets = allTargets.Count;
        var (sources, targets) = Filter(allSources, allTargets);
        int lastSection = -1;
        foreach (var t in targets)
        {
            var section = MatrixSections.Order(t.Kind);
            var first = section != lastSection;
            Targets.Add(new MatrixTargetViewModel
            {
                Model = t,
                SectionLabel = first ? MatrixSections.Label(t.Kind) : "",
                Gap = first && lastSection >= 0 ? MatrixSections.SectionGap : 0,
            });
            lastSection = section;
        }
        lastSection = -1;
        foreach (var src in sources)
        {
            var section = MatrixSections.Order(src.Kind);
            var cells = Targets.Select(t => new RouteCellViewModel(_mixer, src, t.Model) { Owner = this, Column = t }).ToList();
            var row = new MatrixRowViewModel
            {
                Source = src,
                Cells = cells,
                SectionLabel = section != lastSection ? MatrixSections.Label(src.Kind) : "",
            };
            foreach (var c in cells) c.Row = row;
            Rows.Add(row);
            lastSection = section;
        }
    }

    private (List<StripModel> Sources, List<StripModel> Targets) Filter(List<StripModel> sources, List<StripModel> targets)
    {
        var routes = _mixer.Session.Routes.Where(r => r.Enabled).ToList();
        if (_onlyActive)
        {
            sources = sources.Where(x => routes.Any(r => r.Source == x.Id && targets.Any(t => t.Id == r.Target))).ToList();
            targets = targets.Where(x => routes.Any(r => r.Target == x.Id && sources.Any(q => q.Id == r.Source))).ToList();
        }
        var text = _filter.Trim();
        if (text.Length == 0) return (sources, targets);
        bool Match(StripModel m) => m.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                                    || m.Role.Contains(text, StringComparison.OrdinalIgnoreCase);
        var srcHit = sources.Where(Match).ToList();
        var tgtHit = targets.Where(Match).ToList();
        if (srcHit.Count == 0 && tgtHit.Count == 0) return ([], []);
        // Treffer plus alles, womit sie verbunden sind: so sieht man, wohin ein Kanal geht und was einen Bus speist.
        var srcKeep = sources.Where(x => srcHit.Contains(x) || routes.Any(r => r.Source == x.Id && tgtHit.Any(t => t.Id == r.Target))).ToList();
        var tgtKeep = targets.Where(x => tgtHit.Contains(x) || routes.Any(r => r.Target == x.Id && srcHit.Any(q => q.Id == r.Source))).ToList();
        // Eine Seite leer (z. B. Kanal ohne Routen): dort alles zeigen, damit man Routen anlegen kann
        return (srcKeep.Count > 0 ? srcKeep : sources, tgtKeep.Count > 0 ? tgtKeep : targets);
    }

    /// <summary>Aktueller Pegel eines Kanals 0..1 (Meter-Anzeige), für die Signalanzeige in der Matrix.</summary>
    public double LevelOf(Guid strip) =>
        _mixer.AllStrips.FirstOrDefault(x => x.Id == strip) is { } s ? Math.Max(s.MeterFractionL, s.MeterFractionR) : 0;

    /// <summary>Pegel einer Route (Mausrad in der Matrix), mit Undo über den Mixer.</summary>
    public void SetRouteGain(RouteModel route, double db) => _mixer.SetRouteGain(route, db);

    public RouteCellViewModel? Cell(Guid source, Guid target) =>
        Rows.FirstOrDefault(r => r.Source.Id == source)?.Cells.FirstOrDefault(c => c.Target.Id == target);

    /// <summary>Fadenkreuz: hebt Zeile und Spalte der Zelle hervor (null = nichts).</summary>
    public void SetHover(RouteCellViewModel? cell)
    {
        foreach (var r in Rows) r.IsHighlighted = cell is not null && ReferenceEquals(r, cell.Row);
        foreach (var t in Targets) t.IsHighlighted = cell is not null && ReferenceEquals(t, cell.Column);
        HoverText = cell switch
        {
            null => "",
            { IsAllowedCell: false } => $"{cell.Source.Name} → {cell.Target.Name}: nicht möglich",
            { Route: { } route } => $"{cell.Source.Name} → {cell.Target.Name} · {cell.TapText} · {cell.GainText} dB{(route.Enabled ? "" : " (aus)")}",
            _ => $"{cell.Source.Name} → {cell.Target.Name} · keine Route – Klick legt sie an",
        };
    }

    public void Refresh()
    {
        foreach (var row in Rows)
        {
            foreach (var c in row.Cells) c.Refresh();
            row.RefreshCount();
        }
        OnPropertyChanged(nameof(SummaryText));
    }

    public void RefreshCell(RouteModel route)
    {
        Cell(route.Source, route.Target)?.Refresh();
        OnPropertyChanged(nameof(SummaryText));
    }
}
