using GdlStudio.App.Services;
using GdlStudio.App.Views;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Midi;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App;

/// <summary>MIDI-Controller: Fader, Mute, Solo, REC, Pads, Live-Aktionen und Aufnahme; Rückmeldung an LEDs/Motorfader.</summary>
public sealed partial class MainWindow
{
    private MidiService? _midi;
    private MidiRouter? _midiRouter;
    private DispatcherQueueTimer? _midiScan;
    private int _midiDeviceCount = -1;
    private double _midiFeedbackAt;
    private readonly Dictionary<string, double> _midiApplied = [];
    private readonly Dictionary<string, string?> _midiOutFor = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Letzte empfangene Nachricht (für die Anzeige in den Einstellungen).</summary>
    private event Action<MidiMessage>? MidiMonitor;

    private void InitMidi()
    {
        _midiRouter = new MidiRouter(_settings.Midi) { CurrentValue = CurrentMidiValue };
        _midi = new MidiService(DispatcherQueue);
        _midi.Received += OnMidi;
        RescanMidi(force: true);
        _midiScan = DispatcherQueue.CreateTimer();
        _midiScan.Interval = TimeSpan.FromSeconds(4);
        _midiScan.Tick += (_, _) => RescanMidi(force: false);
        _midiScan.Start();
    }

    private void DisposeMidi()
    {
        _midiScan?.Stop();
        _midi?.Dispose();
        _midi = null;
    }

    private void RescanMidi(bool force)
    {
        if (_midi is null) return;
        int count;
        try { count = MidiService.InputNames().Count + MidiService.OutputNames().Count; }
        catch (Exception ex) { AppLog.Write("MIDI: Geräteliste nicht lesbar: " + ex.Message); return; }
        if (!force && count == _midiDeviceCount) return;
        _midiDeviceCount = count;
        _midiOutFor.Clear();
        foreach (var e in _midi.Rescan(_settings.Midi))
        {
            AppLog.Write("MIDI: " + e);
            _mixer.ReportMessage("MIDI: " + e);
        }
        _midiRouter?.ForgetSent();  // neu angeschlossenes Gerät: alle LEDs neu setzen
    }

    private double? CurrentMidiValue(string target)
    {
        var (kind, id, _) = MidiTargets.Parse(target);
        if (kind != "fader") return null;
        return _mixer.AllStrips.FirstOrDefault(s => s.Id == id) is { } s ? FaderScale.ToPosition(s.Model.FaderDb) : null;
    }

    private void OnMidi(MidiMessage m)
    {
        MidiMonitor?.Invoke(m);
        if (_midiRouter is null) return;
        foreach (var c in _midiRouter.Handle(m)) ExecuteMidi(c);
    }

    private void ExecuteMidi(MidiCommand c)
    {
        var (kind, id, arg) = MidiTargets.Parse(c.Target);
        var strip = id != Guid.Empty ? _mixer.AllStrips.FirstOrDefault(s => s.Id == id) : null;
        var press = c.Phase == MidiPhase.Press;
        switch (kind)
        {
            case "fader" when strip is not null && c.Phase == MidiPhase.Value:
                _mixer.SetStripFader(strip, FaderScale.ToDb(c.Value));
                _midiApplied[c.Target] = c.Value;
                break;
            case "mute" when strip is not null && press: strip.Mute = !strip.Mute; break;
            case "solo" when strip is not null && press: strip.Solo = !strip.Solo; break;
            case "rec" when strip is not null && press: strip.RecordArm = !strip.RecordArm; break;
            case "pad" when _soundboard is not null:
                if (press) _ = _soundboard.PressAsync(id);
                else if (c.Phase == MidiPhase.Release) _ = _soundboard.ReleaseAsync(id);
                break;
            case "action":
                if (press) OnHotkeyPressed(arg);
                else if (c.Phase == MidiPhase.Release) OnHotkeyReleased(arg);
                break;
            case MidiTargets.Record when press: OnRecordClick(RecordButton, new RoutedEventArgs()); break;
            case MidiTargets.StopSounds when press && _soundboard is not null: _ = _soundboard.StopAllAsync(); break;
        }
    }

