using System.Text.RegularExpressions;
using LearnMarathi.Data;
using LearnMarathi.Models;

namespace LearnMarathi.Services;

/// <summary>A card that would teach some of an episode's unknown words.</summary>
public record LearnItem(ReviewCard Card, List<string> Tokens);

/// <summary>A word no card in the app covers, with the first line it appears in.</summary>
public record MissingWord(string Token, CommuteLine Line);

public record EpisodeComprehension(string EpisodeId, int Known, int Total, List<LearnItem> Learnable, List<MissingWord> NotInApp)
{
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * Known / Total);

    /// <summary>Every word the app can teach here is known; the rest are names, loanwords and words with no card.</summary>
    public bool Ready => Known > 0 && Learnable.Count == 0;
}

/// <summary>A word of a line the learner knows. Key is its base form, so घर and घरी count as one word.</summary>
public record KnownWord(string Form, string Key, bool Hard, bool Recent, bool Function);

/// <summary>
/// A line's words against what the learner has met; names are in no list. Glue is unknown grammar words, kept apart from
/// Unknown because no deck teaches आहे or हा on their own, so they must not make a sentence count as hard.
/// </summary>
public record LineWords(List<KnownWord> Known, List<string> Unknown, List<string> Glue);

public interface IComprehensionService
{
    Task<EpisodeComprehension?> GetAsync(string episodeId);
    Task<List<ReviewCard>> GetLearnBatchAsync(string episodeId, int count);
    Task<List<LineWords>> ProfileLinesAsync(IReadOnlyList<string> lines, IEnumerable<string> recentFronts, IEnumerable<string> hardFronts);
}

public partial class ComprehensionService : IComprehensionService
{
    private static readonly string[] TeachingDecks = { "words", "verbs", "numbers", "listen_phrases", "sentences", "commute" };
    private static readonly Regex Separators = MyRegex();

    [GeneratedRegex(@"[\s.,?!।:;""“”‘’'()\-–/…]+")]
    private static partial Regex MyRegex();

    private readonly ICommuteRepository _commute;
    private readonly IVerbRepository _verbs;
    private readonly IReviewService _review;
    private readonly IGlossaryService _glossary;

    private Dictionary<string, EpisodeComprehension> _cache = new();
    private int _version = -1;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Lexicon? _known, _teachable;

    public ComprehensionService(ICommuteRepository commute, IVerbRepository verbs, IReviewService review, IGlossaryService glossary)
    {
        _commute = commute;
        _verbs = verbs;
        _review = review;
        _glossary = glossary;
    }

    public async Task<EpisodeComprehension?> GetAsync(string episodeId)
    {
        await _gate.WaitAsync();
        try { return await ComputeAsync(episodeId); }
        finally { _gate.Release(); }
    }

    private async Task<EpisodeComprehension?> ComputeAsync(string episodeId)
    {
        await EnsureLexiconsAsync();
        if (_cache.TryGetValue(episodeId, out var hit)) return hit;

        var episode = (await _commute.GetAllAsync()).FirstOrDefault(e => e.Id == episodeId);
        if (episode == null) return null;
        var known = _known!;
        var teachable = _teachable!;

        var tokens = new List<(string Token, CommuteLine Line)>();
        var seen = new HashSet<string>();
        foreach (var line in episode.Lines)
            foreach (var t in Words(line.Marathi))
                if (seen.Add(t)) tokens.Add((t, line));

        int knownCount = 0;
        var learnable = new Dictionary<string, LearnItem>();
        var missing = new List<MissingWord>();
        foreach (var (token, line) in tokens)
        {
            var info = await _glossary.FindAsync(token);
            if (Find(known, token, info).Any()) { knownCount++; continue; }
            var best = Best(Find(teachable, token, info));
            if (best == null) { missing.Add(new MissingWord(token, line)); continue; }
            if (!learnable.TryGetValue(best.Front, out var item)) learnable[best.Front] = item = new LearnItem(best, new());
            item.Tokens.Add(token);
        }

        var result = new EpisodeComprehension(episodeId, knownCount, tokens.Count, learnable.Values.ToList(), missing);
        _cache[episodeId] = result;
        return result;
    }

    public async Task<List<LineWords>> ProfileLinesAsync(IReadOnlyList<string> lines, IEnumerable<string> recentFronts, IEnumerable<string> hardFronts)
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureLexiconsAsync();
            var recent = new Lexicon();
            foreach (var front in recentFronts) foreach (var w in Words(front)) recent.Add(w, null);
            var hard = await HardLexiconAsync(hardFronts);

            var profiles = new List<LineWords>(lines.Count);
            foreach (var line in lines)
            {
                var profile = new LineWords(new(), new(), new());
                foreach (var token in Words(line).Distinct())
                {
                    var pos = await _glossary.PosAsync(token);
                    if (pos == "name") continue;
                    var info = await _glossary.FindAsync(token);
                    var isFunction = IsFunctionWord(token, pos, info?.Base);
                    // A starred word counts as known even if no deck has taught it: the learner chose it.
                    var isHard = Find(hard, token, info).Any();
                    if (!isHard && !Find(_known!, token, info).Any())
                    {
                        (isFunction ? profile.Glue : profile.Unknown).Add(token);
                        continue;
                    }
                    profile.Known.Add(new KnownWord(token, info?.Base ?? token, isHard, Find(recent, token, info).Any(), isFunction));
                }
                profiles.Add(profile);
            }
            return profiles;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Holds base forms too, so starring घरात also covers घरी. In a starred phrase, the मी and आहे are not what is hard.</summary>
    private async Task<Lexicon> HardLexiconAsync(IEnumerable<string> fronts)
    {
        var hard = new Lexicon();
        foreach (var front in fronts)
        {
            var words = Words(front);
            foreach (var word in words)
            {
                var info = await _glossary.FindAsync(word);
                if (words.Count > 1 && IsFunctionWord(word, await _glossary.PosAsync(word), info?.Base)) continue;
                hard.Add(word, null);
                if (info?.Base is { } baseForm) hard.Add(baseForm, null);
            }
        }
        return hard;
    }

