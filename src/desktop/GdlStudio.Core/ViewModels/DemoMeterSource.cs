using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Synthetische Pegel ausschließlich für den gekennzeichneten Demo-Modus.
/// Folgt dem Routing (Busse summieren ihre Quellen, Mute/Fader wirken), damit die
/// Oberfläche plausibel reagiert. Im Engine-Modus wird diese Klasse nicht verwendet.
/// </summary>
public sealed class DemoMeterSource
{
    private readonly SessionModel _session;

    public DemoMeterSource(SessionModel session) => _session = session;

    public IReadOnlyDictionary<Guid, (double L, double R)> Frame(double timeSeconds)
    {
        var post = new Dictionary<Guid, (double L, double R)>();
        var pending = new Dictionary<Guid, (double L, double R)>();
        var order = TopologicalOrder();
        int index = 0;
        foreach (var strip in order)
        {
            index++;
            (double L, double R) pre;
            if (strip.Kind == StripKind.Input)
            {
                var phase = index * 1.37;
                var env = 0.5 + 0.5 * Math.Sin(timeSeconds * (0.8 + index * 0.13) + phase);
                var transient = Math.Max(0, Math.Sin(timeSeconds * (3.1 + index * 0.21) + phase * 2));
                var lin = 0.06 + 0.32 * env + 0.18 * Math.Pow(transient, 8);
                pre = (lin, strip.Stereo ? lin * (0.85 + 0.15 * Math.Sin(timeSeconds + index)) : lin);
            }
            else
            {
                pre = pending.GetValueOrDefault(strip.Id);
            }
            var gain = strip.Mute ? 0 : Lin(strip.FaderDb) * VcaGain(strip);
            var outL = pre.L * gain;
            var outR = pre.R * gain;
            post[strip.Id] = (outL, outR);
            foreach (var r in _session.RoutesFrom(strip.Id).Where(r => r.Enabled))
            {
                var src = r.Tap == Tap.PostFader ? (outL, outR) : strip.Mute ? (0, 0) : pre;
                var g = Lin(r.GainDb);
                var acc = pending.GetValueOrDefault(r.Target);
                pending[r.Target] = (acc.L + src.Item1 * g, acc.R + src.Item2 * g);
            }
        }
        return post;
    }

    private double VcaGain(StripModel strip)
    {
        double db = 0;
        foreach (var v in _session.OfKind(StripKind.Vca))
        {
            if (!v.VcaMembers.Contains(strip.Id)) continue;
            if (v.Mute) return 0;
            db += v.FaderDb;
        }
        return Lin(db);
    }

    private static double Lin(double db) => double.IsNegativeInfinity(db) ? 0 : Math.Pow(10, db / 20);

    private List<StripModel> TopologicalOrder()
    {
        var audio = _session.Strips.Where(s => s.CarriesAudio).ToList();
        var indeg = audio.ToDictionary(s => s.Id, _ => 0);
        foreach (var r in _session.Routes.Where(r => r.Enabled && indeg.ContainsKey(r.Target))) indeg[r.Target]++;
        var queue = new Queue<StripModel>(audio.Where(s => indeg[s.Id] == 0));
        var result = new List<StripModel>();
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            result.Add(s);
            foreach (var r in _session.RoutesFrom(s.Id).Where(r => r.Enabled && indeg.ContainsKey(r.Target)))
            {
                if (--indeg[r.Target] == 0) queue.Enqueue(_session.Find(r.Target)!);
            }
        }
        return result;
    }
}
