using LearnMarathi.Data;
using LearnMarathi.Models;
using Microsoft.JSInterop;

namespace LearnMarathi.Services;

/// <summary>One reviewable item, flattened out of whichever deck it came from.</summary>
/// <remarks>Group is the finest topic bucket (word category, else deck); used to keep neighbours varied.</remarks>
public record ReviewCard(string Deck, string DeckLabel, string Id, string Front, string Back, string Pronunciation, string Group)
{
    /// <summary>Never studied; Review shows it as an introduction rather than a question.</summary>
    public bool IsNew { get; init; }

    /// <summary>Quick check straight after an introduction; not spaced recall, so it skips the SRS.</summary>
    public bool IsPractice { get; init; }
}

public enum Mastery { New, Learning, Known }

/// <summary>What the learner picks when they want more new material than the daily allowance.</summary>
public enum LearnKind { Words, Phrases }

public record CardProgress(ReviewCard Card, Mastery Mastery, int Correct, int Wrong, bool Due);

public interface IReviewService
{
    Task<List<CardProgress>> GetProgressAsync();
    Task<List<ReviewCard>> GetAllCardsAsync();
    Task<List<ReviewCard>> GetDueAsync(int max);
    Task<int> GetDueCountAsync();
    Task<(int Due, int New)> GetTodayCountsAsync();
    Task MarkIntroducedAsync();
    Task<List<ReviewCard>> GetHardDrillAsync(int max);
    Task GraduateHardAsync();
    Task<List<CardProgress>> GetHardSuggestionsAsync();
    Task<List<ReviewCard>> GetLearnBatchAsync(LearnKind kind, int count);
    Task<int> GetLearnRemainingAsync(LearnKind kind);
    Task<List<ReviewCard>> GetGoalCardsAsync(string goalId);
    Task<List<ReviewCard>> GetGoalBatchAsync(string goalId, int count);
    Task<(int Learned, int Total)> GetGoalProgressAsync(string goalId);
    Task<List<ReviewCard>> GetGoalTestAsync(string goalId, int max = 15);
    Task<HashSet<string>> GetLearnedFrontsAsync();
    Task<HashSet<string>> GetRecentWordsAsync(TimeSpan window);
    Task<List<string>> GetLookupWordsAsync();
    Task<List<ReviewCard>> GetLookupBatchAsync(int count);
}

public class ReviewService : IReviewService
{
    private readonly IMarathiCharacterRepository _chars;
    private readonly IBasicWordRepository _words;
    private readonly IPhraseRepository _phrases;
    private readonly INumberRepository _numbers;
    private readonly IVerbRepository _verbs;
    private readonly ISentenceRepository _sentences;
    private readonly ICommuteRepository _commute;
    private readonly IHardWordsService _hard;
    private readonly ISrsService _srs;
    private readonly IGlossaryService _glossary;

    private readonly IJSRuntime _js;

    private List<ReviewCard>? _cards;
    private List<ReviewCard> _newOrder = new();
    private readonly Dictionary<LearnKind, List<ReviewCard>> _learnOrder = new();
    private readonly Dictionary<string, List<ReviewCard>> _goalOrder = new();

    private const int NewPerDay = 5;
    private const string IntroKey = "lm_new_intro";

    public ReviewService(
        IMarathiCharacterRepository chars,
        IBasicWordRepository words,
        IPhraseRepository phrases,
        INumberRepository numbers,
        IVerbRepository verbs,
        ISentenceRepository sentences,
        ICommuteRepository commute,
        IHardWordsService hard,
        ISrsService srs,
        IGlossaryService glossary,
        IJSRuntime js)
    {
        _chars = chars;
        _words = words;
        _phrases = phrases;
        _numbers = numbers;
        _verbs = verbs;
        _sentences = sentences;
        _commute = commute;
        _hard = hard;
        _srs = srs;
        _glossary = glossary;
        _js = js;
    }