    // The glossary types आहे and होती as verbs, but forms of "to be" work as grammar like मी and का do.
    private static bool IsFunctionWord(string word, string? pos, string? baseForm) =>
        pos is "small" or "pronoun" || word == "असणे" || baseForm == "असणे";

    private async Task EnsureLexiconsAsync()
    {
        var learned = await _review.GetLearnedFrontsAsync();
        // The learned set only grows, so its size is a cheap version stamp.
        if (learned.Count == _version && _known != null) return;
        _cache = new();
        _version = learned.Count;
        await BuildLexiconsAsync(learned);
    }

    private async Task BuildLexiconsAsync(HashSet<string> learned)
    {
        var verbs = (await _verbs.GetAllAsync()).Where(v => v.PresentStem.Length >= 2).ToList();
        _known = new Lexicon();
        foreach (var front in learned) foreach (var w in Words(front)) _known.Add(w, null);
        foreach (var v in verbs.Where(v => learned.Contains(v.Infinitive))) _known.AddStem(v.PresentStem, null);

        _teachable = new Lexicon();
        var cards = (await _review.GetAllCardsAsync())
            .Where(c => TeachingDecks.Contains(c.Deck) && !learned.Contains(c.Front)).ToList();
        foreach (var card in cards) foreach (var w in Words(card.Front)) _teachable.Add(w, card);
        var stems = verbs.ToDictionary(v => v.Infinitive, v => v.PresentStem);
        foreach (var card in cards.Where(c => c.Deck == "verbs" && stems.ContainsKey(c.Front))) _teachable.AddStem(stems[card.Front], card);
    }

    public async Task<List<ReviewCard>> GetLearnBatchAsync(string episodeId, int count) =>
        (await GetAsync(episodeId))?.Learnable.Take(count).Select(i => i.Card with { IsNew = true }).ToList() ?? new();

    /// <summary>
    /// A word the glossary knows matches only itself or its base form (घरात as घर, गेलो as जाणे). Guessing from
    /// the spelling is kept for the rest, since it misreads whole words as endings (आणि as आणणे).
    /// </summary>
    private static IEnumerable<ReviewCard?> Find(Lexicon lexicon, string token, WordInfo? info)
    {
        if (info == null) return lexicon.Find(token);
        var exact = lexicon.Exact(token);
        return exact.Any() || info.Base == null ? exact : lexicon.Exact(info.Base);
    }

    /// <summary>Plain teaching cards beat long phrases that merely contain the word.</summary>
    private static ReviewCard? Best(IEnumerable<ReviewCard?> cards) =>
        cards.OfType<ReviewCard>()
             .OrderBy(c => Words(c.Front).Count)
             .ThenBy(c => Array.IndexOf(TeachingDecks, c.Deck))
             .FirstOrDefault();

    /// <summary>Marathi words in a line: Devanagari only, so Latin names and digits are ignored.</summary>
    private static List<string> Words(string text) =>
        Separators.Split(text).Where(t => t.Length > 0 && t.Any(ch => ch >= 'ऀ' && ch <= 'ॿ')).ToList();

    /// <summary>
    /// Word lookup that tolerates Marathi endings: an exact word, a word of 3+ letters followed by up to 4 letters of
    /// ending (घर, घरात), or a verb stem followed by up to 4 (बोल, बोलतो). Exact matching alone would badly undercount.
    /// </summary>
    private class Lexicon
    {
        private const int MaxEnding = 4;
        private readonly Dictionary<string, List<ReviewCard?>> _words = new();
        private readonly Dictionary<string, List<ReviewCard?>> _stems = new();

        public void Add(string word, ReviewCard? card) => Put(_words, word, card);
        public void AddStem(string stem, ReviewCard? card) => Put(_stems, stem, card);

        private static void Put(Dictionary<string, List<ReviewCard?>> map, string key, ReviewCard? card)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = new();
            list.Add(card);
        }

        public IEnumerable<ReviewCard?> Exact(string word) =>
            _words.TryGetValue(word, out var hit) ? hit : Enumerable.Empty<ReviewCard?>();

        public IEnumerable<ReviewCard?> Find(string token)
        {
            if (_words.TryGetValue(token, out var exact)) return exact;
            for (var len = token.Length - 1; len >= 3; len--)
                if (token.Length - len <= MaxEnding && _words.TryGetValue(token[..len], out var prefixed)) return prefixed;
            for (var len = token.Length - 1; len >= 2; len--)
                if (token.Length - len <= MaxEnding && _stems.TryGetValue(token[..len], out var stemmed)) return stemmed;
            return Enumerable.Empty<ReviewCard?>();
        }
    }
}
