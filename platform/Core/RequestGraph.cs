namespace Runtime;

internal static class RequestGraph
{
    // Conservative module-level check. Local adapters may invoke a different operation on the same module.
    internal static void Validate(Composition app)
    {
        var complete = new HashSet<Unit>();
        var path = new List<Unit>();
        void Visit(Unit unit)
        {
            if (complete.Contains(unit)) return;
            var cycle = path.IndexOf(unit);
            if (cycle >= 0)
                throw new InvalidOperationException("MOD004 request cycle: " +
                    string.Join(" -> ", path.Skip(cycle).Append(unit).Select(u => u.Info.Id)));
            path.Add(unit);
            foreach (var route in unit.Routes.Where(r => r.Kind == "requires"))
            {
                var target = app.Handlers[route.Message];
                if (target != unit) Visit(target);
            }
            path.RemoveAt(path.Count - 1);
            complete.Add(unit);
        }
        foreach (var unit in app.Units) Visit(unit);
    }
}