    public async Task<List<ReviewCard>> GetAllCardsAsync()
    {
        // Custom words change at runtime, so they are appended fresh rather than cached.
        var custom = (await _hard.GetCustomAsync())
            .Select(w => new ReviewCard(HardWordsService.CustomDeck, w.TaughtBy == null ? "My word" : $"From {w.TaughtBy}", w.Id, w.Marathi, w.English, w.Roman, "custom"));
        return (await BaseCardsAsync()).Concat(custom).ToList();
    }

    private async Task<List<ReviewCard>> BaseCardsAsync()
    {
        if (_cards != null) return _cards;

        var cards = new List<ReviewCard>();

        var chars = (await _chars.GetAllCharactersAsync()).ToList();
        cards.AddRange(chars
            .Select(c => new ReviewCard("characters", "Characters", c.Id.ToString(), c.MarathiChar, c.EnglishTranslation, c.Pronunciation, "characters")));

        cards.AddRange(BarakhadiData.Syllables(chars.Where(c => c.CharacterType == "Consonant"))
            .Select(x => new ReviewCard(BarakhadiData.SyllableDeck, "Barakhadi", x.Id, x.Text, x.Roman, x.Roman, $"barakhadi:{x.ConsonantId}")));
        cards.AddRange(BarakhadiData.Conjuncts
            .Select(j => new ReviewCard(BarakhadiData.ConjunctDeck, "Conjuncts", j.Glyph, j.Glyph, j.Roman, j.Parts, "conjuncts")));

        var words = (await _words.GetAllWordsAsync()).ToList();
        var byFrequency = words.OrderBy(w => w.Frequency).ThenBy(w => w.Id).ToList();
        cards.AddRange(words
            .Select(w => new ReviewCard("words", "Words", w.Id.ToString(), w.MarathiWord, w.EnglishTranslation, w.Pronunciation, $"words:{w.Category}")));
        cards.AddRange(words
            .Select(w => new ReviewCard("listen_words", "Listening", w.Id.ToString(), w.MarathiWord, w.EnglishTranslation, w.Pronunciation, $"words:{w.Category}")));

        var phrases = (await _phrases.GetAllAsync()).ToList();
        cards.AddRange(phrases
            .Select(p => new ReviewCard("listen_phrases", "Phrases", p.Id.ToString(), p.MarathiPhrase, p.EnglishTranslation, p.Pronunciation, "phrases")));

        cards.AddRange((await _numbers.GetAllAsync()).Where(n => n.Verified)
            .Select(n => new ReviewCard("numbers", "Numbers", n.Value.ToString(), n.Marathi, n.Value.ToString(), n.Pronunciation, "numbers")));

        var verbs = (await _verbs.GetAllAsync()).ToList();
        cards.AddRange(verbs
            .Select(v => new ReviewCard("verbs", "Verbs", v.Id.ToString(), v.Infinitive, v.EnglishTranslation, v.Pronunciation, $"verbs:{v.Category}")));

        var sentences = (await _sentences.GetAllAsync()).ToList();
        cards.AddRange(sentences
            .Select(x => new ReviewCard("sentences", "Sentences", x.Id.ToString(), x.Marathi, x.English, x.Pronunciation, "sentences")));

        // Key words from Commute episodes; they enter Review only via "Add these words to Review".
        cards.AddRange((await _commute.GetAllAsync())
            .SelectMany(e => e.Vocab.Select(v => (e.Topic, v)))
            .DistinctBy(t => t.v.Marathi)
            .Select(t => new ReviewCard("commute", "Commute", t.v.Marathi, t.v.Marathi, t.v.English, t.v.Roman, $"commute:{t.Topic}")));

        // New material arrives most-common-word first, with a verb or phrase mixed in now and then.
        var newWords = byFrequency.Select(w => cards.First(c => c.Deck == "words" && c.Id == w.Id.ToString())).ToList();
        var newOthers = Mix(cards.Where(c => c.Deck == "verbs"), cards.Where(c => c.Deck == "listen_phrases"), every: 2);
        _newOrder = Mix(newWords, newOthers, every: 3).ToList();

        var newPhrases = phrases.OrderBy(p => p.Frequency).ThenBy(p => p.Id)
            .Select(p => cards.First(c => c.Deck == "listen_phrases" && c.Id == p.Id.ToString()));
        _learnOrder[LearnKind.Words] = Mix(newWords, cards.Where(c => c.Deck == "verbs"), every: 3).ToList();
        _learnOrder[LearnKind.Phrases] = Mix(newPhrases, cards.Where(c => c.Deck == "sentences"), every: 2).ToList();

        BuildGoalOrders(cards, words, phrases, verbs, sentences);

        _cards = cards;
        return cards;
    }

