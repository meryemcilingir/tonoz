namespace HospitalityOS.Modules.Automation.Dsl;

/// <summary>A rule as the static loop check sees it.</summary>
internal sealed record RuleNode(Guid Id, string Name, RuleDefinition Definition);

/// <summary>
/// AU8, at save (ADR-0035 §5): can a rule's actions cause an event that starts a rule? An edge exists when an action can
/// cause the other rule's trigger event and the other rule's conditions can still hold for what is known about that event.
/// </summary>
internal static class LoopAnalysis
{
    public static bool CanTrigger(RuleDefinition from, RuleDefinition to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return from.Causes().Any(cause => cause.EventType == to.Trigger.EventType && ConditionAnalysis.CanMatch(to.Conditions, cause.Known));
    }

    public static bool TriggersItself(RuleDefinition rule) => CanTrigger(rule, rule);

    /// <summary>
    /// The rules that would form a cycle with <paramref name="candidate"/> (in order, starting after it), or an empty list.
    /// <paramref name="others"/>: the property's other enabled rules.
    /// </summary>
    public static IReadOnlyList<RuleNode> FindCycle(RuleNode candidate, IReadOnlyCollection<RuleNode> others)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(others);
        var path = new List<RuleNode>();
        var visited = new HashSet<Guid>();
        return Walk(candidate, candidate, others, path, visited) ? path : [];
    }

    private static bool Walk(RuleNode current, RuleNode start, IReadOnlyCollection<RuleNode> others, List<RuleNode> path, HashSet<Guid> visited)
    {
        foreach (var next in others.Where(other => other.Id != start.Id && CanTrigger(current.Definition, other.Definition)))
        {
            if (!visited.Add(next.Id))
            {
                continue;
            }

            path.Add(next);
            if (CanTrigger(next.Definition, start.Definition) || Walk(next, start, others, path, visited))
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }
}
