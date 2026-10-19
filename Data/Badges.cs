namespace LearnMarathi.Data;

public record BadgeDef(string Id, string Title, string Hint, string? Glyph, string? Marathi, string Section);

public static class Badges
{
    public const string Topics = "Topics";
    public const string Milestones = "Milestones";

    /// <summary>What the page lists. A topic's perfect tier is earned separately under <see cref="PerfectId"/>.</summary>
    public static readonly BadgeDef[] All = Goals.All
        .Select(g => new BadgeDef($"goal:{g.Id}", g.Title, $"Pass the {g.Title} test", null, g.Marathi, Topics))
        .Concat(new[]
        {
            new BadgeDef("first-pass", "First test passed", "Pass any topic test", "trophy", null, Milestones),
            new BadgeDef("flawless", "Flawless", "Score full marks on a test", "star-fill", null, Milestones),
            new BadgeDef("topics-3", "Three topics", "Pass three topic tests", "target", null, Milestones),
            new BadgeDef("topics-all", "Every topic", "Pass every topic test", "sparkle", null, Milestones),
            new BadgeDef("known-25", "25 words known", "Get 25 words to Known in review", "check", null, Milestones),
            new BadgeDef("known-50", "50 words known", "Get 50 words to Known in review", "check", null, Milestones),
            new BadgeDef("known-100", "100 words known", "Get 100 words to Known in review", "check", null, Milestones),
        }).ToArray();

    public static string PerfectId(string goalId) => $"goal:{goalId}:perfect";

    /// <summary>Resolves any earned id, including a topic's perfect tier (announced as its own badge).</summary>
    public static BadgeDef? Find(string id)
    {
        if (All.FirstOrDefault(b => b.Id == id) is { } def) return def;
        if (!id.EndsWith(":perfect")) return null;
        var goal = Goals.Find(id.Split(':')[1]);
        return goal == null ? null : new BadgeDef(id, $"{goal.Title}, perfect", "Score full marks on the test", null, goal.Marathi, Topics);
    }
}
