using GdlStudio.Core.Mvvm;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Taste im Control Room (Monitor- und Stream-Zug): MON/STR schalten, was auf dem Monitor zu hören ist
/// (Personal Mix oder Stream Preview). Abhören einzelner Subgroups ist noch nicht gebaut – SUB-Tasten sind gesperrt.
/// </summary>
public sealed class ControlRoomButtonViewModel : ObservableObject
{
    private readonly Func<bool> _isOn;
    private readonly Func<string> _toolTip;

    public ControlRoomButtonViewModel(string label, Func<bool> isOn, Action? action, Func<string> toolTip)
    {
        Label = label;
        _isOn = isOn;
        _toolTip = toolTip;
        ToggleCommand = new RelayCommand(() => action?.Invoke(), () => action is not null);
    }

    public string Label { get; }
    /// <summary>Optional: Mausrad (z. B. Mithören-Pegel am Mic-MON), Schritte ±1.</summary>
    public Action<int>? Wheel { get; init; }
    public bool IsOn => _isOn();
    public string ToolTip => _toolTip();
    public RelayCommand ToggleCommand { get; }

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(ToolTip));
    }
}
