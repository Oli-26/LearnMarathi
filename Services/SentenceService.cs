using System.Text.RegularExpressions;
using LearnMarathi.Data;
using LearnMarathi.Models;

namespace LearnMarathi.Services;

public enum SentenceTask { Read, Gap, Listen, Build }

/// <summary>One sentence from any content. Deck and Id say where its SRS state lives.</summary>
public record SentenceLine(string Deck, string Id, string Marathi, string Roman, string English, List<string> Tokens, List<string> Distractors, string Note);

/// <summary>One question. Options are meanings (Read, Listen), words for the gap (Gap) or the word bank (Build).</summary>
public record SentenceCard(SentenceLine Line, SentenceTask Task, List<string> Options, LineWords Words)
{
    public string Blank { get; init; } = "";
    public bool IsNew { get; init; }

    /// <summary>A gap whose options are all forms of one verb, so it tests the ending and not the meaning.</summary>
    public bool IsForm { get; init; }

    /// <summary>Second go at a line just introduced; not spaced recall, so it skips the SRS.</summary>
    public bool IsPractice { get; init; }
    public bool IsRetry { get; init; }
}

public record SentenceCounts(int Due, int Ready)
{
    public int Total => Due + Ready;
}

public interface ISentenceService
{
    Task<List<SentenceCard>> GetSessionAsync(int maxCards);
    Task<SentenceCounts> GetCountsAsync();
    Task<(int Seen, int Known, int Total)> GetProgressAsync();
}

/// <summary>
/// Sentences from every deck, served once the learner knows most of their words. Kept out of ReviewCard on purpose:
/// daily review stays pure vocabulary, and meeting a sentence does not mark its words as learned.
/// </summary>
public partial class SentenceService : ISentenceService
{
    private const string LineDeck = "lines";
    private const string DrillDeck = "sentences";
    private const int MinWords = 3;
    private const int MaxWords = 9;
    private const int MaxUnknown = 2;
    private const int MinNewPerSession = 3;
    // Building a longer line straight after first reading it is a memory test, not practice.
    private const int MaxBuildWordsWhenNew = 6;
    private const int MinWrongForms = 2;
    private static readonly TimeSpan RecentWindow = TimeSpan.FromHours(24);

    // What a word adds to a line's score. A starred word beats a line of four ordinary ones, even after two unknowns.
    private const double HardWorth = 8;
    private const double RecentWorth = 2;
    private const double WordWorth = 1;
    private const double UnknownCost = 1.5;
    private const double LengthCost = 0.1;
    private const double Jitter = 0.5;

    private readonly ISentenceRepository _drills;
    private readonly IPhraseRepository _phrases;
    private readonly ICommuteRepository _commute;
    private readonly IStoryRepository _stories;
    private readonly ILineRepository _lines;
    private readonly IComprehensionService _comprehension;
    private readonly IReviewService _review;
    private readonly IHardWordsService _hard;
    private readonly ISrsService _srs;
    private readonly IGlossaryService _glossary;
    private readonly IVerbRepository _verbs;
    private readonly IVerbTenseRepository _tenses;

    private List<SentenceLine>? _pool;
    private readonly Dictionary<string, List<string>> _formsByPos = new();
    private Dictionary<string, VerbFamily> _families = new();

    public SentenceService(ISentenceRepository drills, IPhraseRepository phrases, ICommuteRepository commute, IStoryRepository stories, ILineRepository lines,
        IComprehensionService comprehension, IReviewService review, IHardWordsService hard, ISrsService srs, IGlossaryService glossary,
        IVerbRepository verbs, IVerbTenseRepository tenses)
    {
        _verbs = verbs;
        _tenses = tenses;
        _drills = drills;
        _phrases = phrases;
        _commute = commute;
        _stories = stories;
        _lines = lines;
        _comprehension = comprehension;
        _review = review;
        _hard = hard;
        _srs = srs;
        _glossary = glossary;
    }

    private record Scored(SentenceLine Line, LineWords Words, SrsCard? State)
    {
        public bool Seen => State is { Reps: > 0 };
    }

