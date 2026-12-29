using System.Collections.ObjectModel;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

public sealed class EqBandViewModel : ObservableObject
{
    private readonly FatChannelViewModel _owner;
    private EqBand _band;
    public int Index { get; }

    public EqBandViewModel(FatChannelViewModel owner, int index, EqBand band)
    {
        _owner = owner;
        Index = index;
        _band = band;
    }

    public EqBand Band => _band;
    public string TypeLabel => _band.Type switch
    {
        EqBandType.Bell => "BELL", EqBandType.LowShelf => "LOW SHELF", EqBandType.HighShelf => "HIGH SHELF",
        EqBandType.HighPass => "HPF", _ => "LPF"
    };
    public bool HasGain => _band.Type is EqBandType.Bell or EqBandType.LowShelf or EqBandType.HighShelf;
    public double FrequencyHz { get => _band.FrequencyHz; set => Update(_band with { FrequencyHz = Math.Clamp(value, 20, 20000) }); }
    public double GainDb { get => _band.GainDb; set => Update(_band with { GainDb = Math.Clamp(value, -18, 18) }); }
    public double Q { get => _band.Q; set => Update(_band with { Q = Math.Clamp(value, 0.1, 18) }); }
    public bool Enabled { get => _band.Enabled; set => Update(_band with { Enabled = value }); }
    public string FrequencyText => _band.FrequencyHz >= 1000 ? $"{_band.FrequencyHz / 1000:0.0#} kHz" : $"{_band.FrequencyHz:0} Hz";

    private void Update(EqBand b)
    {
        if (b == _band) return;
        _band = b;
        OnPropertyChanged(string.Empty);
        _owner.OnBandChanged(this);
    }
}

/// <summary>
/// Fat Channel des ausgewählten Strips: EQ-Graph, Dynamics-Kurven, Inserts, Sends.
/// Die Parameter werden im Sitzungsmodell gespeichert. Die DSP-Verarbeitung in der
/// Engine ist noch nicht implementiert (Phase 6) – die Oberfläche weist darauf hin.
/// </summary>
public sealed class FatChannelViewModel : ObservableObject
{
    public const int CurvePoints = 160;
    public const double GraphRangeDb = 18;
    private readonly MixerViewModel _mixer;
    private StripViewModel? _strip;
    private IReadOnlyList<(double X, double Y)> _eqCurve = [];
    private IReadOnlyList<(double X, double Y)> _dynCurve = [];

    public FatChannelViewModel(MixerViewModel mixer) => _mixer = mixer;

    public ObservableCollection<EqBandViewModel> Bands { get; } = [];
    public StripViewModel? Strip { get => _strip; private set => Set(ref _strip, value); }
    public bool HasStrip => _strip is not null && _strip.HasAudio;
    public string Title => _strip is null ? "Kein Kanal ausgewählt" : $"{_strip.KindLabel} {_strip.Number} · {_strip.Name}";

    public bool DspActiveInEngine => true;
    public string DspNotice => "EQ und Dynamics wirken live in der Engine (vor dem Fader).";

    /// <summary>EQ-Kurve normiert: X 0..1 (20 Hz–20 kHz log), Y 0..1 (+18 dB oben, -18 dB unten).</summary>
    public IReadOnlyList<(double X, double Y)> EqCurve
    {
        get => _eqCurve;
        private set { if (Set(ref _eqCurve, value)) OnPropertyChanged(nameof(EqCurveData)); }
    }

    /// <summary>Flach (x0, y0, x1, y1 …) für die WinUI-Bindung (double[] ist WinRT-kompatibel).</summary>
    public double[] EqCurveData => Flatten(_eqCurve);

    /// <summary>Kompressor-Kennlinie normiert: X/Y 0..1 für -60..0 dB.</summary>
    public IReadOnlyList<(double X, double Y)> DynamicsCurve
    {
        get => _dynCurve;
        private set { if (Set(ref _dynCurve, value)) OnPropertyChanged(nameof(DynamicsCurveData)); }
    }

    public double[] DynamicsCurveData => Flatten(_dynCurve);

    private static double[] Flatten(IReadOnlyList<(double X, double Y)> pts)
    {
        var data = new double[pts.Count * 2];
        for (int i = 0; i < pts.Count; i++) { data[2 * i] = pts[i].X; data[2 * i + 1] = pts[i].Y; }
        return data;
    }

    public bool EqEnabled
    {
        get => _strip?.Model.EqEnabled ?? false;
        set
        {
            if (_strip is null || _strip.Model.EqEnabled == value) return;
            var v = value;
            _strip.ChangeDsp(v ? "EQ an" : "EQ aus", m => m.EqEnabled = v);
            OnPropertyChanged();
        }
    }

    public DynamicsSettings? Dynamics => _strip?.Model.Dynamics;

    internal void Load(StripViewModel? strip)
    {
        Strip = strip;
        Bands.Clear();
        if (strip is not null && strip.HasAudio)
        {
            for (int i = 0; i < strip.Model.Eq.Count; i++) Bands.Add(new EqBandViewModel(this, i, strip.Model.Eq[i]));
        }
        RecalculateEq();
        RecalculateDynamics(push: false);
        OnPropertyChanged(nameof(HasStrip));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(EqEnabled));
        OnPropertyChanged(nameof(Dynamics));
    }

    internal void OnBandChanged(EqBandViewModel band)
    {
        if (_strip is null) return;
        var old = _strip.Model.Eq[band.Index];
        var model = _strip.Model;
        var updated = band.Band;
        model.Eq[band.Index] = updated;
        _mixer.Undo.Push($"EQ {_strip.Name}", () => { model.Eq[band.Index] = old; if (_strip?.Model == model) Load(_strip); },
            () => { model.Eq[band.Index] = updated; if (_strip?.Model == model) Load(_strip); }, ("eq", model.Id, band.Index));
        _mixer.PushDsp(_strip);
        RecalculateEq();
    }

    public void RecalculateDynamics(bool push = true)
    {
        var d = _strip?.Model.Dynamics;
        if (push && _strip is not null) _mixer.PushDsp(_strip);
        if (d is null) { DynamicsCurve = []; return; }
        var pts = new List<(double, double)>(61);
        for (int i = 0; i <= 60; i++)
        {
            var inDb = -60.0 + i;
            var outDb = d.CompressorEnabled ? DynamicsMath.CompressorOutputDb(inDb, d.ThresholdDb, d.Ratio, d.KneeDb, d.MakeupDb) : inDb;
            if (d.GateEnabled) outDb = Math.Min(outDb, DynamicsMath.GateOutputDb(inDb, d.GateThresholdDb) + (outDb - inDb));
            pts.Add(((inDb + 60) / 60.0, Math.Clamp((outDb + 60) / 60.0, 0, 1)));
        }
        DynamicsCurve = pts;
    }

    private void RecalculateEq()
    {
        if (Bands.Count == 0) { EqCurve = []; return; }
        var bands = Bands.Select(b => b.Band).ToList();
        var freqs = EqMath.LogFrequencies(CurvePoints);
        var pts = new (double, double)[CurvePoints];
        for (int i = 0; i < CurvePoints; i++)
        {
            var db = Math.Clamp(EqMath.ResponseDb(bands, freqs[i]), -GraphRangeDb, GraphRangeDb);
            pts[i] = (i / (double)(CurvePoints - 1), 0.5 - db / (2 * GraphRangeDb));
        }
        EqCurve = pts;
    }
}
