using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LearnMarathi.Services;

/// <summary>What recogniseSpeech in index.html resolves to.</summary>
public record SpeechAttempt(bool Ok, List<string> Matches, string? Message);

/// <summary>Which words of a line were caught, from the recogniser's best guess at it.</summary>
public record LineMatch(bool[] Heard, double Score, string Guess)
{
    // Two words in three: the recogniser misses some of even a good speaker's words, and "I said it right" covers the rest.
    public const double PassMark = 0.65;
    public bool Passed => Score >= PassMark;
}

public static class SpeechMatch
{
    // Shorter words are found inside other words too easily (तो in वाचतो) to look for them in a run-together guess.
    private const int MinJoinedLength = 4;

    public static LineMatch MatchLine(IReadOnlyList<string> words, IEnumerable<string> guesses)
    {
        var best = new LineMatch(new bool[words.Count], 0, "");
        foreach (var guess in guesses)
        {
            var heard = HeardWords(words, guess);
            var score = words.Count == 0 ? 0 : (double)heard.Count(h => h) / words.Count;
            if (score > best.Score || best.Guess.Length == 0) best = new LineMatch(heard, score, guess);
        }
        return best;
    }

    private static bool[] HeardWords(IReadOnlyList<string> words, string guess)
    {
        var tokens = guess.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Normalise).Where(t => t.Length > 0).ToList();
        var joined = string.Concat(tokens);
        var heard = new bool[words.Count];
        for (var i = 0; i < words.Count; i++)
        {
            var want = Normalise(words[i]);
            var allowed = Math.Max(want.Length >= 4 ? 1 : 0, want.Length / 6);
            heard[i] = tokens.Any(t => Distance(t, want) <= allowed) || (want.Length >= MinJoinedLength && joined.Contains(want));
        }

        // Recognisers write दहा as 10 and सेकंड as second, and neither can be compared, so each stands in for one word.
        // A Latin word only does so alongside Marathi that matched, or saying anything in English would pass.
        var standIns = tokens.Count(t => t.All(char.IsDigit));
        if (heard.Any(h => h)) standIns += tokens.Count(t => !t.All(char.IsDigit) && !t.Any(ch => ch >= 'ऀ' && ch <= 'ॿ'));
        for (var i = 0; i < heard.Length && standIns > 0; i++)
        {
            if (heard[i]) continue;
            heard[i] = true;
            standIns--;
        }
        return heard;
    }

    /// <summary>
    /// True if any recogniser guess is close enough to the target. Recognisers are shaky on short
    /// Marathi words, so this allows a stray word around it and roughly one slip per six letters.
    /// </summary>
    public static bool IsMatch(string target, IEnumerable<string> heard)
    {
        var want = Normalise(target);
        if (want.Length == 0) return false;
        var allowed = Math.Max(want.Length >= 4 ? 1 : 0, want.Length / 6);

        foreach (var guess in heard)
        {
            var got = Normalise(guess);
            if (got.Length == 0) continue;
            if (got == want || got.Contains(want)) return true;
            if (Distance(got, want) <= allowed) return true;
        }
        return false;
    }

    /// <summary>True for a spoken form and its written spelling: केलं and केले, झालंय and झालेय.</summary>
    public static bool SameWhenSpoken(string a, string b) => Normalise(a) == Normalise(b);

    // The app has what people say (माझं), but recognisers often write the book spelling (माझे).
    private static readonly Regex WrittenEnding = new("े(?=[सतय]?$)");

    private static string Normalise(string s) =>
        string.Concat(s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => WrittenEnding.Replace(Letters(w), "ं")));

    // Drops punctuation, nukta and joiners, which recognisers insert inconsistently.
    private static string Letters(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (ch == '़' || ch == '‌' || ch == '‍') continue;
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || cat == UnicodeCategory.OtherPunctuation) continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
