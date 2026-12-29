using System.ComponentModel;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Session;
using GdlStudio.App.Services;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace GdlStudio.App.Controls;

public sealed partial class ChannelStrip : UserControl, INotifyPropertyChanged
{
    private StripViewModel? _vm;

    public ChannelStrip()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as StripViewModel);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Im Sends-on-Fader-Modus wird der Faderbereich in der Send-Farbe umrandet.</summary>
    /// <summary>Faderebene: grün = dein Pegel (MAIN), rot = Stream-Pegel, lila = anderer Bus.</summary>
    public Brush SendsBorderBrush => (Brush)Application.Current.Resources[_vm?.IsShowingSend != true ? "Gdl.Border" : _vm.SendLayerRole switch
    {
        GdlStudio.Core.Session.GasRoles.Monitor => "Gdl.Accent",
        GdlStudio.Core.Session.GasRoles.Stream => "Gdl.MeterHigh",
        _ => "Gdl.SendsOnFader",
    }];

    private void Attach(StripViewModel? vm)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
        UpdateSectionLayout();
        RaiseLayout();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SendsBorderBrush)));
    }

    // --- CONSOLE V2: kompakte Darstellung im Control Room, Abschnittsband ------

    public static readonly DependencyProperty IsControlRoomProperty = DependencyProperty.Register(
        nameof(IsControlRoom), typeof(bool), typeof(ChannelStrip), new PropertyMetadata(false, (d, _) => ((ChannelStrip)d).RaiseLayout()));

    /// <summary>Im Control Room ohne Gain/Pan/DSP/XY und ohne Abschnittsband (Monitor/Stream wie im Entwurf).</summary>
    public bool IsControlRoom { get => (bool)GetValue(IsControlRoomProperty); set => SetValue(IsControlRoomProperty, value); }

    public Visibility BandVisibility => IsControlRoom ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DeviceVisibility => IsControlRoom ? Visibility.Visible : Visibility.Collapsed;
    public string DeviceCaption => $"Device ({_vm?.Name})";
    public Visibility FullVisibility => IsControlRoom ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DspVisibility => !IsControlRoom && _vm?.HasAudio == true ? Visibility.Visible : Visibility.Collapsed;
    public Visibility XyVisibility => !IsControlRoom && _vm?.HasAudio == true ? Visibility.Visible : Visibility.Collapsed;

    private void RaiseLayout()
    {
        foreach (var n in new[] { nameof(BandVisibility), nameof(FullVisibility), nameof(DspVisibility), nameof(XyVisibility), nameof(DeviceVisibility), nameof(DeviceCaption) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        // Control Room: keine Abschnittszeile – der Platz geht an Fader und Ausgangskarten
        if (BandRow is not null) BandRow.Height = new GridLength(IsControlRoom ? 0 : 34);
        UpdateSectionLayout();
    }

    // Abschnitte: Abstand vor einem neuen Bereich, Band läuft bis zum letzten Kanal des Bereichs durch.
    private void UpdateSectionLayout()
    {
        if (IsControlRoom || _vm is null)
        {
            Margin = new Thickness(0, 0, 4, 0);
            return;
        }
        var first = _vm.Mixer.VisibleStrips.Count > 0 && ReferenceEquals(_vm.Mixer.VisibleStrips[0], _vm);
        Margin = new Thickness(_vm.IsSectionStart && !first ? 10 : 0, 0, 4, 0);
        // Kasten: links rund + Rand am ersten Kanal, rechts am letzten; dazwischen durchgehend
        SectionBand.Margin = new Thickness(0, 0, _vm.IsSectionEnd ? 0 : -4, 5);
        SectionBand.BorderThickness = new Thickness(_vm.IsSectionStart ? 1 : 0, 1, _vm.IsSectionEnd ? 1 : 0, 1);
        SectionBand.CornerRadius = new CornerRadius(_vm.IsSectionStart ? 4 : 0, _vm.IsSectionEnd ? 4 : 0, _vm.IsSectionEnd ? 4 : 0, _vm.IsSectionStart ? 4 : 0);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StripViewModel.IsSectionStart) or nameof(StripViewModel.IsSectionEnd) or "" or null) UpdateSectionLayout();
        if (e.PropertyName is nameof(StripViewModel.IsShowingSend) or nameof(StripViewModel.SendLayerRole) or "" or null)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SendsBorderBrush)));
    }

    private void OnEyeClick(object sender, RoutedEventArgs e) => _vm?.ToggleHidden();

    private void OnGearClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not FrameworkElement anchor) return;
        BuildHeaderMenu(_vm, true).ShowAt(anchor);
    }

    private void OnHeaderTapped(object sender, TappedRoutedEventArgs e) => _vm?.SelectCommand.Execute(null);

    private bool _sourceMenuOpen;

    // Quellenauswahl: Liste kommt live vom Host (laufende Programme mit Ton, angeschlossene Geräte).
    private void OnSourceTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_vm is { CanChooseOutput: true }) ShowOutputMenu(sender);
        else ShowSourceMenu(sender);
    }

    // Ausgang eines AUX-Busses / Kopfhörer / Lautsprecher: beliebiges Wiedergabegerät (außer GDL-Geräten).
    private async void ShowOutputMenu(object sender)
    {
        var vm = _vm;
        if (vm is null || _sourceMenuOpen || sender is not FrameworkElement anchor) return;
        _sourceMenuOpen = true;
        try
        {
            var mixer = vm.Mixer;
            SourceCatalog? catalog = null;
            if (mixer.SourceProvider is { } provider) catalog = await provider();
            var menu = new MenuFlyout();
            var current = vm.Model.OutputBinding;
            MenuFlyoutItem Item(string text, string binding, string label, string? glyph = null)
            {
                var item = new MenuFlyoutItem { Text = (binding == current ? "✓ " : "") + text };
                if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
                item.Click += (_, _) => mixer.SetOutputDevice(vm, binding, label);
                return item;
            }
            menu.Items.Add(new MenuFlyoutItem { Text = $"Ausgang für {vm.Name}", IsEnabled = false });
            menu.Items.Add(Item("Windows-Standardgerät", OutputBindings.Default, "Windows-Standardgerät", "\uE7F5"));
            if (catalog is null)
            {
                menu.Items.Add(new MenuFlyoutItem { Text = "Keine Verbindung zum Audio-Host – Liste nicht verfügbar", IsEnabled = false });
            }
            else
            {
                int n = 0;
                foreach (var name in catalog.Render)
                {
                    // GDL-Geräte werden selbst abgegriffen – Ausgabe darauf würde rückkoppeln.
                    if (SettingsViewModel.IsGdlDevice(name)) continue;
                    var label = InputBindings.StripDriverSuffix(name);
                    menu.Items.Add(Item(name, OutputBindings.Device(name), label, "\uE767"));
                    ++n;
                }
                if (n == 0) menu.Items.Add(new MenuFlyoutItem { Text = "Keine Wiedergabegeräte", IsEnabled = false });
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item("Kein Ausgang", "", "nicht zugewiesen", "\uE711"));
            menu.ShowAt(anchor);
        }
        finally { _sourceMenuOpen = false; }
    }

    private async void ShowSourceMenu(object sender)
    {
        var vm = _vm;
        if (vm is null || !vm.CanChooseSource || _sourceMenuOpen || sender is not FrameworkElement anchor) return;
        _sourceMenuOpen = true;
        try
        {
            var mixer = vm.Mixer;
            SourceCatalog? catalog = null;
            if (mixer.SourceProvider is { } provider) catalog = await provider();
            var menu = new MenuFlyout();
            var current = vm.Model.InputBinding;

            MenuFlyoutItem Item(string text, string binding, string label, string? glyph = null)
            {
                var item = new MenuFlyoutItem { Text = (binding == current ? "✓ " : "") + text };
                if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
                item.Click += (_, _) => mixer.SetInputSource(vm, binding, label);
                return item;
            }

            menu.Items.Add(Item("Hauptmikrofon (Einstellungen)", InputBindings.MainMic, "Hauptmikrofon", "\uE720"));
            menu.Items.Add(Item("GAS Soundboard (Pads)", GdlStudio.Core.ViewModels.SoundboardViewModel.PlayerBinding, "GAS Soundboard", "\uE8A9"));
            if (catalog is null)
            {
                menu.Items.Add(new MenuFlyoutItem { Text = "Keine Verbindung zum Audio-Host – Liste nicht verfügbar", IsEnabled = false });
            }
            else
            {
                var apps = new MenuFlyoutSubItem { Text = "Programm", Icon = new FontIcon { Glyph = "\uE71D" } };
                foreach (var a in catalog.Apps)
                    apps.Items.Add(Item(a.Active ? $"{a.Name}  ● spielt" : a.Name, InputBindings.App(a.Exe), a.Name));
                if (catalog.Apps.Count == 0)
                    apps.Items.Add(new MenuFlyoutItem { Text = "Kein Programm hat bisher Ton ausgegeben", IsEnabled = false });
                menu.Items.Add(apps);

                var mics = new MenuFlyoutSubItem { Text = "Mikrofon / Eingang", Icon = new FontIcon { Glyph = "\uE720" } };
                foreach (var name in catalog.Capture)
                    if (!SettingsViewModel.IsGdlDevice(name)) mics.Items.Add(Item(name, InputBindings.Mic(name), name));
                if (mics.Items.Count == 0) mics.Items.Add(new MenuFlyoutItem { Text = "Keine Aufnahmegeräte", IsEnabled = false });
                menu.Items.Add(mics);

                var outs = new MenuFlyoutSubItem { Text = "Wiedergabegerät abgreifen", Icon = new FontIcon { Glyph = "\uE7F5" } };
                foreach (var name in catalog.Render)
                {
                    // GDL-Einspeisungen tragen die eigenen Busse – Abgreifen würde rückkoppeln.
                    if (SettingsViewModel.IsGdlInternal(name)) continue;
                    var label = InputBindings.StripDriverSuffix(name);
                    outs.Items.Add(Item(name, InputBindings.Loopback(name), label));
                }
                if (outs.Items.Count == 0) outs.Items.Add(new MenuFlyoutItem { Text = "Keine Wiedergabegeräte", IsEnabled = false });
                menu.Items.Add(outs);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item("Keine Quelle", InputBindings.None, "Keine Quelle", "\uE711"));
            menu.ShowAt(anchor);
        }
        finally { _sourceMenuOpen = false; }
    }

    // --- Reiter / Reihenfolge (Rechtsklick auf den Kanalkopf) ---------------------

    private void OnHeaderRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (_vm is null || sender is not FrameworkElement anchor) return;
        BuildHeaderMenu(_vm, false).ShowAt(anchor, e.GetPosition(anchor));
        e.Handled = true;
    }

    /// <summary>Kanalmenü (Zahnrad/Rechtsklick): Quelle bzw. Gerät, Umbenennen, Fat Channel, Sidetone, Reihenfolge, Reiter.</summary>
    private MenuFlyout BuildHeaderMenu(StripViewModel vm, bool withRoute)
    {
        var mixer = vm.Mixer;
        var menu = new MenuFlyout();
        if (withRoute && vm.CanChooseRoute)
        {
            var route = new MenuFlyoutItem { Text = vm.CanChooseOutput ? "Ausgabegerät wählen …" : "Quelle wählen …", Icon = new FontIcon { Glyph = "\uE7F5" } };
            route.Click += (_, _) => { if (vm.CanChooseOutput) ShowOutputMenu(NameText); else ShowSourceMenu(NameText); };
            menu.Items.Add(route);
        }
        var visible = mixer.VisibleStrips.Contains(vm);
        var left = new MenuFlyoutItem { Text = "Nach links", Icon = new FontIcon { Glyph = "\uE72B" }, IsEnabled = visible && mixer.VisibleStrips.IndexOf(vm) > 0 };
        left.Click += (_, _) => mixer.MoveStripBy(vm, -1);
        var right = new MenuFlyoutItem { Text = "Nach rechts", Icon = new FontIcon { Glyph = "\uE72A" }, IsEnabled = visible && mixer.VisibleStrips.IndexOf(vm) < mixer.VisibleStrips.Count - 1 };
        right.Click += (_, _) => mixer.MoveStripBy(vm, +1);
        var rename = new MenuFlyoutItem { Text = "Umbenennen (F2)", Icon = new FontIcon { Glyph = "\uE8AC" } };
        rename.Click += (_, _) => BeginRename();
        menu.Items.Add(rename);
        if (vm.HasAudio)
        {
            var fat = new MenuFlyoutItem { Text = "Fat Channel öffnen", Icon = new FontIcon { Glyph = "\uE9E9" } };
            fat.Click += (_, _) => vm.OpenFatChannel();
            menu.Items.Add(fat);
            var vst = new MenuFlyoutItem
            {
                Text = vm.Model.Inserts.Count > 0 ? $"Plugins (VST3) … ({vm.Model.Inserts.Count})" : "Plugins (VST3) …",
                Icon = new FontIcon { Glyph = "\uE943" },
            };
            vst.Click += (_, _) => vm.Mixer.RequestPlugins(vm);
            menu.Items.Add(vst);
        }
        if (vm.Kind == StripKind.Input && GasRoles.IsMic(vm.Model.Role)) menu.Items.Add(SidetoneMenu(vm));
        var hide = new MenuFlyoutItem { Text = "Kanal ausblenden", Icon = new FontIcon { Glyph = "\uED1A" } };
        hide.Click += (_, _) => vm.Mixer.SetStripHidden(vm, true);
        if (!IsControlRoom) menu.Items.Add(hide);
        if (vm.CanArm)
        {
            var arm = new ToggleMenuFlyoutItem { Text = "Aufnahme scharf (REC)", IsChecked = vm.RecordArm, Icon = new FontIcon { Glyph = "\uE7C8" } };
            arm.Click += (_, _) => vm.RecordArm = arm.IsChecked;
            menu.Items.Add(arm);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(left);
        menu.Items.Add(right);
        menu.Items.Add(new MenuFlyoutSeparator());

        var tabs = new MenuFlyoutSubItem { Text = "In Reiter anzeigen", Icon = new FontIcon { Glyph = "\uE8A9" } };
        foreach (var t in mixer.Session.Tabs)
        {
            var tab = t;
            var item = new ToggleMenuFlyoutItem { Text = tab.Name, IsChecked = mixer.IsInTab(tab, vm) };
            item.Click += (_, _) => mixer.SetStripInTab(tab, vm, item.IsChecked);
            tabs.Items.Add(item);
        }
        if (tabs.Items.Count > 0) tabs.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = "Neuer Reiter mit diesem Kanal", Icon = new FontIcon { Glyph = "\uE710" } };
        create.Click += (_, _) => mixer.AddTab("", [vm.Id]);
        tabs.Items.Add(create);
        menu.Items.Add(tabs);

        var subs = new MenuFlyoutSubItem { Text = "Sub-Knöpfe am Eingang", Icon = new FontIcon { Glyph = "\uE8A1" } };
        foreach (var (n, label) in new[] { (0, "Keine"), (2, "Sub 1 + 2"), (4, "Sub 1–4"), (8, "Alle") })
        {
            var count = n;
            var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = mixer.SubButtonCount == count };
            item.Click += (_, _) => mixer.SubButtonCount = count;
            subs.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(subs);

        if (mixer.CurrentTab?.Model is { } current)
        {
            var remove = new MenuFlyoutItem { Text = $"Aus „{current.Name}“ entfernen", Icon = new FontIcon { Glyph = "\uE738" } };
            remove.Click += (_, _) => mixer.SetStripInTab(current, vm, false);
            menu.Items.Add(remove);
        }
        return menu;
    }

    /// <summary>Sidetone (eigene Stimme nur im Monitor): an/aus, Pegel, Abgriff.</summary>
    private static MenuFlyoutSubItem SidetoneMenu(StripViewModel vm)
    {
        var st = vm.Model.Sidetone;
        var mixer = vm.Mixer;
        var sub = new MenuFlyoutSubItem { Text = st.Enabled ? $"Sidetone: an ({st.GainDb:0} dB)" : "Sidetone: aus", Icon = new FontIcon { Glyph = "\uE7F6" } };
        var on = new ToggleMenuFlyoutItem { Text = "Eigene Stimme im Monitor hören", IsChecked = st.Enabled };
        on.Click += (_, _) => mixer.SetSidetone(vm, on.IsChecked);
        sub.Items.Add(on);
        sub.Items.Add(new MenuFlyoutSeparator());
        foreach (var db in new[] { -30.0, -20.0, -12.0, -6.0, 0.0 })
        {
            var v = db;
            var item = new ToggleMenuFlyoutItem { Text = $"Pegel {v:0} dB", IsChecked = Math.Abs(st.GainDb - v) < 0.01 };
            item.Click += (_, _) => mixer.SetSidetone(vm, true, v);
            sub.Items.Add(item);
        }
        sub.Items.Add(new MenuFlyoutSeparator());
        foreach (var (tap, label) in new[] { (SidetoneTap.Clean, "Abgriff: Clean (vor Effekten)"), (SidetoneTap.Processed, "Abgriff: Processed (nach Effekten)"), (SidetoneTap.FollowFader, "Abgriff: folgt dem Fader") })
        {
            var t = tap;
            var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = st.Tap == t };
            item.Click += (_, _) => mixer.SetSidetone(vm, st.Enabled, null, t);
            sub.Items.Add(item);
        }
        var preview = new ToggleMenuFlyoutItem { Text = "Auch in Stream Preview hören", IsChecked = st.InStreamPreview };
        preview.Click += (_, _) => { st.InStreamPreview = preview.IsChecked; mixer.SetSidetone(vm, st.Enabled); vm.Mixer.RecommitGraph(); };
        sub.Items.Add(new MenuFlyoutSeparator());
        sub.Items.Add(preview);
        return sub;
    }

    // --- Verschieben per Ziehen -------------------------------------------------

    private const string DragFormat = "GdlStudio.Strip";

    private void OnHeaderDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        // Ziehen nur im Layout-Modus (CONSOLE V2, Kap. 12): kein versehentliches Umsortieren beim Bedienen.
        if (_vm is null || !_vm.Mixer.IsLayoutEditing) { args.Cancel = true; return; }
        args.Data.Properties[DragFormat] = _vm.Id.ToString();
        args.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        args.AllowedOperations = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
    }

    private static Guid? DraggedId(DragEventArgs e) =>
        e.DataView.Properties.TryGetValue(DragFormat, out var v) && v is string s && Guid.TryParse(s, out var id) ? id : null;

    private void OnStripDragOver(object sender, DragEventArgs e)
    {
        if (_vm is null || !_vm.Mixer.IsLayoutEditing || DraggedId(e) is not { } id || id == _vm.Id) return;
        e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Hierhin verschieben";
        DropMarker.Visibility = Visibility.Visible;
    }

    private void OnStripDragLeave(object sender, DragEventArgs e) => DropMarker.Visibility = Visibility.Collapsed;

    private void OnStripDrop(object sender, DragEventArgs e)
    {
        DropMarker.Visibility = Visibility.Collapsed;
        if (_vm is null || DraggedId(e) is not { } id || id == _vm.Id) return;
        if (_vm.Mixer.Find(id) is { } dragged && _vm.Mixer.VisibleStrips.Contains(dragged)) _vm.Mixer.MoveStrip(dragged, _vm);
    }

    private void OnGestureCompleted(object? sender, EventArgs e) => _vm?.EndGesture();

    private void OnDspRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (_vm is not { } vm || sender is not FrameworkElement { Tag: string tag } anchor || !Enum.TryParse<DspKind>(tag, out var kind)) return;
        var menu = new MenuFlyout();
        Action? afterClose = null;
        var name = MixerViewModel.DspName(kind);
        var toggle = new MenuFlyoutItem { Text = vm.IsDspOn(kind) ? $"{name} ausschalten" : $"{name} einschalten" };
        toggle.Click += (_, _) => vm.SetDspOn(kind, !vm.IsDspOn(kind));
        menu.Items.Add(toggle);
        // Schnellwahl: Tempo beim Ducking, Effekte beim Stimmenverzerrer
        if (kind == DspKind.Duck)
        {
            var tempo = new MenuFlyoutSubItem { Text = $"Tempo ({vm.DuckTempoName})" };
            foreach (var t in DuckTempo.All)
            {
                var item = new ToggleMenuFlyoutItem { Text = $"{t.Name} – runter {t.AttackMs:0} ms, hält {t.HoldMs:0} ms, zurück {t.ReleaseMs:0} ms", IsChecked = t.Matches(vm.Model.Dynamics) };
                item.Click += (_, _) => { vm.DspView = DspView.Duck; vm.SetDuckTempo(t); };
                tempo.Items.Add(item);
            }
            menu.Items.Add(tempo);
        }
        if (kind == DspKind.Vox)
        {
            var fx = new MenuFlyoutSubItem { Text = $"Effekt ({vm.VoxPresetName})" };
            foreach (var p in VoxPresets.All)
            {
                var item = new ToggleMenuFlyoutItem { Text = p.Name == "Normal" ? "Normal (aus)" : p.Name, IsChecked = vm.VoxOn ? p.Matches(vm.Model.Dynamics) : p.Name == "Normal" };
                item.Click += (_, _) => { vm.DspView = DspView.Vox; vm.SetVoxPreset(p); };
                fx.Items.Add(item);
            }
            menu.Items.Add(fx);
        }
        var reset = new MenuFlyoutItem { Text = $"{name} zurücksetzen", Icon = new FontIcon { Glyph = "\uE777" } };
        reset.Click += (_, _) => { vm.DspView = (DspView)((int)kind + 1); vm.ResetCurrentView(); };
        var all = new MenuFlyoutItem { Text = "Ganzen Kanal-DSP zurücksetzen (EQ, Comp, Gate, Duck, Vox, Limiter)" };
        all.Click += (_, _) => vm.ResetAllDsp();
        var xy = new MenuFlyoutItem { Text = "Zurück zum XY-Feld", Icon = new FontIcon { Glyph = "\uE7AD" } };
        xy.Click += (_, _) => vm.ShowXy();
        var big = new MenuFlyoutItem { Text = "Großer Editor …" };
        big.Click += (_, _) =>
        {
            vm.DspView = (DspView)((int)kind + 1);
            // Erst öffnen, wenn das Menü ganz zu ist: ein Flyout während eines offenen MenuFlyouts lehnt WinUI ab
            // (E_INVALIDARG), und danach bleiben weitere Popups gestört.
            afterClose = () => ShowEditor(vm, kind, anchor);
        };
        menu.Items.Add(reset);
        menu.Items.Add(all);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(xy);
        menu.Items.Add(big);
        menu.Closed += (_, _) =>
        {
            if (afterClose is not { } run) return;
            afterClose = null;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => run());
        };
        menu.ShowAt(anchor, e.GetPosition(anchor));
        e.Handled = true;
    }

    /// <summary>Mausrad auf einer Control-Room-Taste (z. B. Mic-MON = Mithören-Pegel).</summary>
    private void OnControlRoomWheel(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ControlRoomButtonViewModel b } el || b.Wheel is not { } wheel) return;
        var steps = Math.Sign(e.GetCurrentPoint(el).Properties.MouseWheelDelta);
        if (steps != 0) wheel(steps);
        e.Handled = true;
    }

    private void OnDspClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not FrameworkElement { Tag: string tag }) return;
        if (tag == "Xy") { _vm.ShowXy(); return; }
        if (Enum.TryParse<DspKind>(tag, out var kind)) _vm.ClickDsp(kind);
    }

    // --- Großer DSP-Editor mit Zahlenfeldern ----------------------------------------------

    private void OnDspExpandClick(object sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || sender is not FrameworkElement anchor || vm.DspView == DspView.Xy) return;
        ShowEditor(vm, (DspKind)((int)vm.DspView - 1), anchor);
    }

    private static void ShowEditor(StripViewModel vm, DspKind kind, FrameworkElement anchor)
    {
        try
        {
            var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Auto, Content = DspEditors.Build(vm, kind) };
            flyout.Closed += (_, _) => vm.EndGesture();
            flyout.ShowAt(anchor);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Großer Editor ({kind}) nicht geöffnet: {ex.Message}");
        }
    }


    // --- Umbenennen: Doppelklick auf den Namen oder F2 --------------------------

    private bool _renaming;

    private void OnNameDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        BeginRename();
        e.Handled = true;
    }

    private void OnStripKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.F2 || _renaming || e.OriginalSource is TextBox) return;
        BeginRename();
        e.Handled = true;
    }

    private void BeginRename()
    {
        if (_vm is null) return;
        _renaming = true;
        RenameBox.Text = _vm.Name;
        NameText.Visibility = Visibility.Collapsed;
        RenameBox.Visibility = Visibility.Visible;
        RenameBox.Focus(FocusState.Programmatic);
        RenameBox.SelectAll();
    }

    private void EndRename(bool commit)
    {
        if (!_renaming) return;
        _renaming = false;
        if (commit) _vm?.Rename(RenameBox.Text);
        RenameBox.Visibility = Visibility.Collapsed;
        NameText.Visibility = Visibility.Visible;
    }

    private void OnRenameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { EndRename(true); e.Handled = true; }
        else if (e.Key == VirtualKey.Escape) { EndRename(false); e.Handled = true; }
    }

    private void OnRenameLostFocus(object sender, RoutedEventArgs e) => EndRename(true);

    private void OnDbKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || sender is not TextBox box) return;
        Commit(box);
        e.Handled = true;
    }

    private void OnDbLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) Commit(box);
    }

    private void Commit(TextBox box)
    {
        if (_vm is null) return;
        if (!_vm.TrySetFaderText(box.Text)) box.Text = _vm.FaderText;  // ungültige Eingabe verwerfen
    }
}
