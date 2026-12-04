using System.Text.Json;
using LearnMarathi.Data;
using LearnMarathi.Models;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

/// <summary>One line of a conversation and where it sits in the episode's track. Slow is its line-by-line reading.</summary>
public record RolePlayTurn(int Index, CommuteLine Line, bool Mine, double Start, double End, double SlowStart, double SlowEnd);

public class RolePlaySaved
{
    /// <summary>Most lines said first go, by "episode|part|read" or "episode|part|english".</summary>
    public Dictionary<string, int> Best { get; set; } = new();
    public bool FromEnglish { get; set; }
    public bool Quiet { get; set; }

    public int? BestFor(string episodeId, string part, bool fromEnglish) =>
        Best.TryGetValue(BestKey(episodeId, part, fromEnglish), out var score) ? score : null;

    public int PartsDone(string episodeId) =>
        Best.Keys.Where(k => k.StartsWith(episodeId + "|")).Select(k => k.Split('|')[1]).Distinct().Count();

    /// <summary>Every part of every conversation finished at least once.</summary>
    public int PartsDone() => Best.Keys.Select(k => k[..k.LastIndexOf('|')]).Distinct().Count();

    public static string BestKey(string episodeId, string part, bool fromEnglish) =>
        $"{episodeId}|{part}|{(fromEnglish ? "english" : "read")}";
}

public interface IRolePlayService
{
    /// <summary>Episodes with two speakers; a narrated one leaves nobody to answer.</summary>
    Task<List<CommuteEpisode>> GetConversationsAsync();

    /// <summary>Empty if the episode's audio has not been built.</summary>
    Task<List<RolePlayTurn>> GetTurnsAsync(CommuteEpisode episode, string part);

    Task<RolePlaySaved> GetSavedAsync();
    Task SavePrefsAsync(bool fromEnglish, bool quiet);
    Task SaveRunAsync(string episodeId, string part, bool fromEnglish, int score);
}

public class RolePlayService : IRolePlayService
{
    private const string Key = "lm_roleplay";
    private readonly ICommuteRepository _repo;
    private readonly IJSRuntime _js;
    private RolePlaySaved? _saved;

    public RolePlayService(ICommuteRepository repo, IJSRuntime js)
    {
        _repo = repo;
        _js = js;
    }

    public async Task<List<CommuteEpisode>> GetConversationsAsync() =>
        (await _repo.GetAllAsync()).Where(e => e.Speakers.Count == 2).ToList();

    public async Task<List<RolePlayTurn>> GetTurnsAsync(CommuteEpisode episode, string part)
    {
        var timing = await _repo.GetTimingAsync(episode);
        if (timing == null) return new();

        (double Start, double End)? Clip(int line, string phase)
        {
            var i = timing.Segments.FindIndex(s => s.Line == line && s.Phase == phase);
            if (i < 0) return null;
            return (timing.Segments[i].T, i + 1 < timing.Segments.Count ? timing.Segments[i + 1].T : timing.Duration);
        }

        var turns = new List<RolePlayTurn>();
        for (var i = 0; i < episode.Lines.Count; i++)
        {
            if (Clip(i, "full") is not { } full) return new();
            var slow = Clip(i, "slow") ?? full;
            var line = episode.Lines[i];
            turns.Add(new RolePlayTurn(i, line, line.Speaker == part, full.Start, full.End, slow.Start, slow.End));
        }
        return turns;
    }

    public async Task<RolePlaySaved> GetSavedAsync()
    {
        if (_saved != null) return _saved;
        var json = await _js.InvokeAsync<string?>("lmStorageGet", Key);
        try { _saved = string.IsNullOrEmpty(json) ? new() : JsonSerializer.Deserialize<RolePlaySaved>(json) ?? new(); }
        catch (JsonException) { _saved = new(); }
        return _saved;
    }

    public async Task SavePrefsAsync(bool fromEnglish, bool quiet)
    {
        var saved = await GetSavedAsync();
        saved.FromEnglish = fromEnglish;
        saved.Quiet = quiet;
        await StoreAsync(saved);
    }

    public async Task SaveRunAsync(string episodeId, string part, bool fromEnglish, int score)
    {
        var saved = await GetSavedAsync();
        var key = RolePlaySaved.BestKey(episodeId, part, fromEnglish);
        saved.Best[key] = Math.Max(score, saved.Best.GetValueOrDefault(key));
        await StoreAsync(saved);
    }

    private async Task StoreAsync(RolePlaySaved saved) =>
        await _js.InvokeVoidAsync("lmStorageSet", Key, JsonSerializer.Serialize(saved));
}
