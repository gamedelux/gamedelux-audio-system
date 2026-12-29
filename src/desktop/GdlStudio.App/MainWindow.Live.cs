using GdlStudio.App.Services;
using GdlStudio.App.Views;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Settings;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace GdlStudio.App;

/// <summary>Live-Funktionen: Räuspern/Piep, Lautheit, globale Hotkeys und OBS-Szenen.</summary>
public sealed partial class MainWindow
{
    private GlobalHotkeys? _hotkeys;
    private ObsClient? _obs;
    private string _obsStatus = "aus";
    /// <summary>Wiedergabegeräte beim Öffnen der Einstellungen (für die Chat-Mic-Anzeige).</summary>
    private List<string>? _settingsRenderDevices;
    private IReadOnlyList<string> _obsScenes = [];

    private void InitLive()
    {
        _mixer.CoughMutesVoice = _settings.CoughMutesVoice;
        _hotkeys = new GlobalHotkeys(DispatcherQueue);
        _hotkeys.Pressed += OnHotkeyPressed;
        _hotkeys.Released += OnHotkeyReleased;
        ApplyHotkeys();
        StartObs();
        _mixer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MixerViewModel.StreamLufsFraction) or "" or null) UpdateLufsBar();
        };
        if (LufsBar.Parent is FrameworkElement track) track.SizeChanged += (_, _) => UpdateLufsBar();
    }

    private void DisposeLive()
    {
        _hotkeys?.Dispose();
        _hotkeys = null;
        if (_obs is not null) _ = _obs.DisposeAsync().AsTask();
        _obs = null;
        // Räuspern beim Beenden lösen; der Host schaltet ein in Windows stumm geschaltetes Mic beim Trennen ohnehin wieder ein.
        _mixer.SetCoughHeld(false);
        _mixer.SetBleep(false);
    }

    private void ApplyHotkeys()
    {
        var all = new Dictionary<string, string>(_settings.Hotkeys);
        if (_soundboard is not null)
            foreach (var (action, combo) in _soundboard.Hotkeys())
            {
                // Live-Hotkeys haben Vorrang: gleiche Kombination am Pad wird ignoriert
                if (HotkeyCombo.TryParse(combo, out var c) && all.Values.Any(v => HotkeyCombo.TryParse(v, out var o) && o == c)) continue;
                all[action] = combo;
            }
        try { _hotkeys?.Apply(all); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write("Hotkeys nicht verfügbar: " + ex.Message);
        }
    }

    private void UpdateLufsBar()
    {
        if (LufsBar.Parent is not FrameworkElement track || track.ActualWidth <= 0) return;
        LufsBar.Width = Math.Max(0, track.ActualWidth * _mixer.StreamLufsFraction);
        LufsTargetMark.Margin = new Thickness(track.ActualWidth * (MixerViewModel.LufsTarget + 40) / 40 - 1, 0, 0, 0);
    }

    // --- Räuspern / Piep per Maus --------------------------------------------------------

    private void OnCoughPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint((UIElement)sender).Properties.IsLeftButtonPressed) return;
        ((UIElement)sender).CapturePointer(e.Pointer);
        _mixer.SetCoughHeld(true);
        e.Handled = true;
    }

    private void OnCoughReleased(object sender, PointerRoutedEventArgs e)
    {
        _mixer.SetCoughHeld(false);
        ((UIElement)sender).ReleasePointerCaptures();
    }

    private void OnCoughRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        _mixer.ToggleCough();
        _mixer.ReportMessage(_mixer.CoughLatched ? "Räuspern eingerastet – Rechtsklick löst es wieder." : "Räuspern gelöst.");
        e.Handled = true;
    }

    private void OnBleepPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint((UIElement)sender).Properties.IsLeftButtonPressed) return;
        ((UIElement)sender).CapturePointer(e.Pointer);
        _mixer.SetBleep(true);
        e.Handled = true;
    }

    private void OnBleepReleased(object sender, PointerRoutedEventArgs e)
    {
        _mixer.SetBleep(false);
        ((UIElement)sender).ReleasePointerCaptures();
    }

    private void OnShowAllHiddenClick(object sender, RoutedEventArgs e) => _mixer.ShowAllHidden();

    // --- Hotkeys -------------------------------------------------------------------------

    private void OnHotkeyPressed(string action)
    {
        if (SoundboardViewModel.TryPadAction(action, out var pad)) { _ = _soundboard?.PressAsync(pad); return; }
        switch (action)
        {
            case HotkeyDefaults.Cough:
                if (_settings.CoughToggleMode) _mixer.ToggleCough(); else _mixer.SetCoughHeld(true);
                break;
            case HotkeyDefaults.Bleep:
                if (_settings.CoughToggleMode) _mixer.SetBleep(!_mixer.BleepActive); else _mixer.SetBleep(true);
                break;
            case HotkeyDefaults.MicMute: _mixer.ToggleMicMute(); break;
            case HotkeyDefaults.Listen: _mixer.ToggleListen(); break;
            case HotkeyDefaults.Duck: _mixer.ToggleDucking(); break;
            case HotkeyDefaults.NextProfile: LoadNextProfile(); break;
            case HotkeyDefaults.Marker: _ = AddMarkerAsync(); break;
        }
    }

    private void OnHotkeyReleased(string action)
    {
        if (SoundboardViewModel.TryPadAction(action, out var pad)) { _ = _soundboard?.ReleaseAsync(pad); return; }
        if (_settings.CoughToggleMode) return;
        if (action == HotkeyDefaults.Cough) _mixer.SetCoughHeld(false);
        else if (action == HotkeyDefaults.Bleep) _mixer.SetBleep(false);
    }

    private void LoadNextProfile()
    {
        IReadOnlyList<ProfileInfo> list;
        try { list = ProfileStore.List(ProfileStore.DefaultDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { list = []; }
        if (list.Count == 0) { _mixer.ReportMessage("Keine gespeicherten Profile."); return; }
        var i = list.ToList().FindIndex(p => p.Name == _mixer.ProfileName);
        LoadProfileFile(list[(i + 1) % list.Count].Path, imported: false);
    }

    // --- OBS ------------------------------------------------------------------------------

    private void StartObs()
    {
        if (_obs is not null) { _ = _obs.DisposeAsync().AsTask(); _obs = null; }
        if (!_settings.ObsEnabled) { _obsStatus = "aus"; return; }
        _obsStatus = "verbinde …";
        var obs = new ObsClient(_settings.ObsHost, _settings.ObsPort, SecretProtector.Unprotect(_settings.ObsPasswordProtected));
        obs.StatusChanged += (ok, text) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(obs, _obs)) return;
            var changed = _obsStatus != text;
            _obsStatus = text;
            if (changed) AppLog.Write("OBS: " + text);
            if (!ok) _mixer.SetCoughByScene(false);   // ohne OBS keine Szenen-Stummschaltung hängen lassen
        });
        obs.ScenesListed += scenes => DispatcherQueue.TryEnqueue(() => _obsScenes = scenes);
        obs.SceneChanged += scene => DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(obs, _obs)) ApplyObsScene(scene); });
        _obs = obs;
        obs.Start();
    }

    private void ApplyObsScene(string scene)
    {
        var rule = ObsClient.RuleFor(_settings.ObsRules, scene);
        _mixer.SetCoughByScene(rule?.MuteMic == true);
        if (rule is null) return;
        if (rule.Profile.Length > 0 && rule.Profile != _mixer.ProfileName)
        {
            IReadOnlyList<ProfileInfo> list;
            try { list = ProfileStore.List(ProfileStore.DefaultDirectory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { list = []; }
            if (list.FirstOrDefault(p => p.Name == rule.Profile) is { } p) LoadProfileFile(p.Path, imported: false);
            else _mixer.ReportMessage($"OBS-Szene „{scene}“: Profil „{rule.Profile}“ gibt es nicht.");
        }
        _mixer.ReportMessage($"OBS-Szene „{scene}“" + (rule.MuteMic ? " – Mic im Stream stumm" : "") + (rule.Profile.Length > 0 ? $" – Profil „{rule.Profile}“" : ""));
    }

    // --- Dialog: Live & Hotkeys ---------------------------------------------------------------

    /// <summary>Bereich „Live &amp; Hotkeys“ der Einstellungen: Inhalt und Übernehmen-Aktion.</summary>
    private (UIElement Content, Action Apply, Action Closed) BuildLiveSection()
    {
        var panel = new StackPanel { Spacing = 12 };
        var voice = new ToggleSwitch
        {
            Header = "Räuspern und Piep auch für Voice (Discord)",
            IsOn = _settings.CoughMutesVoice,
            OnContent = "an – Mic ist dann auch in Discord & Co. stumm (Windows-Stummschaltung), Mithören ist in der Zeit ebenfalls still",
            OffContent = "aus – nur Stream, VOD, Aufnahme und OBS",
        };
        var toggle = new ToggleSwitch
        {
            Header = "Hotkey für Räuspern und Piep",
            IsOn = _settings.CoughToggleMode,
            OnContent = "umschalten – einmal drücken an, nochmal aus (für Stream Deck)",
            OffContent = "halten – wirkt, solange die Taste gedrückt ist",
        };
        var behaviour = new StackPanel { Spacing = 6 };
        behaviour.Children.Add(voice);
        behaviour.Children.Add(toggle);
        panel.Children.Add(SettingsDialog.Card("Räuspern & Piep", behaviour));
        var keys = new StackPanel { Spacing = 8 };
        var boxes = new Dictionary<string, TextBox>();
        var values = new Dictionary<string, string>(_settings.Hotkeys);
        foreach (var a in HotkeyDefaults.Actions)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = a.Name, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var id = a.Id;
            var box = new TextBox
            {
                IsReadOnly = true, PlaceholderText = "– keine –",
                Text = HotkeyCombo.TryParse(values.GetValueOrDefault(id), out var cur) ? cur.Display : "",
            };
            AutomationProperties.SetName(box, a.Name);
            box.GotFocus += (_, _) => { if (_hotkeys is not null) _hotkeys.Suspended = true; };
            box.LostFocus += (_, _) => { if (_hotkeys is not null) _hotkeys.Suspended = false; };
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var vk = (int)e.Key;
                if (HotkeyCombo.IsModifierKey(vk) || e.Key is VirtualKey.Menu or VirtualKey.Control or VirtualKey.Shift or VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
                if (e.Key is VirtualKey.Tab) { e.Handled = false; return; }
                if (e.Key is VirtualKey.Back or VirtualKey.Delete) { values[id] = ""; box.Text = ""; return; }
                static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
                var combo = new HotkeyCombo(Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift),
                    Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows), vk);
                if (!HotkeyCombo.TryParse(combo.ToString(), out var ok))
                {
                    box.Text = "";
                    box.PlaceholderText = "Bitte mit Strg, Alt, Umschalt oder Win";
                    return;
                }
                var clash = values.FirstOrDefault(kv => kv.Key != id && HotkeyCombo.TryParse(kv.Value, out var o) && o == ok).Key;
                if (clash is not null)
                {
                    values[clash] = "";
                    if (boxes.TryGetValue(clash, out var other)) other.Text = "";
                }
                values[id] = ok.ToString();
                box.Text = ok.Display;
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            var clear = new Button { Content = "Leeren", Padding = new Thickness(8, 2, 8, 2) };
            clear.Click += (_, _) => { values[id] = ""; box.Text = ""; };
            Grid.SetColumn(clear, 2);
            row.Children.Add(clear);
            boxes[id] = box;
            keys.Children.Add(row);
        }
        var reset = new HyperlinkButton { Content = "Standardbelegung wiederherstellen" };
        reset.Click += (_, _) =>
        {
            foreach (var a in HotkeyDefaults.Actions)
            {
                values[a.Id] = a.DefaultCombo;
                boxes[a.Id].Text = HotkeyCombo.TryParse(a.DefaultCombo, out var c) ? c.Display : "";
            }
        };
        keys.Children.Add(reset);
        panel.Children.Add(SettingsDialog.Card("Globale Hotkeys", keys,
            "Feld anklicken und die Kombination drücken, z. B. Strg+Alt+C. Ohne Strg/Alt/Umschalt/Win gehen nur F13–F24, Pause, Rollen und Ziffernblock. "
            + "Stream Deck: Aktion „Hotkey“ mit derselben Kombination. Entf/Rücktaste leert das Feld."));
        void Apply()
        {
            _settings.CoughMutesVoice = voice.IsOn;
            _settings.CoughToggleMode = toggle.IsOn;
            _settings.Hotkeys = values;
            _mixer.CoughMutesVoice = voice.IsOn;
            ApplyHotkeys();
        }
        return (panel, Apply, () => { if (_hotkeys is not null) _hotkeys.Suspended = false; });
    }

    // --- Dialog: OBS -------------------------------------------------------------------------

    /// <summary>Karte „GAS in OBS“: Plugin installiert? Welche Ausgänge holt OBS gerade ab?</summary>
    private UIElement BuildObsPluginCard()
    {
        var box = new StackPanel { Spacing = 6 };
        var installed = Services.ObsFeedStatus.PluginPath();
        var state = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void Refresh()
        {
            var reading = Services.ObsFeedStatus.ReadByObs();
            state.Text = installed is null
                ? "Plugin nicht installiert – im GAS-Setup die Komponente „GAS-Plugin für OBS“ wählen."
                : reading.Count > 0
                    ? "OBS holt gerade ab: " + string.Join(", ", reading)
                    : "Plugin installiert. OBS holt gerade nichts ab (OBS starten und die Quelle hinzufügen).";
        }
        Refresh();
        var refresh = new Button { Content = "Aktualisieren" };
        refresh.Click += (_, _) => Refresh();
        box.Children.Add(state);
        box.Children.Add(refresh);
        return SettingsDialog.Card("GAS in OBS (ohne Treiber)", box,
            "In OBS: Quellen ▸ + ▸ „GAS Audio (GameDeLux Audio System)“, dann den Ausgang wählen (Stream, VOD, AUX …). " +
            "Was dort ankommt, legst du in GAS mit den Schnellknöpfen fest.");
    }

    /// <summary>Karte „Chat Mic“: läuft es über VB-CABLE zu Discord & Co.?</summary>
    private UIElement BuildChatMicCard()
    {
        var devices = _settingsRenderDevices ?? [];
        var gasDriver = devices.Any(d => d.StartsWith("GAS INTERN CHAT MIC", StringComparison.OrdinalIgnoreCase));
        var cable = devices.Any(d => d.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase));
        var text = gasDriver
            ? "Chat Mic läuft über den GAS-Treiber: in Discord „GAS CHAT MIC OUT“ als Mikrofon wählen."
            : cable
                ? "Chat Mic läuft über VB-CABLE: in Discord, Teams usw. als Mikrofon „CABLE Output (VB-Audio Virtual Cable)“ wählen."
                : _settingsRenderDevices is null
                    ? "Audio-Host nicht verbunden – Status unbekannt."
                    : "VB-CABLE ist nicht installiert. Das GAS-Setup bietet es an (kostenlos von VB-Audio, vb-cable.com).";
        var box = new StackPanel { Spacing = 6 };
        box.Children.Add(new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        return SettingsDialog.Card("Chat Mic für Discord & Co.", box,
            "Ohne eigenen Treiber legt GAS den Ausgang Chat Mic automatisch auf „CABLE Input“. VB-CABLE ist Donationware von VB-Audio.");
    }

    /// <summary>Bereich „OBS“ der Einstellungen: Verbindung und Szenen-Regeln.</summary>
    private (UIElement Content, Action Apply) BuildObsSection()
    {
        var panel = new StackPanel { Spacing = 12 };
        var conn = new StackPanel { Spacing = 10 };
        var enabled = new ToggleSwitch { Header = "Mit OBS verbinden (obs-websocket, in OBS unter Werkzeuge ▸ WebSocket-Servereinstellungen)", IsOn = _settings.ObsEnabled };
        var host = new TextBox { Header = "Adresse", Text = _settings.ObsHost };
        var port = new TextBox { Header = "Port", Text = _settings.ObsPort.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        var pw = new PasswordBox
        {
            Header = "Passwort (aus OBS)",
            PlaceholderText = _settings.ObsPasswordProtected.Length > 0 ? "gespeichert – leer lassen = unverändert" : "kein Passwort gespeichert",
        };
        var hostRow = new Grid { ColumnSpacing = 8 };
        hostRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        hostRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hostRow.Children.Add(host);
        Grid.SetColumn(port, 1);
        hostRow.Children.Add(port);
        conn.Children.Add(enabled);
        conn.Children.Add(hostRow);
        conn.Children.Add(pw);
        conn.Children.Add(new TextBlock { Text = $"Status: {_obsStatus}", FontSize = 12, Opacity = 0.8 });
        panel.Children.Add(BuildObsPluginCard());
        panel.Children.Add(BuildChatMicCard());
        panel.Children.Add(SettingsDialog.Card("Verbindung", conn, "In OBS unter Werkzeuge ▸ WebSocket-Servereinstellungen einschalten; Port und Passwort von dort übernehmen."));
        var sceneCard = new StackPanel { Spacing = 8 };

        IReadOnlyList<ProfileInfo> profiles;
        try { profiles = ProfileStore.List(ProfileStore.DefaultDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { profiles = []; }
        var profileNames = new List<string> { "– Profil bleibt –" };
        profileNames.AddRange(profiles.Select(p => p.Name));

        var rules = _settings.ObsRules.Select(r => r with { }).ToList();
        var scenes = _obsScenes.Concat(rules.Select(r => r.Scene)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var list = new StackPanel { Spacing = 6 };
        void AddRow(string scene)
        {
            var rule = rules.FirstOrDefault(r => string.Equals(r.Scene, scene, StringComparison.OrdinalIgnoreCase));
            if (rule is null) { rule = new ObsSceneRule { Scene = scene }; rules.Add(rule); }
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = scene, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var combo = new ComboBox { ItemsSource = profileNames, HorizontalAlignment = HorizontalAlignment.Stretch };
            combo.SelectedIndex = Math.Max(0, profileNames.IndexOf(rule.Profile));
            var r = rule;
            combo.SelectionChanged += (_, _) => r.Profile = combo.SelectedIndex > 0 ? (string)combo.SelectedItem : "";
            AutomationProperties.SetName(combo, $"Profil für {scene}");
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);
            var mute = new CheckBox { Content = "Mic im Stream stumm", IsChecked = rule.MuteMic };
            mute.Click += (_, _) => r.MuteMic = mute.IsChecked == true;
            Grid.SetColumn(mute, 2);
            row.Children.Add(mute);
            list.Children.Add(row);
        }
        foreach (var sc in scenes) AddRow(sc);
        if (scenes.Count == 0)
            list.Children.Add(new TextBlock { Text = "Noch keine Szenen – OBS verbinden oder Szenennamen unten eintragen.", FontSize = 12, Opacity = 0.7 });
        sceneCard.Children.Add(list);
        var addRow = new Grid { ColumnSpacing = 8 };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var newScene = new TextBox { PlaceholderText = "Szenenname von Hand (z. B. BRB)" };
        var add = new Button { Content = "Hinzufügen" };
        add.Click += (_, _) =>
        {
            var n = newScene.Text.Trim();
            if (n.Length == 0 || scenes.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
            scenes.Add(n);
            AddRow(n);
            newScene.Text = "";
        };
        addRow.Children.Add(newScene);
        Grid.SetColumn(add, 1);
        addRow.Children.Add(add);
        sceneCard.Children.Add(addRow);
        panel.Children.Add(SettingsDialog.Card("Szenen", sceneCard,
            "Was GAS bei welcher OBS-Szene tut. Szenen ohne Eintrag ändern nichts (Mic-Stumm durch eine Szene endet beim Wechsel)."));

        void Apply()
        {
            var before = (_settings.ObsEnabled, _settings.ObsHost, _settings.ObsPort, _settings.ObsPasswordProtected);
            _settings.ObsEnabled = enabled.IsOn;
            _settings.ObsHost = host.Text.Trim();
            if (int.TryParse(port.Text.Trim(), out var p)) _settings.ObsPort = p;
            if (pw.Password.Length > 0) _settings.ObsPasswordProtected = SecretProtector.Protect(pw.Password);
            _settings.ObsRules = rules.Where(r => r.Profile.Length > 0 || r.MuteMic).ToList();
            _settings.Normalize();
            // Verbindung nur neu aufbauen, wenn sich an ihr etwas geändert hat
            if (before != (_settings.ObsEnabled, _settings.ObsHost, _settings.ObsPort, _settings.ObsPasswordProtected)) StartObs();
        }
        return (panel, Apply);
    }
}
