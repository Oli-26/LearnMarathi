using System.Text.Json;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

public enum WordColours { Off, Verbs, All }

/// <summary>Reading options. Most are CSS classes set by lmApplyPrefs in index.html; the rest change behaviour.</summary>
public class ReadingPrefs
{
    public bool Spaced { get; set; }
    public bool PlainFont { get; set; }
    public bool Bigger { get; set; }
    public bool Upright { get; set; }
    public bool HideLines { get; set; }
    public bool Syllables { get; set; }
    public WordColours Colours { get; set; }
    public bool SlowVoice { get; set; }
    public bool NoAutoAdvance { get; set; }
    /// <summary>Say-able questions are always asked out loud, and the mic starts by itself.</summary>
    public bool TalkToAnswer { get; set; }
}

public interface IPrefsService
{
    event Action? Changed;
    Task<ReadingPrefs> GetAsync();
    Task SaveAsync(ReadingPrefs prefs);
}

public class PrefsService : IPrefsService
{
    // index.html reads this key directly, before .NET starts.
    private const string Key = "lm_prefs";
    private readonly IJSRuntime _js;
    private ReadingPrefs? _prefs;

    public event Action? Changed;

    public PrefsService(IJSRuntime js) { _js = js; }

    public async Task<ReadingPrefs> GetAsync()
    {
        if (_prefs != null) return _prefs;
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", Key);
        try { _prefs = string.IsNullOrWhiteSpace(raw) ? new() : JsonSerializer.Deserialize<ReadingPrefs>(raw) ?? new(); }
        catch (JsonException) { _prefs = new(); }
        return _prefs;
    }

    public async Task SaveAsync(ReadingPrefs prefs)
    {
        _prefs = prefs;
        await _js.InvokeVoidAsync("lmStorageSet", Key, JsonSerializer.Serialize(prefs));
        await _js.InvokeVoidAsync("lmApplyPrefs");
        Changed?.Invoke();
    }
}