    /// <summary>Each goal's items in teaching order: sources as listed, then frequency (words, phrases) or id.</summary>
    private void BuildGoalOrders(List<ReviewCard> cards, List<BasicWord> words, List<Phrase> phrases, List<Verb> verbs, List<SentenceDrill> sentences)
    {
        var byKey = cards.Where(c => c.Deck is "words" or "listen_phrases" or "verbs" or "sentences")
            .ToDictionary(c => (c.Deck, c.Id));
        // words.json repeats nearly every verb infinitive; the verb card is the one to teach.
        var infinitives = verbs.Select(v => v.Infinitive).ToHashSet();

        IEnumerable<ReviewCard> Of(Source s) => s.Deck switch
        {
            "words" => words.Where(w => w.Category == s.Category && !infinitives.Contains(w.MarathiWord))
                            .OrderBy(w => w.Frequency).ThenBy(w => w.Id).Select(w => byKey[("words", w.Id.ToString())]),
            "phrases" => phrases.Where(p => p.Category == s.Category)
                                .OrderBy(p => p.Frequency).ThenBy(p => p.Id).Select(p => byKey[("listen_phrases", p.Id.ToString())]),
            "verbs" => verbs.Where(v => v.Category == s.Category).OrderBy(v => v.Id).Select(v => byKey[("verbs", v.Id.ToString())]),
            "sentences" => sentences.Where(x => x.Category == s.Category).OrderBy(x => x.Id).Select(x => byKey[("sentences", x.Id.ToString())]),
            _ => Enumerable.Empty<ReviewCard>()
        };

        foreach (var goal in Goals.All)
            _goalOrder[goal.Id] = goal.Sources.SelectMany(Of).DistinctBy(c => c.Front).ToList();
    }

    /// <summary>Cards seen at least once whose interval has elapsed. New cards are not "due".</summary>
    private async Task<List<ReviewCard>> DueCardsAsync()
    {
        var cards = await GetAllCardsAsync();
        var now = DateTime.UtcNow;
        var due = new List<ReviewCard>();

        foreach (var group in cards.GroupBy(c => c.Deck))
        {
            var state = await _srs.GetAllAsync(group.Key);
            // A typed-in word needs no introduction, so it is due as soon as it is added.
            var isCustom = group.Key == HardWordsService.CustomDeck;
            due.AddRange(group.Where(c => state.TryGetValue(c.Id, out var card)
                ? (card.Reps > 0 || isCustom) && card.DueUtc <= now
                : isCustom));
        }

        return due;
    }

    public async Task<List<ReviewCard>> GetDueAsync(int max)
    {
        var fresh = await NewCardsAsync(await NewAllowanceAsync());
        var due = await DueCardsAsync();
        // The same word can be due from both the Words and Listening decks; ask it once.
        var hard = await _hard.GetAllAsync();
        var picked = due.OrderBy(c => hard.Contains(c.Front) ? 0 : 1).ThenBy(_ => Random.Shared.Next())
                        .DistinctBy(c => c.Front).Take(max - fresh.Count).ToList();
        return SpreadByGroup(picked.Concat(fresh).ToList());
    }

