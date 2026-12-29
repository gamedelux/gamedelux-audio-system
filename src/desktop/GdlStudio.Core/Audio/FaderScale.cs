namespace GdlStudio.Core.Audio;

/// <summary>
/// Faderkennlinie wie an Studiopulten: stückweise linear in dB, 0 dB bei 75 % Weg,
/// feinere Auflösung um Unity, -∞ am unteren Anschlag.
/// </summary>
public static class FaderScale
{
    public const double MaxDb = 12.0;
    public const double UnityPosition = 0.75;

    // (Position, dB) streng monoton steigend.
    private static readonly (double Pos, double Db)[] Points =
    [
        (0.0, -90.0), (0.05, -60.0), (0.15, -40.0), (0.30, -30.0), (0.45, -20.0),
        (0.60, -10.0), (0.675, -5.0), (0.75, 0.0), (0.875, 6.0), (1.0, 12.0)
    ];

    /// <summary>Teilstriche für die dB-Skala neben dem Fader.</summary>
    public static IReadOnlyList<double> Ticks { get; } = [6, 0, -6, -12, -18, -24, -30, -36, -48, -60];

    public static double ToPosition(double db)
    {
        if (double.IsNaN(db) || db <= Points[0].Db) return 0.0;
        if (db >= MaxDb) return 1.0;
        for (int i = 1; i < Points.Length; i++)
        {
            var (p1, d1) = Points[i];
            if (db <= d1)
            {
                var (p0, d0) = Points[i - 1];
                return p0 + (db - d0) / (d1 - d0) * (p1 - p0);
            }
        }
        return 1.0;
    }

    /// <summary>Liefert dB; am unteren Anschlag -∞.</summary>
    public static double ToDb(double position)
    {
        if (double.IsNaN(position) || position <= 0.0) return double.NegativeInfinity;
        if (position >= 1.0) return MaxDb;
        for (int i = 1; i < Points.Length; i++)
        {
            var (p1, d1) = Points[i];
            if (position <= p1)
            {
                var (p0, d0) = Points[i - 1];
                return d0 + (position - p0) / (p1 - p0) * (d1 - d0);
            }
        }
        return MaxDb;
    }

    public static double ClampDb(double db) =>
        double.IsNaN(db) || db <= Points[0].Db ? double.NegativeInfinity : Math.Min(db, MaxDb);

    public static string Format(double db) =>
        double.IsNegativeInfinity(db) || db <= Points[0].Db ? "-∞" : (db > 0 ? "+" : "") + db.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Parst Benutzereingaben wie "-6", "+3,5", "-inf", "0 dB".</summary>
    public static bool TryParse(string? text, out double db)
    {
        db = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().Replace("dB", "", StringComparison.OrdinalIgnoreCase).Replace(',', '.').Trim();
        if (t is "-inf" or "-∞" or "-oo" or "off")
        {
            db = double.NegativeInfinity;
            return true;
        }
        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return false;
        db = ClampDb(v);
        return true;
    }

    /// <summary>Pegelanzeige: lineare Amplitude -> 0..1 auf einer -60..+6 dBFS-Skala.</summary>
    public static double MeterFraction(double linear)
    {
        if (!(linear > 0)) return 0;
        var db = 20 * Math.Log10(linear);
        return Math.Clamp((db + 60.0) / 66.0, 0, 1);
    }
}