    /// <summary>Zustand eines Ziels 0..1 für die Rückmeldung; null = nichts zu melden.</summary>
    private double? MidiState(string target)
    {
        var (kind, id, arg) = MidiTargets.Parse(target);
        var s = id != Guid.Empty ? _mixer.AllStrips.FirstOrDefault(x => x.Id == id) : null;
        static double B(bool b) => b ? 1 : 0;
        return kind switch
        {
            "fader" when s is not null => FaderScale.ToPosition(s.Model.FaderDb),
            "mute" when s is not null => B(s.Model.Mute),
            "solo" when s is not null => B(s.Model.Solo),
            "rec" when s is not null => B(s.Model.RecordArm),
            "pad" => B(_soundboard?.Pads.FirstOrDefault(p => p.Id == id)?.IsPlaying == true),
            "action" => arg switch
            {
                Core.Settings.HotkeyDefaults.Cough => B(_mixer.CoughActive),
                Core.Settings.HotkeyDefaults.Bleep => B(_mixer.BleepActive),
                Core.Settings.HotkeyDefaults.Listen => B(_mixer.IsStreamPreview),
                Core.Settings.HotkeyDefaults.MicMute => B(_mixer.AllStrips.Where(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role) && x.HasAudio).All(x => x.Model.Mute)),
                _ => null,
            },
            MidiTargets.Record => B(_mixer.IsRecording),
            _ => null,
        };
    }

    private string? MidiOutputFor(MidiBinding b)
    {
        if (_settings.Midi.Output.Length > 0) return _settings.Midi.Output;
        if (b.Device.Length == 0) return null;
        if (!_midiOutFor.TryGetValue(b.Device, out var o)) _midiOutFor[b.Device] = o = MidiService.MatchingOutput(b.Device);
        return o;
    }

    /// <summary>Aus dem Meter-Takt: höchstens 10× pro Sekunde LEDs/Motorfader abgleichen.</summary>
    private void MidiFeedbackTick(double now)
    {
        if (_midi is null || _midiRouter is null || !_settings.Midi.Enabled || _settings.Midi.Bindings.Count == 0) return;
        if (now - _midiFeedbackAt < 0.1) return;
        _midiFeedbackAt = now;
        foreach (var target in _settings.Midi.Bindings.Select(b => b.Target).Distinct().ToList())
        {
            if (MidiState(target) is not { } v) continue;
            // Fader mit der Maus verstellt: Pickup neu, damit der Regler nicht springt
            if (MidiRouter.IsContinuous(target) && _midiApplied.TryGetValue(target, out var applied) && Math.Abs(applied - v) > 0.03)
            {
                _midiRouter.ResetPickup(target);
                _midiApplied[target] = v;
            }
            foreach (var o in _midiRouter.Feedback(target, v, MidiOutputFor)) _midi.Send(o.Device, o.Packed);
        }
    }

    // --- Einstellungen ▸ MIDI ---------------------------------------------------------------

    private (UIElement Content, Action Apply, Action Closed) BuildMidiSection()
    {
        var work = _settings.Midi.Clone();
        var original = _settings.Midi;
        _midiRouter?.Replace(work);  // Lernen schreibt in die Arbeitskopie
        var panel = new StackPanel { Spacing = 12 };

        // Geräte
        var dev = new StackPanel { Spacing = 8 };
        var enabled = new ToggleSwitch { Header = "MIDI-Controller verwenden", IsOn = work.Enabled };
        enabled.Toggled += (_, _) => work.Enabled = enabled.IsOn;
        dev.Children.Add(enabled);
        var inputs = new StackPanel { Spacing = 2 };
        void FillInputs()
        {
            inputs.Children.Clear();
            var names = MidiService.InputNames();
            if (names.Count == 0) inputs.Children.Add(new TextBlock { Text = "Kein MIDI-Eingang gefunden. Controller anschließen, dann „Neu suchen“.", FontSize = 12, Opacity = 0.8 });
            foreach (var n in names)
            {
                var cb = new CheckBox { Content = n, IsChecked = !work.DisabledInputs.Contains(n, StringComparer.OrdinalIgnoreCase) };
                cb.Checked += (_, _) => work.DisabledInputs.RemoveAll(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
                cb.Unchecked += (_, _) => { if (!work.DisabledInputs.Contains(n, StringComparer.OrdinalIgnoreCase)) work.DisabledInputs.Add(n); };
                inputs.Children.Add(cb);
            }
        }
        FillInputs();
        dev.Children.Add(inputs);
        var rescan = new Button { Content = "Neu suchen" };
        rescan.Click += (_, _) => { FillInputs(); RescanMidi(force: true); };
        dev.Children.Add(rescan);
        var output = new ComboBox { Header = "Rückmeldung (LEDs, Motorfader) an", HorizontalAlignment = HorizontalAlignment.Stretch };
        output.Items.Add("Automatisch – zugehöriger Ausgang des Controllers");
        foreach (var o in MidiService.OutputNames()) output.Items.Add(o);
        output.SelectedIndex = work.Output.Length == 0 ? 0 : Math.Max(0, output.Items.IndexOf(work.Output));
        output.SelectionChanged += (_, _) => work.Output = output.SelectedIndex <= 0 ? "" : output.SelectedItem as string ?? "";
        dev.Children.Add(output);
        var pickup = new ToggleSwitch
        {
            Header = "Fader-Übernahme (Pickup)", IsOn = work.Pickup,
            OnContent = "an – Regler wirkt erst, wenn er den GAS-Wert erreicht (kein Pegelsprung)", OffContent = "aus – Regler setzt den Wert sofort (für Motorfader)",
        };
        pickup.Toggled += (_, _) => work.Pickup = pickup.IsOn;
        dev.Children.Add(pickup);
        panel.Children.Add(SettingsDialog.Card("Geräte", dev, "Alle angeschlossenen MIDI-Geräte (Fader-Box, Pad-Controller, Stream Deck mit MIDI-Plugin, X-Touch …) werden automatisch geöffnet."));

        // Zuordnungen
        var map = new StackPanel { Spacing = 8 };
        var monitor = new TextBlock { Text = "Zuletzt empfangen: –", FontSize = 12, Opacity = 0.8 };
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Gdl.Accent"] };
        var list = new StackPanel { Spacing = 4 };
        void FillList()
        {
            list.Children.Clear();
            if (work.Bindings.Count == 0) list.Children.Add(new TextBlock { Text = "Noch keine Zuordnung.", FontSize = 12, Opacity = 0.7 });
            foreach (var b in work.Bindings.ToList())
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = MidiTargets.Title(b.Target, _mixer, _soundboard), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var ctl = new TextBlock { Text = b.ControlText, FontSize = 12, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(ctl, 1);
                row.Children.Add(ctl);
                var del = new Button { Content = "Entfernen", Padding = new Thickness(8, 2, 8, 2) };
                del.Click += (_, _) => { work.Bindings.Remove(b); FillList(); };
                Grid.SetColumn(del, 2);
                row.Children.Add(del);
                list.Children.Add(row);
            }
        }
        FillList();
        var targets = MidiTargets.All(_mixer, _soundboard);
        var pick = new ComboBox { Header = "Neue Zuordnung: Ziel wählen", HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        foreach (var t in targets) pick.Items.Add(t.Title);
        pick.SelectedIndex = 0;
        var learn = new Button { Content = "Lernen", Padding = new Thickness(14, 4, 14, 4) };
        learn.Click += (_, _) =>
        {
            if (_midiRouter is null || pick.SelectedIndex < 0) return;
            if (_midiRouter.LearnTarget is not null) { _midiRouter.CancelLearn(); learn.Content = "Lernen"; status.Text = "Lernen abgebrochen."; return; }
            var t = targets[pick.SelectedIndex];
            _midiRouter.BeginLearn(t.Id);
            learn.Content = "Abbrechen";
            status.Text = $"„{t.Title}“: jetzt am Controller eine Taste drücken oder einen Regler bewegen …";
        };
        void OnLearned(MidiBinding b) => DispatcherQueue.TryEnqueue(() =>
        {
            learn.Content = "Lernen";
            status.Text = $"Gelernt: {MidiTargets.Title(b.Target, _mixer, _soundboard)} ← {b.ControlText}";
            FillList();
        });
        if (_midiRouter is not null) _midiRouter.Learned += OnLearned;
        void OnMonitor(MidiMessage m) =>
            monitor.Text = $"Zuletzt empfangen: {(m.Kind == MidiKind.Note ? "Note" : "CC")} {m.Data1} · Wert {m.Data2} · Kanal {m.Channel} · {m.Device}";
        MidiMonitor += OnMonitor;
        var learnRow = new Grid { ColumnSpacing = 8 };
        learnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        learnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        learnRow.Children.Add(pick);
        learn.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(learn, 1);
        learnRow.Children.Add(learn);
        map.Children.Add(learnRow);
        map.Children.Add(status);
        map.Children.Add(monitor);
        map.Children.Add(list);
        panel.Children.Add(SettingsDialog.Card("Zuordnungen", map,
            "Ziel wählen, „Lernen“ drücken, dann die Taste oder den Regler am Controller bewegen. Fader: Regler (CC). Mute, Solo, REC, Pads, Live-Aktionen: Taste (Note oder CC)."));

        void Apply()
        {
            _midiRouter?.CancelLearn();
            _settings.Midi = work.Normalize();
            _midiRouter?.Replace(_settings.Midi);
            RescanMidi(force: true);
        }
        void Closed()
        {
            MidiMonitor -= OnMonitor;
            if (_midiRouter is not null)
            {
                _midiRouter.Learned -= OnLearned;
                _midiRouter.CancelLearn();
                if (!ReferenceEquals(_settings.Midi, work)) _midiRouter.Replace(_settings.Midi);  // Abbrechen: alte Zuordnungen
            }
        }
        _ = original;
        return (panel, Apply, Closed);
    }
}