    // When one hard word lives in several decks, drill it through the most direct one.
    private static readonly string[] DeckPreference = { HardWordsService.CustomDeck, "words", "verbs", "commute", "listen_phrases" };

    public async Task<List<ReviewCard>> GetHardDrillAsync(int max)
    {
        var hard = await _hard.GetAllAsync();
        var picked = (await GetAllCardsAsync())
            .Where(c => hard.Contains(c.Front))
            .GroupBy(c => c.Front)
            .Select(g => g.OrderBy(c => Array.IndexOf(DeckPreference, c.Deck) is var i && i >= 0 ? i : 99).First())
            .OrderBy(_ => Random.Shared.Next())
            .Take(max)
            .ToList();
        return SpreadByGroup(picked);
    }

    /// <summary>Drops words from the hard list once every deck they appear in has reached Known.</summary>
    public async Task GraduateHardAsync()
    {
        var hard = await _hard.GetAllAsync();
        if (hard.Count == 0) return;
        var progress = await GetProgressAsync();
        foreach (var g in progress.Where(p => hard.Contains(p.Card.Front)).GroupBy(p => p.Card.Front).ToList())
        {
            var seen = g.Where(p => p.Mastery != Mastery.New).ToList();
            if (seen.Count > 0 && seen.All(p => p.Mastery == Mastery.Known)) await _hard.SetAsync(g.Key, false);
        }
    }

    // Three misses is past bad luck: the word is genuinely not sticking.
    private const int SuggestAfterWrong = 3;

    public async Task<List<CardProgress>> GetHardSuggestionsAsync()
    {
        var hard = await _hard.GetAllAsync();
        var dismissed = await _hard.GetDismissedAsync();
        return (await GetProgressAsync())
            .Where(p => !hard.Contains(p.Card.Front) && !dismissed.Contains(p.Card.Front))
            .GroupBy(p => p.Card.Front)
            .Select(g => g.OrderByDescending(p => p.Wrong).First() with { Wrong = g.Sum(p => p.Wrong), Correct = g.Sum(p => p.Correct) })
            .Where(p => p.Wrong >= SuggestAfterWrong)
            .OrderByDescending(p => p.Wrong)
            .ToList();
    }

    /// <summary>Next unstudied cards in teaching order.</summary>
    private async Task<List<ReviewCard>> NewCardsAsync(int count)
    {
        if (count <= 0) return new();
        var seen = await SeenFrontsAsync();
        return Unseen(_newOrder, seen, count);
    }

    /// <summary>Extra new cards on request; deliberately outside the daily allowance.</summary>
    public async Task<List<ReviewCard>> GetLearnBatchAsync(LearnKind kind, int count)
    {
        var seen = await SeenFrontsAsync();
        return Unseen(_learnOrder[kind], seen, count);
    }

    public async Task<int> GetLearnRemainingAsync(LearnKind kind) => (await GetLearnBatchAsync(kind, int.MaxValue)).Count;

    public async Task<List<ReviewCard>> GetGoalCardsAsync(string goalId)
    {
        await SeenFrontsAsync();
        return _goalOrder.TryGetValue(goalId, out var order) ? order : new();
    }

    public async Task<List<ReviewCard>> GetGoalBatchAsync(string goalId, int count)
    {
        var seen = await SeenFrontsAsync();
        return Unseen(_goalOrder.GetValueOrDefault(goalId) ?? new(), seen, count);
    }