    public async Task<List<SentenceCard>> GetSessionAsync(int maxCards)
    {
        var scored = await ScoreAsync();
        var due = Due(scored);
        var ready = Ready(scored);
        var newCount = Math.Min(ready.Count, Math.Max(MinNewPerSession, (maxCards - due.Count) / 2));
        var known = scored.SelectMany(s => s.Words.Known).Select(w => w.Form).ToHashSet();

        var cards = new List<SentenceCard>();
        foreach (var s in due.Take(maxCards - newCount * 2).OrderBy(_ => Random.Shared.Next()))
            cards.Add(await CardAsync(s, TaskFor(s.State!), known));

        // Read first, then asked back in the order taught, so every line gets the same gap after its introduction.
        var fresh = PickCrossover(ready, newCount, UsedWords(scored));
        foreach (var s in fresh)
            cards.Add(await CardAsync(s, SentenceTask.Read, known) with { IsNew = true });
        foreach (var s in fresh)
        {
            var task = s.Line.Tokens.Count <= MaxBuildWordsWhenNew ? SentenceTask.Build : SentenceTask.Gap;
            cards.Add(await CardAsync(s, task, known) with { IsPractice = true });
        }
        return cards;
    }

    public async Task<SentenceCounts> GetCountsAsync()
    {
        var scored = await ScoreAsync();
        return new SentenceCounts(Due(scored).Count, Ready(scored).Count);
    }

    public async Task<(int Seen, int Known, int Total)> GetProgressAsync()
    {
        var pool = await PoolAsync();
        var lines = await _srs.GetAllAsync(LineDeck);
        var drills = await _srs.GetAllAsync(DrillDeck);
        var seen = pool.Select(l => (l.Deck == DrillDeck ? drills : lines).GetValueOrDefault(l.Id)).Where(s => s is { Reps: > 0 }).ToList();
        return (seen.Count, seen.Count(s => s!.IntervalDays >= ReviewService.KnownIntervalDays), pool.Count);
    }

    /// <summary>Each line gets harder as its interval grows; a wrong answer resets the interval, so it drops back to reading.</summary>
    private static SentenceTask TaskFor(SrsCard state) => state.IntervalDays switch
    {
        < 1 => SentenceTask.Read,
        < 3 => SentenceTask.Gap,
        < ReviewService.KnownIntervalDays => SentenceTask.Listen,
        _ => SentenceTask.Build
    };

    private static List<Scored> Due(List<Scored> scored)
    {
        var now = DateTime.UtcNow;
        return scored.Where(s => s.Seen && s.State!.DueUtc <= now)
                     .OrderBy(s => s.Words.Known.Any(w => w.Hard) ? 0 : 1)
                     .ThenBy(s => s.State!.DueUtc)
                     .ToList();
    }

    /// <summary>
    /// Unseen lines the learner can mostly read, and with at least one real word they know: a line of only मी and आहे
    /// crosses nothing over. A starred word is worth a harder sentence, so it skips the "mostly".
    /// </summary>
    private static List<Scored> Ready(List<Scored> scored) =>
        scored.Where(s => !s.Seen && s.Words.Unknown.Count <= MaxUnknown && s.Words.Known.Any(w => w.Hard || !w.Function)
                          && (s.Words.Known.Count > s.Words.Unknown.Count || s.Words.Known.Any(w => w.Hard)))
              .ToList();

    /// <summary>How many sentences already met use each word, so practice spreads across everything the learner knows.</summary>
    private static Dictionary<string, int> UsedWords(List<Scored> scored)
    {
        var used = new Dictionary<string, int>();
        foreach (var word in scored.Where(s => s.Seen).SelectMany(s => s.Words.Known.DistinctBy(w => w.Key)))
            used[word.Key] = used.GetValueOrDefault(word.Key) + 1;
        return used;
    }

    /// <summary>
    /// Each pick is the line that adds the most: hard words above all, then words not yet used in a sentence, whose worth
    /// shrinks with every use. Lines therefore combine several known words, and a session covers as many as it can.
    /// </summary>
    private static List<Scored> PickCrossover(List<Scored> ready, int count, Dictionary<string, int> used)
    {
        var left = new List<Scored>(ready);
        var picked = new List<Scored>();
        while (picked.Count < count && left.Count > 0)
        {
            var best = left.MaxBy(s => Gain(s, used) + Random.Shared.NextDouble() * Jitter)!;
            left.Remove(best);
            picked.Add(best);
            foreach (var word in best.Words.Known.DistinctBy(w => w.Key))
                used[word.Key] = used.GetValueOrDefault(word.Key) + 1;
        }
        return picked;
    }

