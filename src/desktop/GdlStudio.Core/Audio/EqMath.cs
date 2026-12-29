namespace GdlStudio.Core.Audio;

public enum EqBandType { Bell, LowShelf, HighShelf, HighPass, LowPass }

public sealed record EqBand(EqBandType Type, double FrequencyHz, double GainDb, double Q, bool Enabled = true);

/// <summary>
/// Biquad-Koeffizienten nach R. Bristow-Johnson ("Audio EQ Cookbook") und deren
/// Betragsfrequenzgang. Grundlage für den EQ-Graph im Fat Channel; die Engine-DSP
/// (Phase 6) verwendet dieselben Formeln, damit Anzeige und Klang übereinstimmen.
/// </summary>
public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2)
{
    public static Biquad Design(EqBand band, double sampleRate)
    {
        var f = Math.Clamp(band.FrequencyHz, 10.0, sampleRate * 0.49);
        var q = Math.Max(band.Q, 0.05);
        var a = Math.Pow(10, band.GainDb / 40.0);
        var w0 = 2 * Math.PI * f / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * q);
        double b0, b1, b2, a0, a1, a2;
        switch (band.Type)
        {
            case EqBandType.Bell:
                b0 = 1 + alpha * a; b1 = -2 * cos; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * cos; a2 = 1 - alpha / a;
                break;
            case EqBandType.LowShelf:
            {
                var s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * cos + s);
                b1 = 2 * a * ((a - 1) - (a + 1) * cos);
                b2 = a * ((a + 1) - (a - 1) * cos - s);
                a0 = (a + 1) + (a - 1) * cos + s;
                a1 = -2 * ((a - 1) + (a + 1) * cos);
                a2 = (a + 1) + (a - 1) * cos - s;
                break;
            }
            case EqBandType.HighShelf:
            {
                var s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * cos + s);
                b1 = -2 * a * ((a - 1) + (a + 1) * cos);
                b2 = a * ((a + 1) + (a - 1) * cos - s);
                a0 = (a + 1) - (a - 1) * cos + s;
                a1 = 2 * ((a - 1) - (a + 1) * cos);
                a2 = (a + 1) - (a - 1) * cos - s;
                break;
            }
            case EqBandType.HighPass:
                b0 = (1 + cos) / 2; b1 = -(1 + cos); b2 = (1 + cos) / 2;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            default: // LowPass
                b0 = (1 - cos) / 2; b1 = 1 - cos; b2 = (1 - cos) / 2;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
        }
        return new Biquad(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    public double MagnitudeDb(double frequencyHz, double sampleRate)
    {
        var w = 2 * Math.PI * frequencyHz / sampleRate;
        var (c1, s1) = (Math.Cos(w), Math.Sin(w));
        var (c2, s2) = (Math.Cos(2 * w), Math.Sin(2 * w));
        var numRe = B0 + B1 * c1 + B2 * c2;
        var numIm = -(B1 * s1 + B2 * s2);
        var denRe = 1 + A1 * c1 + A2 * c2;
        var denIm = -(A1 * s1 + A2 * s2);
        var mag2 = (numRe * numRe + numIm * numIm) / (denRe * denRe + denIm * denIm);
        return 10 * Math.Log10(Math.Max(mag2, 1e-30));
    }
}

public static class EqMath
{
    /// <summary>Gesamtfrequenzgang aller aktiven Bänder in dB (Summe der Einzelgänge).</summary>
    public static double ResponseDb(IEnumerable<EqBand> bands, double frequencyHz, double sampleRate = 48000)
    {
        double sum = 0;
        foreach (var b in bands)
        {
            if (b.Enabled) sum += Biquad.Design(b, sampleRate).MagnitudeDb(frequencyHz, sampleRate);
        }
        return sum;
    }

    /// <summary>Logarithmisch verteilte Frequenzen für den Graphen (20 Hz – 20 kHz).</summary>
    public static double[] LogFrequencies(int count, double min = 20, double max = 20000)
    {
        var result = new double[count];
        var ratio = Math.Log(max / min);
        for (int i = 0; i < count; i++) result[i] = min * Math.Exp(ratio * i / (count - 1));
        return result;
    }

    /// <summary>Standard-6-Band-EQ: HPF, Low-Shelf, 3× Bell, High-Shelf – neutral.</summary>
    public static IReadOnlyList<EqBand> DefaultBands() =>
    [
        new(EqBandType.HighPass, 80, 0, 0.707, Enabled: false),
        new(EqBandType.LowShelf, 120, 0, 0.707),
        new(EqBandType.Bell, 400, 0, 1.0),
        new(EqBandType.Bell, 1500, 0, 1.0),
        new(EqBandType.Bell, 4000, 0, 1.0),
        new(EqBandType.HighShelf, 10000, 0, 0.707),
    ];
}
