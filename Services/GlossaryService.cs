using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LearnMarathi.Data;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

/// <summary>One word form as written in wwwroot/data/glossary.json (see tools/glossary).</summary>
public class GlossEntry
{
    [JsonPropertyName("r")] public string Roman { get; set; } = "";
    [JsonPropertyName("en")] public string English { get; set; } = "";
    [JsonPropertyName("base")] public string? Base { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    /// <summary>verb, noun, pronoun, describing, number, name or small; drives word colours.</summary>
    [JsonPropertyName("pos")] public string? Pos { get; set; }
}

/// <summary>A memory hook from wwwroot/data/hooks.json. Kind is "why" (a true link) or "sounds" (a sound-alike picture).</summary>
public class AppHook
{
    public string Kind { get; set; } = "";
    public string Hook { get; set; } = "";
}

/// <summary>What the word sheet shows for a tapped word. BaseEnglish is the meaning of Base, when known.</summary>
public record WordInfo(string Form, string Roman, string English, string? Base, string? BaseEnglish, string? Note, string? Pos);

public class SynonymWord
{
    public string Mr { get; set; } = "";
    public string R { get; set; } = "";
    public string Note { get; set; } = "";
    public List<string> Forms { get; set; } = new();
}

public class SynonymGroup
{
    public string Meaning { get; set; } = "";
    public List<SynonymWord> Words { get; set; } = new();
}

/// <summary>A word the learner tapped; Context is the English of the sentence it was in.</summary>
public record WordTap(string Form, string? Context);

public interface IGlossaryService
{
    event Action<WordTap>? Opened;
    event Action? HooksChanged;
    Task<WordInfo?> FindAsync(string form);
    Task<string?> PosAsync(string form);
    Task<AppHook?> AppHookAsync(string marathi);
    Task<string?> OwnHookAsync(string marathi);
    Task SetOwnHookAsync(string marathi, string text);
    Task<List<SynonymGroup>> SynonymsAsync(string form);
    /// <summary>Shows the word sheet. Taps inside sentences count towards "words you keep looking up".</summary>
    Task OpenAsync(string form, string? context = null, bool counted = true);
    Task<List<string>> GetFrequentLookupsAsync();
}

public class GlossaryService : IGlossaryService
{
    public const int LookupThreshold = 3;
    private const string LookupKey = "lm_lookups";
    private const string HookKey = "lm_hooks";
    // Must match tools/glossary/glossary.py.
    private const string Punct = ".,?!;:'\"“”‘’()…।";
    // Tapping the same word again straight away is re-reading, not another lookup.
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(2);

    private readonly HttpClient _http;
    private readonly IJSRuntime _js;
    private readonly IBasicWordRepository _words;
    private readonly INumberRepository _numbers;
    private readonly IVerbRepository _verbs;
    private readonly ICommuteRepository _commute;

    private Dictionary<string, GlossEntry>? _entries;
    private List<SynonymGroup>? _synonyms;
    private Dictionary<string, LookupCount>? _lookups;
    private Dictionary<string, AppHook>? _appHooks;
    private Dictionary<string, string>? _ownHooks;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action<WordTap>? Opened;
    public event Action? HooksChanged;

    public GlossaryService(HttpClient http, IJSRuntime js, IBasicWordRepository words, INumberRepository numbers,
        IVerbRepository verbs, ICommuteRepository commute)
    {
        _http = http;
        _js = js;
        _words = words;
        _numbers = numbers;
        _verbs = verbs;
        _commute = commute;
    }

    /// <summary>Splits text into tappable words with the punctuation around each kept for display.</summary>
    public static List<(string Before, string Word, string After)> Split(string text)
    {
        var parts = new List<(string, string, string)>();
        foreach (var chunk in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var start = 0;
            var end = chunk.Length;
            while (start < end && Punct.Contains(chunk[start])) start++;
            while (end > start && Punct.Contains(chunk[end - 1])) end--;
            parts.Add((chunk[..start], chunk[start..end], chunk[end..]));
        }
        return parts;
    }

    public async Task<WordInfo?> FindAsync(string form)
    {
        var entries = await EntriesAsync();
        if (!entries.TryGetValue(form, out var e) || e.English.Length == 0) return null;
        string? baseEnglish = null;
        if (e.Base != null && entries.TryGetValue(e.Base, out var b)) baseEnglish = b.English;
        return new WordInfo(form, e.Roman, e.English, e.Base, baseEnglish, e.Note, e.Pos);
    }

    public async Task<string?> PosAsync(string form) => (await EntriesAsync()).GetValueOrDefault(form)?.Pos;