    public async Task<List<ReviewCard>> GetGoalTestAsync(string goalId, int max = 15)
    {
        var cards = await GetGoalCardsAsync(goalId);
        if (cards.Count > max)
        {
            var weakness = new Dictionary<ReviewCard, (double Wrong, double Interval)>();
            foreach (var group in cards.GroupBy(c => c.Deck))
            {
                var state = await _srs.GetAllAsync(group.Key);
                foreach (var c in group)
                {
                    if (!state.TryGetValue(c.Id, out var s)) { weakness[c] = (0, 0); continue; }
                    var tries = s.CorrectTotal + s.WrongTotal;
                    weakness[c] = (tries == 0 ? 0 : (double)s.WrongTotal / tries, s.IntervalDays);
                }
            }
            cards = cards.OrderByDescending(c => weakness[c].Wrong).ThenBy(c => weakness[c].Interval).Take(max).ToList();
        }
        return SpreadByGroup(cards);
    }

    public async Task<(int Learned, int Total)> GetGoalProgressAsync(string goalId)
    {
        var seen = await SeenFrontsAsync();
        var order = _goalOrder.GetValueOrDefault(goalId) ?? new();
        return (order.Count(c => seen.Contains(c.Front)), order.Count);
    }

    /// <summary>Every front the learner has met in any deck, plus their own typed-in words.</summary>
    public async Task<HashSet<string>> GetLearnedFrontsAsync()
    {
        var seen = await SeenFrontsAsync();
        seen.UnionWith((await _hard.GetCustomAsync()).Select(w => w.Marathi));
        return seen;
    }

    /// <summary>Single words practised within the window. Phrases are left out: their आहे and मी would match every sentence.</summary>
    public async Task<HashSet<string>> GetRecentWordsAsync(TimeSpan window)
    {
        var since = DateTime.UtcNow - window;
        var recent = new HashSet<string>();
        foreach (var group in (await GetAllCardsAsync()).GroupBy(c => c.Deck))
        {
            var state = await _srs.GetAllAsync(group.Key);
            recent.UnionWith(group.Where(c => state.TryGetValue(c.Id, out var s) && s.LastSeenUtc >= since && GlossaryService.Split(c.Front).Count == 1)
                                  .Select(c => c.Front));
        }
        return recent;
    }

    /// <summary>Words the learner keeps tapping for a meaning and has not studied yet.</summary>
    public async Task<List<string>> GetLookupWordsAsync()
    {
        var seen = await SeenFrontsAsync();
        return (await _glossary.GetFrequentLookupsAsync()).Where(f => !seen.Contains(f)).ToList();
    }

    /// <summary>Introductions for looked-up words; one that no deck teaches becomes the learner's own word.</summary>
    public async Task<List<ReviewCard>> GetLookupBatchAsync(int count)
    {
        var forms = (await GetLookupWordsAsync()).Take(count).ToList();
        var fronts = (await GetAllCardsAsync()).Select(c => c.Front).ToHashSet();
        foreach (var form in forms.Where(f => !fronts.Contains(f)))
            if (await _glossary.FindAsync(form) is { } info)
                await _hard.AddCustomAsync(form, info.English, info.Roman);
        var cards = await GetAllCardsAsync();
        return forms.Select(f => cards.Where(c => c.Front == f).OrderBy(c => Array.IndexOf(DeckPreference, c.Deck) is var i && i >= 0 ? i : 99).FirstOrDefault())
                    .OfType<ReviewCard>()
                    .Select(c => c with { IsNew = true })
                    .ToList();
    }

    /// <summary>A word met in any deck (e.g. Listening) is not new. Also builds the teaching orders.</summary>
    private async Task<HashSet<string>> SeenFrontsAsync()
    {
        var cards = await GetAllCardsAsync();
        var seen = new HashSet<string>();
        foreach (var group in cards.GroupBy(c => c.Deck))
        {
            var state = await _srs.GetAllAsync(group.Key);
            seen.UnionWith(group.Where(c => state.TryGetValue(c.Id, out var s) && s.Reps > 0).Select(c => c.Front));
        }
        return seen;
    }

    private static List<ReviewCard> Unseen(IEnumerable<ReviewCard> order, HashSet<string> seen, int count) =>
        order.Where(c => !seen.Contains(c.Front)).DistinctBy(c => c.Front).Take(count).Select(c => c with { IsNew = true }).ToList();

