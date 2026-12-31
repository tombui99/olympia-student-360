using System.Text.Json;
using System.Text.Json.Serialization;

namespace OlympiaStudent360.Api.Core.Services;

[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
internal sealed record CanvasGroupRules(
    [property: JsonPropertyName("drop_lowest")] int DropLowest = 0,
    [property: JsonPropertyName("drop_highest")] int DropHighest = 0,
    [property: JsonPropertyName("never_drop")] long[]? NeverDrop = null)
{
    internal string? ForStorage() => DropLowest > 0 || DropHighest > 0
        ? JsonSerializer.Serialize(this) : null;

    internal readonly record struct Mark(long AssignmentId, decimal Earned, decimal Possible);

    internal IEnumerable<Mark> Counted(List<Mark> marks)
    {
        var protectedMarks = marks.Where(m => NeverDrop?.Contains(m.AssignmentId) == true).ToList();
        var candidates = marks.Where(m => NeverDrop?.Contains(m.AssignmentId) != true).ToList();
        // Canvas must retain at least one droppable item in addition to protected items.
        var low = Math.Clamp(DropLowest, 0, Math.Max(0, candidates.Count - 1));
        var high = Math.Clamp(DropHighest, 0, Math.Max(0, candidates.Count - low - 1));
        if (low > 0) candidates = Keep(candidates, protectedMarks, candidates.Count - low, maximize: true);
        if (high > 0) candidates = Keep(candidates, protectedMarks, candidates.Count - high, maximize: false);
        return protectedMarks.Concat(candidates);
    }

    // With unequal denominators the smallest percentage need not hurt the group most.
    // At a trial ratio r, rank each contribution by earned - r * possible. Re-evaluate
    // at the retained ratio until no other selection improves it.
    private static List<Mark> Keep(List<Mark> candidates, List<Mark> fixedMarks, int count, bool maximize)
    {
        decimal ratio = 0;
        var fixedEarned = fixedMarks.Sum(m => m.Earned);
        var fixedPossible = fixedMarks.Sum(m => m.Possible);
        var direction = maximize ? 1 : -1;
        bool first = true;
        while (true)
        {
            var selected = candidates.OrderByDescending(m => direction * (m.Earned - ratio * m.Possible))
                .ThenByDescending(m => m.Possible).ThenBy(m => m.AssignmentId).Take(count).ToList();
            var possible = fixedPossible + selected.Sum(m => m.Possible);
            if (possible == 0)
            {
                // Extra credit cannot form a denominator by itself.
                var regular = candidates.Where(m => m.Possible > 0)
                    .MaxBy(m => direction * (m.Earned - ratio * m.Possible));
                if (regular.Possible == 0) return candidates;
                selected[^1] = regular;
                possible = regular.Possible;
            }
            var next = (fixedEarned + selected.Sum(m => m.Earned)) / possible;
            if (next == ratio || !first && direction * (next - ratio) <= 0) return selected;
            first = false;
            ratio = next;
        }
    }
}
