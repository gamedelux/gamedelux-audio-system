using GdlStudio.Core.Audio;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GdlStudio.App.Controls;

/// <summary>Große DSP-Editoren (Flyout im Kanal und Fat-Channel-Fenster).</summary>
public static class DspEditors
{
    /// <summary>Ersetzt ein Element an derselben Stelle (Panel oder ContentControl), z. B. nach dem Zurücksetzen.</summary>
    public static void Replace(FrameworkElement old, FrameworkElement fresh)
    {
        switch (old.Parent)
        {
            case Panel p:
                var i = p.Children.IndexOf(old);
                if (i >= 0) p.Children[i] = fresh;
                break;
            case ContentControl cc:
                cc.Content = fresh;
                break;
            default:
                if (VisualTreeHelper.GetParent(old) is ContentPresenter cp) cp.Content = fresh;
                break;
        }
    }

    // Während Build: Liste, über die die Zahlenfelder bei Änderungen von außen (Ziehen im Feld,
    // Undo, Kanal-Editor) nachgeführt werden.
    [ThreadStatic] private static List<(NumberBox Box, Func<double> Get)>? _collect;

    internal static NumberBox Num(string header, double value, double min, double max, double step, Action<double> set, Func<double>? get = null)
    {
        var nb = new NumberBox
        {
            Header = header, Value = value, Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 118,
            NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter { FractionDigits = step < 1 ? 1 : 0, IntegerDigits = 1 },
        };
        nb.ValueChanged += (_, a) => { if (!double.IsNaN(a.NewValue)) set(Math.Clamp(a.NewValue, min, max)); };
        if (get is not null) _collect?.Add((nb, get));
        return nb;
    }