    private static double Gain(Scored s, Dictionary<string, int> used) =>
        s.Words.Known.DistinctBy(w => w.Key).Sum(w => Worth(w) / (1 + used.GetValueOrDefault(w.Key)))
        - s.Words.Unknown.Count * UnknownCost
        - s.Line.Tokens.Count * LengthCost;

    // मी and आहे are in every other sentence, so meeting them again says nothing unless the learner starred one.
    private static double Worth(KnownWord word) =>
        word.Hard ? HardWorth : word.Function ? 0 : word.Recent ? RecentWorth : WordWorth;

    private async Task<List<Scored>> ScoreAsync()
    {
        var pool = await PoolAsync();
        var recent = await _review.GetRecentWordsAsync(RecentWindow);
        var hard = await _hard.GetAllAsync();
        var profiles = await _comprehension.ProfileLinesAsync(pool.Select(l => l.Marathi).ToList(), recent, hard);
        var lines = await _srs.GetAllAsync(LineDeck);
        var drills = await _srs.GetAllAsync(DrillDeck);
        return pool.Select((l, i) => new Scored(l, profiles[i], (l.Deck == DrillDeck ? drills : lines).GetValueOrDefault(l.Id))).ToList();
    }

    private async Task<SentenceCard> CardAsync(Scored s, SentenceTask task, HashSet<string> knownForms)
    {
        var line = s.Line;
        if (task == SentenceTask.Gap)
        {
            if (PickBlank(s) is { } blank)
            {
                if (await FormCardAsync(s, blank) is { } formCard) return formCard;
                var words = await WrongWordsAsync(line, blank, 3, knownForms);
                words.Add(blank);
                return new SentenceCard(line, task, Shuffled(words), s.Words) { Blank = blank };
            }
            task = SentenceTask.Listen;
        }
        if (task == SentenceTask.Build)
        {
            var extras = line.Distractors.Count > 0 ? line.Distractors : await BuildExtrasAsync(s, knownForms);
            return new SentenceCard(line, task, Shuffled(line.Tokens.Concat(extras)), s.Words);
        }
        return new SentenceCard(line, task, MeaningOptions(line), s.Words);
    }

    /// <summary>
    /// Asks for the right form of the verb in the gap, or null if the line cannot show which is right. A past that follows
    /// the thing needs that thing named just before it, uninflected: in आजीने विचारलं, the word before is who asked.
    /// </summary>
    private async Task<SentenceCard?> FormCardAsync(Scored s, string blank)
    {
        if (!_families.TryGetValue(blank, out var family)) return null;
        // The same spelling can be another word: आले is also ginger.
        if ((await _glossary.FindAsync(blank))?.Base != family.Infinitive) return null;
        if (VerbForms.IsIdiom(blank) || !VerbForms.IsPlainWeForm(family, blank, s.Line.Tokens)) return null;

        var at = s.Line.Tokens.IndexOf(blank);
        var before = at > 0 ? s.Line.Tokens[at - 1] : null;
        var after = at + 1 < s.Line.Tokens.Count ? s.Line.Tokens[at + 1] : null;
        if (await IsInLongerVerbAsync(family, before, after)) return null;

        string? thing = null;
        if (family.FollowsThing)
        {
            thing = before;
            if (thing == null || thing.EndsWith("ने") || thing.EndsWith("नी")) return null;
            if (await _glossary.PosAsync(thing) != "noun" || (await _glossary.FindAsync(thing))?.Base != null) return null;
        }

        var namesGender = s.Line.English.StartsWith("(a ") || s.Line.English.StartsWith("(to a ");
        var wrong = VerbForms.WrongForms(family, blank, s.Line.Tokens, namesGender);
        if (wrong.Count < MinWrongForms) return null;

        var line = s.Line.Note.Length > 0 ? s.Line : s.Line with { Note = VerbForms.FormNote(family, blank, thing) };
        return new SentenceCard(line, SentenceTask.Gap, Shuffled(Shuffled(wrong).Take(3).Append(blank)), s.Words) { Blank = blank, IsForm = true };
    }

