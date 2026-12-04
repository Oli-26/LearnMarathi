using System.Net.Http.Json;
using LearnMarathi.Models;

namespace LearnMarathi.Data;

public interface INumberRepository { Task<IEnumerable<MarathiNumber>> GetAllAsync(); }
public interface IVerbRepository { Task<IEnumerable<Verb>> GetAllAsync(); }
public interface IVerbTenseRepository { Task<IEnumerable<VerbTenses>> GetAllAsync(); }
public interface ISentenceRepository { Task<IEnumerable<SentenceDrill>> GetAllAsync(); }
public interface IStoryRepository { Task<IEnumerable<Story>> GetAllAsync(); }
public interface ILineRepository { Task<IEnumerable<CommuteLine>> GetAllAsync(); }
public interface ICommuteRepository
{
    Task<IEnumerable<CommuteEpisode>> GetAllAsync();
    Task<CommuteTiming?> GetTimingAsync(CommuteEpisode episode);
    Task<RecallIndex> GetRecallIndexAsync();
    Task<CommuteTiming?> GetRecallTimingAsync(CommuteEpisode episode);
}

public class NumberRepository : INumberRepository
{
    private readonly HttpClient _http;
    private List<MarathiNumber>? _cache;

    public NumberRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<MarathiNumber>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<MarathiNumber>>("data/numbers.json");
        return _cache ?? new List<MarathiNumber>();
    }
}

public class VerbRepository : IVerbRepository
{
    private readonly HttpClient _http;
    private List<Verb>? _cache;

    public VerbRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<Verb>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<Verb>>("data/verbs.json");
        return _cache ?? new List<Verb>();
    }
}

public class VerbTenseRepository : IVerbTenseRepository
{
    private readonly HttpClient _http;
    private List<VerbTenses>? _cache;

    public VerbTenseRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<VerbTenses>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<VerbTenses>>("data/verb_tenses.json");
        return _cache ?? new List<VerbTenses>();
    }
}

public class SentenceRepository : ISentenceRepository
{
    private readonly HttpClient _http;
    private List<SentenceDrill>? _cache;

    public SentenceRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<SentenceDrill>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<SentenceDrill>>("data/sentences.json");
        return _cache ?? new List<SentenceDrill>();
    }
}

public class StoryRepository : IStoryRepository
{
    private readonly HttpClient _http;
    private List<Story>? _cache;

    public StoryRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<Story>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<Story>>("data/stories.json");
        return _cache ?? new List<Story>();
    }
}

/// <summary>Sentences for core words nothing else uses, so every one of them can turn up in Sentences mode.</summary>
public class LineRepository : ILineRepository
{
    private readonly HttpClient _http;
    private List<CommuteLine>? _cache;

    public LineRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<CommuteLine>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<CommuteLine>>("data/lines.json");
        return _cache ?? new List<CommuteLine>();
    }
}

public class CommuteRepository : ICommuteRepository
{
    private readonly HttpClient _http;
    private List<CommuteEpisode>? _cache;
    private readonly Dictionary<string, CommuteTiming?> _timings = new();

    public CommuteRepository(HttpClient http) { _http = http; }

    public async Task<IEnumerable<CommuteEpisode>> GetAllAsync()
    {
        _cache ??= await _http.GetFromJsonAsync<List<CommuteEpisode>>("data/commute.json");
        return _cache ?? new List<CommuteEpisode>();
    }

    public Task<CommuteTiming?> GetTimingAsync(CommuteEpisode episode) => LoadTimingAsync(episode.TimingUrl);

    public Task<CommuteTiming?> GetRecallTimingAsync(CommuteEpisode episode) => LoadTimingAsync(episode.RecallTimingUrl);

    public async Task<RecallIndex> GetRecallIndexAsync()
    {
        try { return await _http.GetFromJsonAsync<RecallIndex>("audio/commute/recall.json") ?? new RecallIndex(); }
        catch (HttpRequestException) { return new RecallIndex(); }
    }

    private async Task<CommuteTiming?> LoadTimingAsync(string url)
    {
        if (_timings.TryGetValue(url, out var cached)) return cached;
        CommuteTiming? timing = null;
        try { timing = await _http.GetFromJsonAsync<CommuteTiming>(url); }
        catch (HttpRequestException) { /* audio not built yet */ }
        _timings[url] = timing;
        return timing;
    }
}
