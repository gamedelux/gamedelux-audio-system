namespace GdlStudio.App.Services;

/// <summary>
/// Meter-Takt (~30 Hz) für alle Pegelanzeigen. Die Anzeigen holen sich ihre Werte selbst aus dem
/// Kanal (StripViewModel), statt über {Binding} benachrichtigt zu werden: jede gebundene double-Abfrage
/// erzeugt in WinUI einen COM-Wrapper für den geboxten Wert. Bei 40 Kanälen × 4 Werten × 30 Hz wuchs
/// der Speicher dadurch stetig, und nach Stunden blieben die Meter stehen. Reines .NET-Ereignis,
/// keine WinRT-Grenze.
/// </summary>
public static class MeterClock
{
    public static event Action? Tick;

    public static void Raise() => Tick?.Invoke();
}