    /// <summary>
    /// True when the word is one piece of a longer verb, where its ending is not free to change: जाता येईल is "can go", and
    /// प्यायला जाऊया is "go to drink". Only a form of "to be" may follow, as in बोललो आहे.
    /// </summary>
    private async Task<bool> IsInLongerVerbAsync(VerbFamily family, string? before, string? after)
    {
        if (before != null && (await _glossary.PosAsync(before) == "verb" || (family.Infinitive == "येणे" && before.EndsWith("ता")))) return true;
        if (after == null || await _glossary.PosAsync(after) != "verb") return false;
        return (await _glossary.FindAsync(after))?.Base != "असणे" && after != "असणे";
    }

    /// <summary>
    /// Hard words first, then recent ones, then the rest, with verbs ahead of their rank since their endings are worth
    /// testing; blanking आहे or मी tests little. A word repeated in the line would give away its own gap.
    /// </summary>
    private string? PickBlank(Scored s) =>
        s.Words.Known.Where(w => s.Line.Tokens.Count(t => t == w.Form) == 1)
                     .OrderBy(w => (w.Hard ? 0 : w.Recent ? 2 : 4) + (w.Function ? 1 : 0) - (_families.ContainsKey(w.Form) ? 1 : 0))
                     .ThenBy(_ => Random.Shared.Next())
                     .Select(w => w.Form)
                     .FirstOrDefault();

    private async Task<List<string>> BuildExtrasAsync(Scored s, HashSet<string> knownForms)
    {
        var extras = new List<string>();
        var seeds = s.Words.Known.Select(w => w.Form).Concat(s.Words.Unknown).Where(s.Line.Tokens.Contains).OrderBy(_ => Random.Shared.Next()).Take(2);
        foreach (var seed in seeds) extras.AddRange(await WrongWordsAsync(s.Line, seed, 1, knownForms));
        return extras.Distinct().ToList();
    }

    /// <summary>
    /// Same type of word as the answer, known and same-ending first so grammar alone does not give it away. Never another
    /// form or synonym of a word in the line: the English could not tell जातो from जाते, or खूप from फार.
    /// </summary>
    private async Task<List<string>> WrongWordsAsync(SentenceLine line, string answer, int count, HashSet<string> knownForms)
    {
        var taken = new HashSet<string>(line.Tokens);
        var bases = new HashSet<string>();
        var meanings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in line.Tokens)
        {
            var info = await _glossary.FindAsync(token);
            bases.Add(info?.Base ?? token);
            if (info != null) meanings.Add(info.English);
            taken.UnionWith((await _glossary.SynonymsAsync(token)).SelectMany(g => g.Words).SelectMany(w => w.Forms));
        }

        var pos = await _glossary.PosAsync(answer) ?? "";
        var candidates = _formsByPos.GetValueOrDefault(pos, new())
            .OrderBy(_ => Random.Shared.Next())
            .OrderBy(f => knownForms.Contains(f) ? 0 : 1)
            .ThenBy(f => f[^1] == answer[^1] ? 0 : 1);

