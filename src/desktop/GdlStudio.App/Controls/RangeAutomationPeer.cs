using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace GdlStudio.App.Controls;

public interface IRangeHost
{
    double Value { get; set; }
    double Minimum { get; }
    double Maximum { get; }
    double SmallChange { get; }
    double LargeChange { get; }
    string ValueText { get; }
}

/// <summary>Screenreader-Unterstützung für Fader und Drehregler (UIA RangeValue-Muster).</summary>
public sealed partial class RangeAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider
{
    private readonly IRangeHost _host;

    public RangeAutomationPeer(FrameworkElement owner, IRangeHost host) : base(owner) => _host = host;

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
    protected override string GetClassNameCore() => Owner.GetType().Name;
    protected override string GetItemStatusCore() => _host.ValueText;

    public bool IsReadOnly => !((Microsoft.UI.Xaml.Controls.Control)Owner).IsEnabled;
    public double LargeChange => _host.LargeChange;
    public double Maximum => _host.Maximum;
    public double Minimum => _host.Minimum;
    public double SmallChange => _host.SmallChange;
    public double Value => _host.Value;
    public void SetValue(double value) => _host.Value = Math.Clamp(value, Minimum, Maximum);

    public void RaiseValueChanged(double oldValue, double newValue) =>
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, oldValue, newValue);
}
