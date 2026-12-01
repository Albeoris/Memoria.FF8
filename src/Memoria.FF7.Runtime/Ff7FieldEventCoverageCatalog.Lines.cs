namespace Memoria.FF7.Runtime;

public static partial class Ff7FieldEventCoverageCatalog
{
    private readonly record struct LineRule(Ff7FieldEventCoverageKind Kind, string Reason, string? Availability = null);

    private readonly record struct LineCallback(int Entity, int Script, int Entry, int Enabled, bool Empty)
    {
        internal string Availability => $"{Entry:X4}:{Enabled}";

        internal Ff7FieldEventCoverageTarget Describe(Ff7FieldEventCoverageKind kind, string reason, string? availability = null) =>
            new($"line:{Entity}:script:{Script}", Entity, Script, availability ?? Availability, kind, reason);
    }

    private static IEnumerable<LineCallback> ReadLineCallbacks(Ff7Session session) =>
        ReadLineCallbacks(session, session.Host.Process.Lines.Select(line => (line.Entity, (int)line.Enabled)));

    private static IEnumerable<LineCallback> ReadLineCallbacks(Ff7Session session, IEnumerable<int> entities) =>
        ReadLineCallbacks(session, entities.Select(entity => (entity, -1)));

    private static IEnumerable<LineCallback> ReadLineCallbacksWithOwnerState(Ff7Session session, IEnumerable<int> entities) =>
        ReadLineCallbacks(session, entities.Select(entity => (entity, (int?)session.Host.Process.Lines.SingleOrDefault(line => line.Entity == entity)?.Enabled ?? -1)));

    private static IEnumerable<LineCallback> ReadLineCallbacks(Ff7Session session, IEnumerable<(int Entity, int Enabled)> subjects)
    {
        var scripts = session.Field.Scripts;
        foreach (var (entity, enabled) in subjects)
        {
            for (int script = 1; script <= 6; script++)
            {
                int entry = scripts.Entities[entity].ScriptOffsets[script];
                yield return new(entity, script, entry, enabled, scripts.Data.Span[entry] == 0);
            }
        }
    }

    private static bool AppendLiveLineEvents(Ff7Session session, List<Ff7FieldEventCoverageTarget> events, string emptyReason, string disabledReason,
        Func<LineCallback, LineRule?> classifyEnabled, Func<LineCallback, string?>? availability = null)
    {
        foreach (LineCallback callback in ReadLineCallbacks(session))
        {
            LineRule? rule = callback.Empty ? new(Ff7FieldEventCoverageKind.Empty, emptyReason)
                : callback.Enabled != 1 ? new(Ff7FieldEventCoverageKind.Inactive, disabledReason)
                : classifyEnabled(callback);
            if (rule is not { } classified)
            {
                return false;
            }
            events.Add(callback.Describe(classified.Kind, classified.Reason, classified.Availability ?? availability?.Invoke(callback)));
        }
        return true;
    }
}
