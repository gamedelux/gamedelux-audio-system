namespace GdlStudio.Core.Session;

public enum RuleSeverity { Error, Warning }

public sealed record RuleIssue(RuleSeverity Severity, string Code, string Message);

/// <summary>
/// Routing-Regeln für sofortiges UI-Feedback. Verbindlich ist die Validierung der
/// Engine (gdl::engine::validate); diese Regeln spiegeln sie und werden gegen
/// dieselben Fälle getestet.
/// </summary>
public static class GraphRules
{
    public static IReadOnlyList<RuleIssue> Validate(SessionModel s)
    {
        var issues = new List<RuleIssue>();
        var seen = new HashSet<(Guid, Guid, Tap)>();
        foreach (var r in s.Routes)
        {
            var src = s.Find(r.Source);
            var dst = s.Find(r.Target);
            if (src is null || dst is null) { issues.Add(new(RuleSeverity.Error, "UnknownNode", "Route verweist auf unbekannten Kanal")); continue; }
            if (r.Source == r.Target) issues.Add(new(RuleSeverity.Error, "SelfRoute", $"{src.Name} kann nicht auf sich selbst geroutet werden"));
            if (dst.Kind == StripKind.Input) issues.Add(new(RuleSeverity.Error, "RouteIntoInput", $"Eingang {dst.Name} kann kein Ziel sein"));
            if (!src.CarriesAudio || !dst.CarriesAudio) issues.Add(new(RuleSeverity.Error, "VcaAudio", "VCAs tragen kein Audio und können nicht geroutet werden"));
            if (!seen.Add((r.Source, r.Target, r.Tap))) issues.Add(new(RuleSeverity.Error, "DuplicateRoute", $"Doppelte Route {src.Name} → {dst.Name}"));
        }
        if (HasCycle(s)) issues.Add(new(RuleSeverity.Error, "Cycle", "Routing enthält eine Rückkopplungsschleife"));
        else issues.AddRange(ParallelPaths(s));
        return issues;
    }

    /// <summary>Prüft, ob eine neue Route zulässig wäre, ohne das Modell zu verändern.</summary>
    public static (bool Allowed, string? Reason, IReadOnlyList<string> Warnings) CanAddRoute(SessionModel s, Guid source, Guid target, Tap tap)
    {
        var src = s.Find(source);
        var dst = s.Find(target);
        if (src is null || dst is null) return (false, "Unbekannter Kanal", []);
        if (source == target) return (false, "Ein Kanal kann nicht auf sich selbst geroutet werden", []);
        if (dst.Kind == StripKind.Input) return (false, "Eingänge können kein Routenziel sein", []);
        if (!src.CarriesAudio || !dst.CarriesAudio) return (false, "VCAs sind reine Steuergruppen ohne Audio", []);
        if (src.Kind == StripKind.Master && dst.Kind != StripKind.Master) return (false, "Master-Ausgänge speisen keine Gruppen oder AUX zurück", []);
        if (s.FindRoute(source, target, tap) is not null) return (false, "Diese Route existiert bereits", []);
        if (Reaches(s, target, source)) return (false, $"Rückkopplung: {dst.Name} speist bereits {src.Name}", []);

        var probe = new SessionModel();
        probe.Strips.AddRange(s.Strips);
        probe.Routes.AddRange(s.Routes);
        probe.Routes.Add(new RouteModel { Source = source, Target = target, Tap = tap });
        var before = ParallelPaths(s).Select(i => i.Message).ToHashSet();
        var warnings = ParallelPaths(probe).Select(i => i.Message).Where(m => !before.Contains(m)).ToList();
        return (true, null, warnings);
    }

    /// <summary>Gibt es einen aktiven Pfad von <paramref name="from"/> nach <paramref name="to"/>?</summary>
    public static bool Reaches(SessionModel s, Guid from, Guid to)
    {
        var stack = new Stack<Guid>([from]);
        var visited = new HashSet<Guid>();
        while (stack.Count > 0)
        {
            var v = stack.Pop();
            if (v == to) return true;
            if (!visited.Add(v)) continue;
            foreach (var r in s.Routes)
            {
                if (r.Enabled && r.Source == v) stack.Push(r.Target);
            }
        }
        return false;
    }

    public static bool HasCycle(SessionModel s)
    {
        var indeg = s.Strips.ToDictionary(x => x.Id, _ => 0);
        foreach (var r in s.Routes.Where(r => r.Enabled && indeg.ContainsKey(r.Target) && indeg.ContainsKey(r.Source))) indeg[r.Target]++;
        var queue = new Queue<Guid>(indeg.Where(kv => kv.Value == 0).Select(kv => kv.Key));
        var visited = 0;
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            visited++;
            foreach (var r in s.Routes.Where(r => r.Enabled && r.Source == v && indeg.ContainsKey(r.Target)))
            {
                if (--indeg[r.Target] == 0) queue.Enqueue(r.Target);
            }
        }
        return visited != indeg.Count;
    }

    /// <summary>Doppelpfade: ein Eingang erreicht ein Ziel über mehr als einen Weg.</summary>
    public static IEnumerable<RuleIssue> ParallelPaths(SessionModel s)
    {
        foreach (var input in s.OfKind(StripKind.Input))
        {
            var counts = new Dictionary<Guid, int>();
            void Walk(Guid v, int depth)
            {
                if (depth > 64) return;
                foreach (var r in s.Routes)
                {
                    if (!r.Enabled || r.Source != v) continue;
                    counts[r.Target] = counts.GetValueOrDefault(r.Target) + 1;
                    Walk(r.Target, depth + 1);
                }
            }
            Walk(input.Id, 0);
            foreach (var (target, n) in counts)
            {
                if (n > 1)
                    yield return new(RuleSeverity.Warning, "ParallelPath",
                        $"{input.Name} erreicht {s.Find(target)?.Name} über {n} Pfade (Signal wird mehrfach summiert)");
            }
        }
    }
}
