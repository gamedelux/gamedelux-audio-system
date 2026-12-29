namespace GdlStudio.Core.Audio;

/// <summary>Statische Kennlinien für die Dynamics-Kurven im Fat Channel.</summary>
public static class DynamicsMath
{
    /// <summary>Kompressor mit Soft-Knee (Giannoulis/Massberg/Reiss 2012).</summary>
    public static double CompressorOutputDb(double inDb, double thresholdDb, double ratio, double kneeDb, double makeupDb = 0)
    {
        ratio = Math.Max(ratio, 1.0);
        kneeDb = Math.Max(kneeDb, 0.0);
        var over = inDb - thresholdDb;
        double outDb;
        if (2 * over < -kneeDb) outDb = inDb;
        else if (kneeDb > 0 && 2 * Math.Abs(over) <= kneeDb)
            outDb = inDb + (1 / ratio - 1) * Math.Pow(over + kneeDb / 2, 2) / (2 * kneeDb);
        else outDb = thresholdDb + over / ratio;
        return outDb + makeupDb;
    }

    /// <summary>Gate (harte Kennlinie mit 1:10-Expander-Verlauf unter der Schwelle).</summary>
    public static double GateOutputDb(double inDb, double thresholdDb, double rangeDb = 80) =>
        inDb >= thresholdDb ? inDb : Math.Max(inDb - rangeDb, thresholdDb + (inDb - thresholdDb) * 10);
}
