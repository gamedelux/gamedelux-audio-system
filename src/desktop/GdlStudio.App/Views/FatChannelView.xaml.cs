using System.ComponentModel;
using GdlStudio.App.Controls;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GdlStudio.App.Views;

/// <summary>Fat Channel: baut für den gewählten Kanal alle großen DSP-Editoren auf.</summary>
public sealed partial class FatChannelView : UserControl
{
    private FatChannelViewModel? _vm;
    private StripViewModel? _built;

    public FatChannelView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as FatChannelViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => { Attach(DataContext as FatChannelViewModel); Build(); };
    }

    private void Attach(FatChannelViewModel? vm)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (vm is not null) vm.PropertyChanged += OnVmChanged;
        Build();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FatChannelViewModel.Strip) or "" or null) Build();
    }

    private Border Card(FrameworkElement content) => new()
    {
        Child = content,
        Padding = new Thickness(12),
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        BorderBrush = (Brush)Application.Current.Resources["Gdl.Border"],
        Background = (Brush)Application.Current.Resources["Gdl.StripBody"],
    };

    private void Build()
    {
        var strip = _vm?.Strip;
        if (ReferenceEquals(strip, _built) && Host.Children.Count > 0) return;
        _built = strip;
        Host.Children.Clear();
        if (strip is null || !strip.HasAudio)
        {
            Host.Children.Add(new TextBlock { Text = "Kanal antippen (Kanalkopf), dann erscheinen hier seine EQ- und Dynamics-Editoren.", Foreground = (Brush)Application.Current.Resources["Gdl.TextSecondary"] });
            return;
        }
        Host.Children.Add(Card(DspEditors.Build(strip, DspKind.Eq, 1060)));
        Host.Children.Add(Row(DspKind.Comp, DspKind.Gate));
        Host.Children.Add(Row(DspKind.Duck, DspKind.Limit));
        Host.Children.Add(Card(DspEditors.Build(strip, DspKind.Vox, 1060)));

        StackPanel Row(DspKind a, DspKind b)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            row.Children.Add(Card(DspEditors.Build(strip, a, 509)));
            row.Children.Add(Card(DspEditors.Build(strip, b, 509)));
            return row;
        }
    }
}
