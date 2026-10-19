using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

/// <summary>Something the learner wants to say or understand and has yet to ask a Marathi speaker about.</summary>
public class AskItem
{
    public string Id { get; set; } = "";
    public string English { get; set; } = "";
    public string Marathi { get; set; } = "";
    public string Roman { get; set; } = "";
    /// <summary>Where it came from, e.g. the English of the episode line a word appeared in.</summary>
    public string Context { get; set; } = "";
    public string TaughtBy { get; set; } = "";
    [JsonConverter(typeof(LocalDayConverter))]
    public DateTime CreatedOn { get; set; }
    [JsonConverter(typeof(LocalDayConverter))]
    public DateTime? AnsweredOn { get; set; }

    [JsonIgnore]
    public bool IsOpen => English.Length == 0 || Marathi.Length == 0;
}

public interface IAskService
{
    Task<List<AskItem>> GetAllAsync();
    Task<AskItem?> AddAsync(string english, string marathi = "", string context = "");
    /// <summary>Fills the missing side(s), closes the item and adds the word to review. False if a side is still empty.</summary>
    Task<bool> AnswerAsync(string id, string marathi, string english, string roman, string taughtBy);
    Task RemoveAsync(string id);
    Task<List<string>> GetTeachersAsync();
}

public class AskService : IAskService
{
    private const string Key = "lm_ask";
    private readonly IJSRuntime _js;
    private readonly IHardWordsService _hard;
    private List<AskItem>? _items;

    public AskService(IJSRuntime js, IHardWordsService hard)
    {
        _js = js;
        _hard = hard;
    }

    public async Task<List<AskItem>> GetAllAsync()
    {
        if (_items != null) return _items;
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", Key);
        try { _items = string.IsNullOrWhiteSpace(raw) ? new() : JsonSerializer.Deserialize<List<AskItem>>(raw) ?? new(); }
        catch (JsonException) { _items = new(); }
        return _items;
    }

    public async Task<AskItem?> AddAsync(string english, string marathi = "", string context = "")
    {
        english = english.Trim();
        marathi = marathi.Trim();
        if (english.Length == 0 && marathi.Length == 0) return null;
        var items = await GetAllAsync();
        var dupe = items.FirstOrDefault(i => i.IsOpen && i.English == english && i.Marathi == marathi);
        if (dupe != null) return dupe;
        var item = new AskItem
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            English = english,
            Marathi = marathi,
            Context = context.Trim(),
            CreatedOn = DateTime.SpecifyKind(DateTime.Now.Date, DateTimeKind.Unspecified)
        };
        items.Add(item);
        await SaveAsync();
        return item;
    }

    public async Task<bool> AnswerAsync(string id, string marathi, string english, string roman, string taughtBy)
    {
        var item = (await GetAllAsync()).FirstOrDefault(i => i.Id == id);
        if (item == null) return false;
        if (marathi.Trim().Length > 0) item.Marathi = marathi.Trim();
        if (english.Trim().Length > 0) item.English = english.Trim();
        if (item.IsOpen) return false;
        item.Roman = roman.Trim();
        item.TaughtBy = taughtBy.Trim();
        item.AnsweredOn = DateTime.SpecifyKind(DateTime.Now.Date, DateTimeKind.Unspecified);
        await SaveAsync();
        await _hard.AddCustomAsync(item.Marathi, item.English, item.Roman, item.TaughtBy);
        return true;
    }

    public async Task RemoveAsync(string id)
    {
        var items = await GetAllAsync();
        if (items.RemoveAll(i => i.Id == id) > 0) await SaveAsync();
    }

    public async Task<List<string>> GetTeachersAsync() =>
        (await GetAllAsync()).Where(i => i.TaughtBy.Length > 0).GroupBy(i => i.TaughtBy)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();

    private Task SaveAsync() => _js.InvokeVoidAsync("lmStorageSet", Key, JsonSerializer.Serialize(_items)).AsTask();
}