    /// <summary>Reihe von Schnellwahl-Tasten; die passende ist hervorgehoben und folgt Änderungen von außen.</summary>
    private static FrameworkElement Chips(string label, IEnumerable<(string Name, Func<bool> Active, Action Click)> items, List<Action> refresh)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 54, Foreground = (Brush)Application.Current.Resources["Gdl.TextSecondary"] });
        foreach (var (name, active, click) in items)
        {
            var b = new Button { Content = name, Padding = new Thickness(10, 3, 10, 3), MinWidth = 0 };
            void Style()
            {
                var on = active();
                b.Background = (Brush)Application.Current.Resources[on ? "Gdl.AccentSoft" : "Gdl.ButtonDark"];
                b.BorderBrush = (Brush)Application.Current.Resources[on ? "Gdl.Accent" : "Gdl.Border"];
                b.Foreground = (Brush)Application.Current.Resources[on ? "Gdl.Accent" : "Gdl.TextPrimary"];
            }
            b.Click += (_, _) => click();
            Style();
            refresh.Add(Style);
            row.Children.Add(b);
        }
        return row;
    }

    /// <summary>Großer Editor eines Bereichs: Schalter, Zurücksetzen, frei ziehbare Grafik und Zahlenfelder.</summary>
    public static FrameworkElement Build(StripViewModel vm, DspKind kind, double width = 520)
    {
        var root = new StackPanel { Spacing = 8, Width = width };
        var refreshers = new List<(NumberBox Box, Func<double> Get)>();
        var extra = new List<Action>();  // weitere Anzeigen (Tempo-/Effekt-Tasten, Schalter), die Änderungen von außen folgen
        _collect = refreshers;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        header.Children.Add(new TextBlock { Text = $"{vm.Name} · {MixerViewModel.DspName(kind)}", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var onSwitch = new ToggleSwitch { IsOn = vm.IsDspOn(kind), OnContent = "An", OffContent = "Aus", MinWidth = 0 };
        onSwitch.Toggled += (_, _) => { if (onSwitch.IsOn != vm.IsDspOn(kind)) vm.SetDspOn(kind, onSwitch.IsOn); };
        header.Children.Add(onSwitch);
        var reset = new Button { Content = "↺ Zurücksetzen", Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(reset, "Alle Werte dieses Bereichs auf Standard (An/Aus bleibt). Rückgängig mit Strg+Z.");
        header.Children.Add(reset);
        root.Children.Add(header);

        var pad = new DspPad { Strip = vm, IsLarge = true, Height = 250, FixedView = (DspView)((int)kind + 1) };
        pad.GestureCompleted += (_, _) => vm.EndGesture();
        root.Children.Add(pad);

        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 126, MaximumRowsOrColumns = 4 };
        var d = vm.Model.Dynamics;
        void Dyn(string what, Action<DynamicsSettings> set) => vm.ChangeDsp(what, m => set(m.Dynamics), (what, vm.Id));
        switch (kind)
        {
            case DspKind.Eq:
            {
                var bands = new StackPanel { Spacing = 4 };
                for (int i = 0; i < vm.Model.Eq.Count; i++)
                {
                    var idx = i;
                    var b = vm.Model.Eq[i];
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    var color = DspPad.BandColors[i % DspPad.BandColors.Length];
                    var chk = new CheckBox { IsChecked = b.Enabled, MinWidth = 0, Content = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(color) }, VerticalAlignment = VerticalAlignment.Bottom };
                    chk.Click += (_, _) => vm.ChangeDsp("EQ-Band an/aus", m => m.Eq[idx] = m.Eq[idx] with { Enabled = chk.IsChecked == true });
                    row.Children.Add(chk);
                    var type = new ComboBox { Width = 112, ItemsSource = new[] { "Bell", "Low-Shelf", "High-Shelf", "Hochpass", "Tiefpass" }, SelectedIndex = (int)b.Type, Header = idx == 0 ? "Typ" : null, VerticalAlignment = VerticalAlignment.Bottom };
                    type.SelectionChanged += (_, _) => { if (type.SelectedIndex >= 0) vm.ChangeDsp("EQ-Typ", m => m.Eq[idx] = m.Eq[idx] with { Type = (EqBandType)type.SelectedIndex }); };
                    row.Children.Add(type);
                    row.Children.Add(Num(idx == 0 ? "Frequenz (Hz)" : "", b.FrequencyHz, 20, 20000, 1, v => vm.ChangeDsp("EQ", m => m.Eq[idx] = m.Eq[idx] with { FrequencyHz = v }, ("eqf", vm.Id, idx)), () => vm.Model.Eq[idx].FrequencyHz));
                    row.Children.Add(Num(idx == 0 ? "Gain (dB)" : "", b.GainDb, -24, 24, 0.5, v => vm.ChangeDsp("EQ", m => m.Eq[idx] = m.Eq[idx] with { GainDb = v }, ("eqg", vm.Id, idx)), () => vm.Model.Eq[idx].GainDb));
                    row.Children.Add(Num(idx == 0 ? "Güte (Q)" : "", b.Q, 0.1, 18, 0.1, v => vm.ChangeDsp("EQ", m => m.Eq[idx] = m.Eq[idx] with { Q = v }, ("eqq", vm.Id, idx)), () => vm.Model.Eq[idx].Q));
                    bands.Children.Add(row);
                }
                root.Children.Add(bands);
                break;
            }
            case DspKind.Comp:
                grid.Children.Add(Num("Schwelle (dB)", d.ThresholdDb, -60, 0, 0.5, v => Dyn("Kompressor-Schwelle", x => x.ThresholdDb = v), () => d.ThresholdDb));
                grid.Children.Add(Num("Ratio (:1)", d.Ratio, 1, 30, 0.1, v => Dyn("Kompressor-Ratio", x => x.Ratio = v), () => d.Ratio));
                grid.Children.Add(Num("Knee (dB)", d.KneeDb, 0, 24, 0.5, v => Dyn("Kompressor-Knee", x => x.KneeDb = v), () => d.KneeDb));
                grid.Children.Add(Num("Make-up (dB)", d.MakeupDb, -12, 24, 0.5, v => Dyn("Make-up", x => x.MakeupDb = v), () => d.MakeupDb));
                grid.Children.Add(Num("Attack (ms)", d.AttackMs, 0.1, 300, 0.5, v => Dyn("Kompressor-Attack", x => x.AttackMs = v), () => d.AttackMs));
                grid.Children.Add(Num("Release (ms)", d.ReleaseMs, 5, 5000, 5, v => Dyn("Kompressor-Release", x => x.ReleaseMs = v), () => d.ReleaseMs));
                break;
            case DspKind.Gate:
                grid.Children.Add(Num("Schwelle (dB)", d.GateThresholdDb, -90, 0, 0.5, v => Dyn("Gate-Schwelle", x => x.GateThresholdDb = v), () => d.GateThresholdDb));
                grid.Children.Add(Num("Range (dB)", d.GateRangeDb, 0, 90, 1, v => Dyn("Gate-Range", x => x.GateRangeDb = v), () => d.GateRangeDb));
                grid.Children.Add(Num("Attack (ms)", d.GateAttackMs, 0.1, 200, 0.5, v => Dyn("Gate-Attack", x => x.GateAttackMs = v), () => d.GateAttackMs));
                grid.Children.Add(Num("Hold (ms)", d.GateHoldMs, 0, 2000, 5, v => Dyn("Gate-Hold", x => x.GateHoldMs = v), () => d.GateHoldMs));
                grid.Children.Add(Num("Release (ms)", d.GateReleaseMs, 5, 5000, 5, v => Dyn("Gate-Release", x => x.GateReleaseMs = v), () => d.GateReleaseMs));
                break;
            case DspKind.Limit:
                grid.Children.Add(Num("Grenze (dB)", d.LimiterCeilingDb, -60, 0, 0.5, v => Dyn("Limiter-Grenze", x => x.LimiterCeilingDb = v), () => d.LimiterCeilingDb));
                grid.Children.Add(Num("Release (ms)", d.LimiterReleaseMs, 5, 2000, 5, v => Dyn("Limiter-Release", x => x.LimiterReleaseMs = v), () => d.LimiterReleaseMs));
                break;
            case DspKind.Duck:
            {
                var sources = vm.DuckSourceCandidates;
                var src = new ComboBox { Header = "Quelle (Sidechain)", Width = 240, ItemsSource = sources.Select(x => x.Name).ToList() };
                var cur = d.DuckSource ?? vm.Mixer.DefaultDuckSource(vm)?.Id;
                src.SelectedIndex = sources.ToList().FindIndex(x => x.Id == cur);
                src.SelectionChanged += (_, _) => { if (src.SelectedIndex >= 0) { var id = sources[src.SelectedIndex].Id; Dyn("Ducking-Quelle", x => x.DuckSource = id); } };
                root.Children.Add(src);
                grid.Children.Add(Num("Schwelle (dB)", d.DuckThresholdDb, -80, 0, 0.5, v => Dyn("Ducking-Schwelle", x => x.DuckThresholdDb = v), () => d.DuckThresholdDb));
                grid.Children.Add(Num("Absenkung (dB)", d.DuckAmountDb, -60, 0, 0.5, v => Dyn("Ducking-Absenkung", x => x.DuckAmountDb = v), () => d.DuckAmountDb));
                grid.Children.Add(Num("Runter in (ms)", d.DuckAttackMs, 1, 1000, 1, v => Dyn("Ducking-Attack", x => x.DuckAttackMs = v), () => d.DuckAttackMs));
                grid.Children.Add(Num("Hält (ms)", d.DuckHoldMs, 0, 3000, 10, v => Dyn("Ducking-Hold", x => x.DuckHoldMs = v), () => d.DuckHoldMs));
                grid.Children.Add(Num("Zurück in (ms)", d.DuckReleaseMs, 10, 5000, 10, v => Dyn("Ducking-Release", x => x.DuckReleaseMs = v), () => d.DuckReleaseMs));
                // Tempo: wie hart/schnell es greift und wie weich es wieder hochkommt
                root.Children.Add(Chips("Tempo", DuckTempo.All.Select(t => (t.Name, (Func<bool>)(() => t.Matches(vm.Model.Dynamics)), (Action)(() => vm.SetDuckTempo(t)))), extra));
                var timing = new DuckTimingPad(vm);
                timing.GestureCompleted += (_, _) => vm.EndGesture();
                root.Children.Add(timing);
                break;
            }
            case DspKind.Vox:
            {
                root.Children.Add(Chips("Effekt", VoxPresets.All.Select(p => (p.Name == "Normal" ? "Normal (aus)" : p.Name,
                    (Func<bool>)(() => vm.VoxOn ? p.Matches(vm.Model.Dynamics) : p.Name == "Normal"), (Action)(() => vm.SetVoxPreset(p)))), extra));
                grid.Children.Add(Num("Tonhöhe (Halbtöne)", d.VoxPitch, -12, 12, 0.5, v => Dyn("Tonhöhe", x => x.VoxPitch = v), () => d.VoxPitch));
                grid.Children.Add(Num("Roboter (Hz, 0 = aus)", d.VoxRobotHz, 0, 400, 5, v => Dyn("Roboter", x => x.VoxRobotHz = v), () => d.VoxRobotHz));
                grid.Children.Add(Num("Roboter-Anteil (%)", d.VoxRobotMix * 100, 0, 100, 5, v => Dyn("Roboter-Anteil", x => x.VoxRobotMix = v / 100), () => d.VoxRobotMix * 100));
                grid.Children.Add(Num("Verzerrung (%)", d.VoxDrive * 100, 0, 100, 5, v => Dyn("Verzerrung", x => x.VoxDrive = v / 100), () => d.VoxDrive * 100));
                grid.Children.Add(Num("Effekt-Anteil (%)", d.VoxMix * 100, 0, 100, 5, v => Dyn("Effekt-Anteil", x => x.VoxMix = v / 100), () => d.VoxMix * 100));
                var radio = new ToggleSwitch { Header = "Funk (Bandpass)", IsOn = d.VoxRadio, OnContent = "An", OffContent = "Aus", MinWidth = 0 };
                radio.Toggled += (_, _) => { if (radio.IsOn != vm.Model.Dynamics.VoxRadio) Dyn("Funk", x => x.VoxRadio = radio.IsOn); };
                extra.Add(() => radio.IsOn = vm.Model.Dynamics.VoxRadio);
                grid.Children.Add(radio);
                break;
            }
        }
        if (grid.Children.Count > 0) root.Children.Add(grid);
        _collect = null;
        // Werte von außen nachführen (nicht das Feld, in dem gerade getippt wird)
        void OnChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is not (nameof(StripViewModel.DspRevision) or "" or null)) return;
            onSwitch.IsOn = vm.IsDspOn(kind);
            foreach (var a in extra) a();
            foreach (var (box, get) in refreshers)
            {
                var v = get();
                if (box.FocusState == FocusState.Unfocused && Math.Abs(box.Value - v) > 1e-9) box.Value = v;
            }
        }
        root.Loaded += (_, _) => vm.PropertyChanged += OnChanged;
        root.Unloaded += (_, _) => vm.PropertyChanged -= OnChanged;
        // Nach dem Zurücksetzen Editor neu aufbauen, damit die Zahlenfelder die neuen Werte zeigen.
        reset.Click += (_, _) =>
        {
            vm.ResetDsp(kind);  // Zahlenfelder folgen über DspRevision
        };
        root.Children.Add(new TextBlock
        {
            Text = kind switch
            {
                DspKind.Eq => "Punkte ziehen (Shift = fein) · Mausrad auf Punkt = Güte · Rechtsklick = Band an/aus · Doppelklick Punkt = Band zurück, Feld = alles zurück",
                DspKind.Duck => "Oben: Punkt ziehen = Schwelle/Absenkung. Unten: Zeitverlauf – roten Punkt = wie schnell es runtergeht, gelben = wie lange es nach dem letzten Wort unten bleibt, grünen = wie langsam es wieder hochblendet.",
                DspKind.Vox => "Punkt ziehen: links/rechts = Tonhöhe tiefer/höher, oben/unten = wie viel Effekt (Shift = fein) · Mausrad = Tonhöhe ±1 · Doppelklick = Normal. Wirkt vor dem Fader auf alle Ausgänge.",
                _ => "Punkt ziehen (Shift = fein) · Mausrad = Make-up/Release · Doppelklick ins Feld = Werte zurücksetzen",
            },
            FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["Gdl.TextSecondary"],
        });
        return root;
    }
}