        var wrong = new List<string>();
        foreach (var form in candidates)
        {
            if (wrong.Count == count) break;
            if (taken.Contains(form) || line.Tokens.Any(t => SpeechMatch.SameWhenSpoken(t, form))) continue;
            var info = await _glossary.FindAsync(form);
            if (bases.Contains(info?.Base ?? form) || (info != null && meanings.Contains(info.English))) continue;
            wrong.Add(form);
        }
        return wrong;
    }

    /// <summary>
    /// Lines sharing words come first, so spotting one familiar word is not enough. Near-paraphrases are left out:
    /// "How much is it?" against "How much is it, uncle?" would be a coin toss.
    /// </summary>
    private List<string> MeaningOptions(SentenceLine line)
    {
        var tokens = line.Tokens.ToHashSet();
        var english = EnglishWords(line.English);
        var wrong = _pool!
            .Where(o => o.English != line.English && Similarity(english, EnglishWords(o.English)) <= 0.6)
            .OrderBy(_ => Random.Shared.Next())
            .OrderByDescending(o => o.Tokens.Count(tokens.Contains))
            .ThenBy(o => Math.Abs(o.English.Length - line.English.Length) / 8)
            .Select(o => o.English)
            .Distinct()
            .Take(3);
        return Shuffled(wrong.Append(line.English));
    }

    // A leading "(a man says)" is a stage direction, not part of the meaning being compared.
    private static HashSet<string> EnglishWords(string text) =>
        text[(text.StartsWith('(') ? text.IndexOf(')') + 1 : 0)..].ToLowerInvariant().Split(new[] { ' ', ',', '.', '?', '!', ';', ':', '"' }, StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    private static double Similarity(HashSet<string> a, HashSet<string> b) =>
        (double)a.Count(b.Contains) / Math.Max(1, a.Union(b).Count());

    private static List<string> Shuffled(IEnumerable<string> items) => items.OrderBy(_ => Random.Shared.Next()).ToList();

    private async Task<List<SentenceLine>> PoolAsync()
    {
        if (_pool != null) return _pool;

        var lines = new Dictionary<string, SentenceLine>();
        // Drills go first and keep their own deck, so progress from before this mode still counts.
        foreach (var d in await _drills.GetAllAsync())
            lines.TryAdd(d.Marathi, new SentenceLine(DrillDeck, d.Id.ToString(), d.Marathi, d.Pronunciation, d.English, d.Tokens, d.Distractors, d.Note));

        void Add(string marathi, string roman, string english)
        {
            var tokens = GlossaryService.Split(marathi).Select(p => p.Word).Where(w => w.Length > 0).ToList();
            if (tokens.Count is < MinWords or > MaxWords) return;
            var id = string.Join(' ', tokens);
            lines.TryAdd(id, new SentenceLine(LineDeck, id, marathi, roman, english, tokens, new(), ""));
        }

        foreach (var p in await _phrases.GetAllAsync()) Add(p.MarathiPhrase, p.Pronunciation, p.EnglishTranslation);
        var scripted = (await _commute.GetAllAsync()).SelectMany(e => e.Lines)
            .Concat((await _stories.GetAllAsync()).SelectMany(s => s.Lines))
            .Concat(await _lines.GetAllAsync());
        foreach (var line in scripted)
            foreach (var (marathi, roman, english) in Sentences(line))
                Add(marathi, roman, english);

        foreach (var form in lines.Values.SelectMany(l => l.Tokens).Distinct())
        {
            var pos = await _glossary.PosAsync(form) ?? "";
            if (!_formsByPos.TryGetValue(pos, out var forms)) _formsByPos[pos] = forms = new();
            forms.Add(form);
        }

        _families = VerbForms.Families(await _verbs.GetAllAsync(), await _tenses.GetAllAsync());
        _pool = lines.Values.ToList();
        return _pool;
    }

    [GeneratedRegex(@"(?<=[.?!।])\s+")]
    private static partial Regex SentenceEnd();

    /// <summary>A script line can hold several sentences; split only where all three languages clearly line up.</summary>
    private static IEnumerable<(string Marathi, string Roman, string English)> Sentences(CommuteLine line)
    {
        string marathi = Clean(line.Marathi), roman = Clean(line.Roman), english = Clean(line.English);
        var m = SentenceEnd().Split(marathi);
        var r = SentenceEnd().Split(roman);
        var e = SentenceEnd().Split(english);
        if (m.Length == r.Length && m.Length == e.Length && m.Select(Ending).SequenceEqual(e.Select(Ending)))
            return m.Select((_, i) => (m[i], r[i], e[i]));
        return new[] { (marathi, roman, english) };
    }

    // Story dialogue is quoted; a split would strand the marks and a lone sentence does not need them.
    private static string Clean(string text) => text.Replace("\"", "").Replace("“", "").Replace("”", "").Trim();

    private static char Ending(string sentence) => sentence.LastOrDefault() is var c && c == '।' ? '.' : c;
}
