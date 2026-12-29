using GdlStudio.App.Services;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App;

/// <summary>VST3-Effekte je Kanal: Fenster zum Einfügen, Ordnen, Überbrücken und Öffnen der Plugin-Oberfläche.</summary>
public sealed partial class MainWindow
{
    private PluginsViewModel? _plugins;
    private DispatcherQueueTimer? _pluginStateTimer;

    private void InitPlugins()
    {
        _plugins = new PluginsViewModel(_mixer, _sink is null ? null : req => _sink.SendAsync(req, TimeSpan.FromSeconds(30)));
        _mixer.PluginsRequested += (_, s) => _ = ShowPluginsAsync(s);
        _mixer.ProfileApplied += (_, _) => { if (_plugins is not null) _ = _plugins.SyncAllAsync(); };
        // Plugin-Zustände regelmäßig übernehmen, damit Einstellungen im Plugin-Fenster mitgespeichert werden
        _pluginStateTimer = DispatcherQueue.CreateTimer();
        _pluginStateTimer.Interval = TimeSpan.FromSeconds(20);
        _pluginStateTimer.Tick += async (_, _) => { if (_plugins is not null && _mixer.IsEngineConnected) await _plugins.RefreshStatesAsync(); };
        _pluginStateTimer.Start();
    }

    /// <summary>Beim Beenden: letzte Plugin-Zustände holen (höchstens 2 s).</summary>
    private void FlushPluginStates()
    {
        if (_plugins is null || _plugins.TotalCount == 0 || !_mixer.IsEngineConnected) return;
        try { Task.Run(() => _plugins.RefreshStatesAsync()).Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException ex) { AppLog.Write("Plugins: Zustand beim Beenden nicht gelesen: " + ex.InnerException?.Message); }
    }

    private bool _pluginsOpen;

    private async Task ShowPluginsAsync(StripViewModel strip)
    {
        if (_plugins is null || _pluginsOpen) return;
        _pluginsOpen = true;
        try
        {
            if (_plugins.Available.Count == 0 && _mixer.IsEngineConnected) await _plugins.ScanAsync(false);
            var model = strip.Model;
            var panel = new StackPanel { Spacing = 10, MinWidth = 560 };
            var list = new StackPanel { Spacing = 6 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Gdl.Accent"] };
            void Fill()
            {
                list.Children.Clear();
                status.Text = _plugins.Status;
                if (model.Inserts.Count == 0)
                    list.Children.Add(new TextBlock { Text = "Noch keine Plugins in diesem Kanal.", Opacity = 0.7 });
                for (int idx = 0; idx < model.Inserts.Count; idx++)
                {
                    var ins = model.Inserts[idx];
                    var row = new Grid { ColumnSpacing = 6 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    for (int c = 0; c < 5; c++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(new TextBlock { Text = $"{idx + 1}.", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });
                    var state = _plugins.IsFaulted(ins) ? "  ⚠ abgestürzt – aus" : !_plugins.IsLoaded(ins) ? "  (nicht geladen)" : ins.Bypass ? "  (überbrückt)" : "";
                    var name = new TextBlock { Text = ins.Name + state, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                    ToolTipService.SetToolTip(name, ins.Path);
                    Grid.SetColumn(name, 1);
                    row.Children.Add(name);
                    Button Btn(string text, string tip, int col, Func<Task> act, bool enabled = true)
                    {
                        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), IsEnabled = enabled };
                        ToolTipService.SetToolTip(b, tip);
                        b.Click += async (_, _) => { await act(); Fill(); };
                        Grid.SetColumn(b, col);
                        row.Children.Add(b);
                        return b;
                    }
                    Btn("Fenster", "Oberfläche des Plugins öffnen", 2, () => _plugins.OpenEditorAsync(model, ins), _plugins.IsLoaded(ins) && !_plugins.IsFaulted(ins));
                    Btn(ins.Bypass ? "Ein" : "Aus", ins.Bypass ? "Plugin wieder einschalten" : "Plugin überbrücken (bleibt geladen)", 3, () => _plugins.SetBypassAsync(model, ins, !ins.Bypass));
                    Btn("↑", "Früher in der Kette", 4, () => _plugins.MoveAsync(model, ins, -1), idx > 0);
                    Btn("↓", "Später in der Kette", 5, () => _plugins.MoveAsync(model, ins, +1), idx < model.Inserts.Count - 1);
                    Btn("Entfernen", "Plugin aus dem Kanal nehmen", 6, () => _plugins.RemoveAsync(model, ins));
                    list.Children.Add(row);
                }
            }
            panel.Children.Add(new TextBlock
            {
                Text = "Reihenfolge: eingebaute Effekte (Gate, EQ, Kompressor, Stimme, Ducking) → diese Plugins → Fader. Nur VST3-Effekte; abstürzende Plugins schaltet GAS ab, der Ton läuft weiter.",
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8,
            });
            panel.Children.Add(list);
            var addRow = new Grid { ColumnSpacing = 8 };
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var pick = new ComboBox { Header = "Plugin hinzufügen", HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420, PlaceholderText = "– Plugin wählen –" };
            void FillPick()
            {
                pick.Items.Clear();
                foreach (var p in _plugins.Available) pick.Items.Add($"{p.Title}  ·  {p.Category.Replace("Fx|", "", StringComparison.Ordinal)}");
            }
            FillPick();
            addRow.Children.Add(pick);
            var add = new Button { Content = "Einfügen", VerticalAlignment = VerticalAlignment.Bottom };
            add.Click += async (_, _) =>
            {
                if (pick.SelectedIndex < 0 || pick.SelectedIndex >= _plugins.Available.Count) return;
                add.IsEnabled = false;
                status.Text = "Lade Plugin …";
                await _plugins.AddAsync(model, _plugins.Available[pick.SelectedIndex]);
                add.IsEnabled = true;
                Fill();
            };
            Grid.SetColumn(add, 1);
            addRow.Children.Add(add);
            var rescan = new Button { Content = "Neu suchen", VerticalAlignment = VerticalAlignment.Bottom };
            ToolTipService.SetToolTip(rescan, "VST3-Ordner neu durchsuchen (nach dem Installieren neuer Plugins)");
            rescan.Click += async (_, _) =>
            {
                rescan.IsEnabled = false;
                status.Text = "Suche Plugins … (kann bei vielen Plugins etwas dauern)";
                await _plugins.ScanAsync(true);
                FillPick();
                status.Text = _plugins.Status;
                rescan.IsEnabled = true;
            };
            Grid.SetColumn(rescan, 2);
            addRow.Children.Add(rescan);
            panel.Children.Add(addRow);
            panel.Children.Add(status);
            Fill();
            var dlg = new ContentDialog
            {
                Title = $"Plugins (VST3) – {strip.Name}",
                Content = new ScrollViewer { Content = panel, MaxHeight = 600 },
                CloseButtonText = "Schließen", XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme,
            };
            await dlg.ShowAsync();
            strip.RefreshAll();
        }
        finally { _pluginsOpen = false; }
    }
}
