using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

/// <summary>Stores a calendar day only, so a clock change can never shift it (a local DateTime would serialise with an offset).</summary>
public class LocalDayConverter : JsonConverter<DateTime>
{
    // Reads just the written yyyy-MM-dd, ignoring any offset an older save carries.
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DateTime.ParseExact(reader.GetString()!.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("yyyy-MM-dd'T'00:00:00", CultureInfo.InvariantCulture));
}

public class TestResult
{
    [JsonConverter(typeof(LocalDayConverter))]
    public DateTime Date { get; set; }
    public int Score { get; set; }
    public int Total { get; set; }
}

public class GoalState
{
    /// <summary>Local date the last item was learned; the test opens the day after.</summary>
    [JsonConverter(typeof(LocalDayConverter))]
    public DateTime? CompletedOn { get; set; }
    public List<TestResult> Tests { get; set; } = new();
}

public enum GoalStatus { Learning, TestTomorrow, TestReady, Passed }

/// <summary>CanTestToday: a test is on offer now (one attempt a day; a pass is only retaken to chase a perfect score).</summary>
public record GoalStatusInfo(GoalStatus Status, int Learned, int Total, TestResult? Best, bool CanTestToday = false)
{
    public bool Perfect => Best != null && Best.Total > 0 && Best.Score >= Best.Total;
}

public interface IGoalService
{
    Task<GoalStatusInfo> GetStatusAsync(string goalId);
    Task RecordTestAsync(string goalId, int score, int total);
    Task<TestResult?> GetBestTestAsync(string goalId);
    Task<string?> GetActiveAsync();
    Task SetActiveAsync(string goalId);
}

public class GoalService : IGoalService
{
    /// <summary>Share of a test that must be right to count as passed.</summary>
    public const double PassRatio = 0.8;

    private const string ActiveKey = "lm_goal_active";
    private const string StateKey = "lm_goal_state";

    private readonly IJSRuntime _js;
    private readonly IReviewService _review;

    public GoalService(IJSRuntime js, IReviewService review)
    {
        _js = js;
        _review = review;
    }

    public async Task<string?> GetActiveAsync()
    {
        var id = await _js.InvokeAsync<string?>("lmStorageGet", ActiveKey);
        return Data.Goals.Find(id)?.Id;
    }

    public Task SetActiveAsync(string goalId) => _js.InvokeVoidAsync("lmStorageSet", ActiveKey, goalId).AsTask();

    public async Task<GoalStatusInfo> GetStatusAsync(string goalId)
    {
        var (learned, total) = await _review.GetGoalProgressAsync(goalId);
        var all = await LoadAsync();
        var state = all.GetValueOrDefault(goalId) ?? new GoalState();
        var best = state.Tests.OrderByDescending(t => Ratio(t)).FirstOrDefault();
        var today = Today;

        if (learned < total)
        {
            // New content was added after completion; the topic is open again.
            if (state.CompletedOn != null)
            {
                state.CompletedOn = null;
                all[goalId] = state;
                await SaveAsync(all);
            }
            return new(GoalStatus.Learning, learned, total, best);
        }

        if (state.CompletedOn == null)
        {
            state.CompletedOn = today;
            all[goalId] = state;
            await SaveAsync(all);
        }

        if (state.CompletedOn.Value.Date >= today) return new(GoalStatus.TestTomorrow, learned, total, best);
        var passed = best != null && Ratio(best) >= PassRatio;
        var testedToday = state.Tests.Any(t => t.Date.Date == today);
        var perfect = best != null && best.Total > 0 && best.Score >= best.Total;
        return new(passed ? GoalStatus.Passed : GoalStatus.TestReady, learned, total, best, !testedToday && !perfect);
    }

    private static DateTime Today => DateTime.SpecifyKind(DateTime.Now.Date, DateTimeKind.Unspecified);

    public async Task<TestResult?> GetBestTestAsync(string goalId) =>
        (await LoadAsync()).GetValueOrDefault(goalId)?.Tests.OrderByDescending(Ratio).FirstOrDefault();

    public static int PassMark(int total) => (int)Math.Ceiling(total * PassRatio);

    public async Task RecordTestAsync(string goalId, int score, int total)
    {
        var all = await LoadAsync();
        var state = all.GetValueOrDefault(goalId) ?? new GoalState();
        state.Tests.Add(new TestResult { Date = Today, Score = score, Total = total });
        all[goalId] = state;
        await SaveAsync(all);
    }

    private static double Ratio(TestResult t) => t.Total == 0 ? 0 : (double)t.Score / t.Total;

    private async Task<Dictionary<string, GoalState>> LoadAsync()
    {
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", StateKey);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var all = JsonSerializer.Deserialize<Dictionary<string, GoalState>>(raw) ?? new();
                // Older saves carried a UTC offset; rewrite once as plain days.
                var clean = JsonSerializer.Serialize(all);
                if (clean != raw) await _js.InvokeVoidAsync("lmStorageSet", StateKey, clean);
                return all;
            }
            catch { /* corrupt; reset */ }
        }
        return new();
    }

    private Task SaveAsync(Dictionary<string, GoalState> all) =>
        _js.InvokeVoidAsync("lmStorageSet", StateKey, JsonSerializer.Serialize(all)).AsTask();
}
