using System.Globalization;
using System.Text.Json;
using LearnMarathi.Data;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

public interface IBadgeService
{
    event Action<IReadOnlyList<BadgeDef>>? Earned;
    /// <summary>Earned badge id (a topic's perfect tier is "goal:{id}:perfect") to the day it was earned.</summary>
    Task<Dictionary<string, string>> GetEarnedAsync();
    /// <summary>Awards anything newly deserved and returns it; calling again straight away returns nothing.</summary>
    Task<IReadOnlyList<BadgeDef>> CheckAsync();
}

public class BadgeService : IBadgeService
{
    private const string Key = "lm_badges";
    private readonly IJSRuntime _js;
    private readonly IGoalService _goals;
    private readonly IReviewService _review;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action<IReadOnlyList<BadgeDef>>? Earned;

    public BadgeService(IJSRuntime js, IGoalService goals, IReviewService review)
    {
        _js = js;
        _goals = goals;
        _review = review;
    }

    public async Task<Dictionary<string, string>> GetEarnedAsync()
    {
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", Key);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new(); }
            catch { /* corrupt; reset */ }
        }
        return new();
    }

    public async Task<IReadOnlyList<BadgeDef>> CheckAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var have = await GetEarnedAsync();
            var deserved = new List<string>();
            int passed = 0;
            bool anyPerfect = false;

            foreach (var goal in Goals.All)
            {
                var best = await _goals.GetBestTestAsync(goal.Id);
                if (best == null || best.Total == 0) continue;
                if ((double)best.Score / best.Total >= GoalService.PassRatio)
                {
                    passed++;
                    deserved.Add($"goal:{goal.Id}");
                }
                if (best.Score >= best.Total)
                {
                    anyPerfect = true;
                    deserved.Add(Data.Badges.PerfectId(goal.Id));
                }
            }

            if (passed >= 1) deserved.Add("first-pass");
            if (anyPerfect) deserved.Add("flawless");
            if (passed >= 3) deserved.Add("topics-3");
            if (passed >= Goals.All.Length) deserved.Add("topics-all");

            var known = (await _review.GetProgressAsync()).Where(p => p.Mastery == Mastery.Known).Select(p => p.Card.Front).Distinct().Count();
            foreach (var n in new[] { 25, 50, 100 })
                if (known >= n) deserved.Add($"known-{n}");

            var fresh = deserved.Where(id => !have.ContainsKey(id)).ToList();
            if (fresh.Count == 0) return Array.Empty<BadgeDef>();

            var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var id in fresh) have[id] = today;
            await _js.InvokeVoidAsync("lmStorageSet", Key, JsonSerializer.Serialize(have));

            var defs = fresh.Select(Data.Badges.Find).OfType<BadgeDef>().ToList();
            Earned?.Invoke(defs);
            return defs;
        }
        finally { _gate.Release(); }
    }
}