    private async Task<int> NewAllowanceAsync()
    {
        var (day, used) = await ReadIntroCounterAsync();
        return day == DateTime.Now.Date ? Math.Max(0, NewPerDay - used) : NewPerDay;
    }

    public async Task MarkIntroducedAsync()
    {
        var (day, used) = await ReadIntroCounterAsync();
        var today = DateTime.Now.Date;
        var count = day == today ? used + 1 : 1;
        await _js.InvokeVoidAsync("lmStorageSet", IntroKey, $"{today:yyyy-MM-dd}|{count}");
    }

    private async Task<(DateTime? Day, int Used)> ReadIntroCounterAsync()
    {
        var raw = await _js.InvokeAsync<string?>("lmStorageGet", IntroKey);
        var parts = raw?.Split('|');
        if (parts?.Length == 2 && DateTime.TryParse(parts[0], out var day) && int.TryParse(parts[1], out var used))
            return (day.Date, used);
        return (null, 0);
    }

    /// <summary>Yields from primary, slotting in one item from secondary at every Nth position.</summary>
    private static IEnumerable<T> Mix<T>(IEnumerable<T> primary, IEnumerable<T> secondary, int every)
    {
        using var a = primary.GetEnumerator();
        using var b = secondary.GetEnumerator();
        bool moreA = true, moreB = true;
        for (var i = 1; moreA || moreB; i++)
        {
            if (i % every == 0 && moreB && (moreB = b.MoveNext())) { yield return b.Current; continue; }
            if (moreA && (moreA = a.MoveNext())) { yield return a.Current; continue; }
            if (moreB && (moreB = b.MoveNext())) yield return b.Current;
        }
    }

    /// <summary>Reorders so consecutive cards come from different groups wherever possible.</summary>
    private static List<ReviewCard> SpreadByGroup(List<ReviewCard> cards)
    {
        var remaining = new List<ReviewCard>(cards);
        var result = new List<ReviewCard>(cards.Count);
        while (remaining.Count > 0)
        {
            var last = result.Count > 0 ? result[^1].Group : null;
            // Draw from the largest other group so a dominant category can't pile up at the end.
            var next = remaining
                .Where(c => c.Group != last)
                .GroupBy(c => c.Group)
                .OrderByDescending(g => g.Count())
                .ThenBy(_ => Random.Shared.Next())
                .Select(g => g.First())
                .FirstOrDefault() ?? remaining[0];
            remaining.Remove(next);
            result.Add(next);
        }
        return result;
    }

    // Three straight correct answers reach this interval (1 → 3 → 7.5 days).
    public const double KnownIntervalDays = 7;

    public async Task<List<CardProgress>> GetProgressAsync()
    {
        var cards = await GetAllCardsAsync();
        var now = DateTime.UtcNow;
        var result = new List<CardProgress>(cards.Count);

        foreach (var group in cards.GroupBy(c => c.Deck))
        {
            var state = await _srs.GetAllAsync(group.Key);
            foreach (var c in group)
            {
                if (!state.TryGetValue(c.Id, out var s) || s.Reps == 0)
                {
                    result.Add(new CardProgress(c, Mastery.New, 0, 0, false));
                    continue;
                }
                var mastery = s.IntervalDays >= KnownIntervalDays ? Mastery.Known : Mastery.Learning;
                result.Add(new CardProgress(c, mastery, s.CorrectTotal, s.WrongTotal, s.DueUtc <= now));
            }
        }

        return result;
    }

    public async Task<(int Due, int New)> GetTodayCountsAsync() =>
        ((await DueCardsAsync()).DistinctBy(c => c.Front).Count(), (await NewCardsAsync(await NewAllowanceAsync())).Count);

    public async Task<int> GetDueCountAsync() =>
        (await DueCardsAsync()).DistinctBy(c => c.Front).Count() + (await NewCardsAsync(await NewAllowanceAsync())).Count;
}
