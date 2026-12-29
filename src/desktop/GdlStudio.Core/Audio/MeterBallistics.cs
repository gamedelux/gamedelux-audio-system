namespace GdlStudio.Core.Audio;

/// <summary>
/// Anzeige-Ballistik eines LED-Meters: sofortiger Anstieg, Abfall mit fester
/// dB-Rate, Peak-Hold mit Haltezeit und Clip-Anzeige, die erst per Klick zurückgesetzt wird.
/// Eingabe sind echte Peak-Werte der Engine (linear), keine Simulation.
/// </summary>
public sealed class MeterBallistics
{
    public double DecayDbPerSecond { get; set; } = 20.0;
    public double PeakHoldSeconds { get; set; } = 1.5;
    public double FloorDb { get; init; } = -90.0;

    public double DisplayDb { get; private set; } = double.NegativeInfinity;
    public double PeakHoldDb { get; private set; } = double.NegativeInfinity;
    public bool ClipLatched { get; private set; }

    private double _holdRemaining;

    /// <param name="peakLinear">Höchster Abtastwert seit dem letzten Update.</param>
    /// <param name="dtSeconds">Zeit seit dem letzten Update.</param>
    public void Update(double peakLinear, double dtSeconds)
    {
        var inDb = peakLinear > 0 ? 20 * Math.Log10(peakLinear) : double.NegativeInfinity;
        if (peakLinear >= 1.0) ClipLatched = true;

        var decayed = double.IsNegativeInfinity(DisplayDb) ? DisplayDb : DisplayDb - DecayDbPerSecond * dtSeconds;
        if (decayed < FloorDb) decayed = double.NegativeInfinity;
        DisplayDb = Math.Max(inDb, decayed);

        if (inDb >= PeakHoldDb)
        {
            PeakHoldDb = inDb;
            _holdRemaining = PeakHoldSeconds;
        }
        else
        {
            _holdRemaining -= dtSeconds;
            if (_holdRemaining <= 0) PeakHoldDb = DisplayDb;
        }
    }

    public void ResetClip() => ClipLatched = false;

    public void Reset()
    {
        DisplayDb = PeakHoldDb = double.NegativeInfinity;
        _holdRemaining = 0;
        ClipLatched = false;
    }
}
