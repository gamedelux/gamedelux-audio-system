using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

/// <summary>Reiter der Kanalleiste: fester Bereich (Alle, Inputs …) oder eigener Reiter des Benutzers.</summary>
public sealed class MixerTabViewModel : ObservableObject
{
    private bool _isSelected;

    public MixerTabViewModel(MixerBank bank, string name)
    {
        Bank = bank;
        _builtInName = name;
    }

    public MixerTabViewModel(MixerTabModel model)
    {
        Model = model;
        _builtInName = "";
    }

    private readonly string _builtInName;

    /// <summary>Null bei festen Bereichen.</summary>
    public MixerTabModel? Model { get; }
    public MixerBank Bank { get; }
    public bool IsCustom => Model is not null;
    public string Name => Model?.Name ?? _builtInName;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    internal void RefreshName() => OnPropertyChanged(nameof(Name));
}