    public async Task<AppHook?> AppHookAsync(string marathi)
    {
        _appHooks ??= await _http.GetFromJsonAsync<Dictionary<string, AppHook>>("data/hooks.json") ?? new();
        return _appHooks.GetValueOrDefault(marathi);
    }

    public async Task<string?> OwnHookAsync(string marathi) => (await OwnHooksAsync()).GetValueOrDefault(marathi);

    public async Task SetOwnHookAsync(string marathi, string text)
    {
        var hooks = await OwnHooksAsync();
        text = text.Trim();
        if (text.Length == 0) hooks.Remove(marathi);
        else hooks[marathi] = text;
        await _js.InvokeVoidAsync("lmStorageSet", HookKey, JsonSerializer.Serialize(hooks));
        HooksChanged?.Invoke();
    }

    private async Task<Dictionary<string, string>> OwnHooksAsync()
    {
        if (_ownHooks != null) return _ownHooks;
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", HookKey);
        try { _ownHooks = string.IsNullOrWhiteSpace(raw) ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new(); }
        catch (JsonException) { _ownHooks = new(); }
        return _ownHooks;
    }

    /// <summary>
    /// Groups listing this exact spelling. Matching by base form would mislead (कधीच, "never", is not "when").
    /// </summary>
    public async Task<List<SynonymGroup>> SynonymsAsync(string form) =>
        (await SynonymGroupsAsync()).Where(g => g.Words.Any(w => w.Forms.Contains(form))).ToList();

    public async Task OpenAsync(string form, string? context = null, bool counted = true)
    {
        Opened?.Invoke(new WordTap(form, context));
        if (counted) await CountAsync(form);
    }

    public async Task<List<string>> GetFrequentLookupsAsync() =>
        (await LookupsAsync()).Where(kv => kv.Value.N >= LookupThreshold)
                              .OrderByDescending(kv => kv.Value.N)
                              .Select(kv => kv.Key)
                              .ToList();

    private async Task CountAsync(string form)
    {
        var lookups = await LookupsAsync();
        var now = DateTime.UtcNow;
        if (lookups.TryGetValue(form, out var c) && now - c.LastUtc < RepeatWindow) return;
        lookups[form] = new LookupCount { N = (c?.N ?? 0) + 1, LastUtc = now };
        await _js.InvokeVoidAsync("lmStorageSet", LookupKey, JsonSerializer.Serialize(lookups));
    }

    private async Task<Dictionary<string, LookupCount>> LookupsAsync()
    {
        if (_lookups != null) return _lookups;
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", LookupKey);
        try { _lookups = string.IsNullOrWhiteSpace(raw) ? new() : JsonSerializer.Deserialize<Dictionary<string, LookupCount>>(raw) ?? new(); }
        catch (JsonException) { _lookups = new(); }
        return _lookups;
    }

    private async Task<List<SynonymGroup>> SynonymGroupsAsync()
    {
        _synonyms ??= await _http.GetFromJsonAsync<List<SynonymGroup>>("data/synonyms.json") ?? new();
        return _synonyms;
    }

    /// <summary>The glossary, topped up with single words the other decks already define.</summary>
    private async Task<Dictionary<string, GlossEntry>> EntriesAsync()
    {
        if (_entries != null) return _entries;
        await _gate.WaitAsync();
        try
        {
            if (_entries != null) return _entries;
            var entries = await _http.GetFromJsonAsync<Dictionary<string, GlossEntry>>("data/glossary.json") ?? new();
            // Glossary entries without a meaning only carry the word type of a word another deck defines.
            void Fallback(string form, string english, string roman)
            {
                if (Split(form).Count != 1) return;
                if (!entries.TryGetValue(form, out var e)) entries[form] = new GlossEntry { English = english, Roman = roman };
                else if (e.English.Length == 0)
                {
                    e.English = english;
                    e.Roman = roman;
                }
            }
            foreach (var w in await _words.GetAllWordsAsync()) Fallback(w.MarathiWord, w.EnglishTranslation, w.Pronunciation);
            foreach (var n in await _numbers.GetAllAsync()) Fallback(n.Marathi, n.Value.ToString(), n.Pronunciation);
            foreach (var v in await _verbs.GetAllAsync()) Fallback(v.Infinitive, v.EnglishTranslation, v.Pronunciation);
            foreach (var v in (await _commute.GetAllAsync()).SelectMany(e => e.Vocab)) Fallback(v.Marathi, v.English, v.Roman);
            _entries = entries;
            return entries;
        }
        finally { _gate.Release(); }
    }

    private class LookupCount
    {
        public int N { get; set; }
        public DateTime LastUtc { get; set; }
    }
}
