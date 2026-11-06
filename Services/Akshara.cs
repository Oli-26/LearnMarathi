using System.Text;

namespace LearnMarathi.Services;

/// <summary>
/// Devanagari syllables (aksharas): an independent vowel, or a consonant cluster joined by virama together with
/// its vowel sign and nasal marks. This is the unit a reader decodes, so it is what gets spaced and highlighted.
/// </summary>
public static class Akshara
{
    private const char Virama = '\u094D';
    private const char Nukta = '\u093C';
    private const char Zwj = '\u200D';

    private static bool IsConsonant(char c) => c is >= 'क' and <= 'ह' or >= '\u0958' and <= '\u095F' or >= '\u0978' and <= '\u097F';

    /// <summary>Signs that belong to the syllable before them. Avagraha (U+093D) stands alone.</summary>
    private static bool IsMark(char c) =>
        c is >= '\u0900' and <= '\u0903' or >= '\u0951' and <= '\u0957' or '\u0962' or '\u0963' or '\u200C' or Zwj
        || (c is >= '\u093A' and <= '\u094F' && c != '\u093D');

    public static List<string> Split(string word)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var c in word)
        {
            var afterVirama = current.Length > 0 && (current[^1] == Virama || (current[^1] == Zwj && current.Length > 1 && current[^2] == Virama));
            var joins = current.Length > 0 && (IsMark(c) || (IsConsonant(c) && afterVirama));
            if (!joins && current.Length > 0)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            current.Append(c);
        }
        if (current.Length > 0) parts.Add(current.ToString());
        return parts;
    }

    private static readonly Dictionary<char, string> Consonants = new()
    {
        ['क'] = "k", ['ख'] = "kh", ['ग'] = "g", ['घ'] = "gh", ['ङ'] = "ng",
        ['च'] = "ch", ['छ'] = "chh", ['ज'] = "j", ['झ'] = "jh", ['ञ'] = "ny",
        ['ट'] = "t", ['ठ'] = "th", ['ड'] = "d", ['ढ'] = "dh", ['ण'] = "n",
        ['त'] = "t", ['थ'] = "th", ['द'] = "d", ['ध'] = "dh", ['न'] = "n",
        ['प'] = "p", ['फ'] = "ph", ['ब'] = "b", ['भ'] = "bh", ['म'] = "m",
        ['य'] = "y", ['र'] = "r", ['ऱ'] = "r", ['ल'] = "l", ['ळ'] = "l", ['व'] = "v",
        ['श'] = "sh", ['ष'] = "sh", ['स'] = "s", ['ह'] = "h",
        // Precomposed nukta letters, mostly in Persian and English loans.
        ['\u0958'] = "q", ['\u0959'] = "kh", ['\u095A'] = "gh", ['\u095B'] = "z",
        ['\u095C'] = "r", ['\u095D'] = "rh", ['\u095E'] = "f", ['\u095F'] = "y",
    };

    private static readonly Dictionary<char, string> VowelSigns = new()
    {
        ['\u093E'] = "aa", ['\u093F'] = "i", ['\u0940'] = "ee", ['\u0941'] = "u", ['\u0942'] = "oo", ['\u0943'] = "ru", ['\u0944'] = "roo",
        // U+0945 is the "a" of English "pack" (पॅक).
        ['\u0945'] = "a", ['\u0946'] = "e", ['\u0947'] = "e", ['\u0948'] = "ai",
        ['\u0949'] = "o", ['\u094A'] = "o", ['\u094B'] = "o", ['\u094C'] = "au",
    };

    private static readonly Dictionary<char, string> Vowels = new()
    {
        ['अ'] = "a", ['आ'] = "aa", ['इ'] = "i", ['ई'] = "ee", ['उ'] = "u", ['ऊ'] = "oo", ['ऋ'] = "ru",
        ['ए'] = "e", ['ऐ'] = "ai", ['ओ'] = "o", ['औ'] = "au",
        ['\u0911'] = "o", ['\u090D'] = "a", ['\u0972'] = "a",
    };

    /// <summary>Each syllable of a word with how it sounds; a syllable before a hyphen ends that part of the word.</summary>
    public static List<(string Text, string Roman)> Breakdown(string word)
    {
        var parts = Split(word);
        return parts.Select((ak, i) => (ak, Roman(ak, i == parts.Count - 1 || !IsLetter(parts[i + 1][0])))).ToList();
    }

    private static bool IsLetter(char c) => IsConsonant(c) || Vowels.ContainsKey(c);

    /// <summary>
    /// How one syllable sounds on its own, letter by letter. A word-final bare consonant drops its "a", as spoken
    /// Marathi does (नाव is naa·v); vowels dropped inside a word are kept, since this is for decoding, not pronunciation.
    /// </summary>
    public static string Roman(string akshara, bool wordFinal)
    {
        var sb = new StringBuilder();
        string? consonant = null;
        void Flush()
        {
            if (consonant == null) return;
            sb.Append(consonant).Append('a');
            consonant = null;
        }

        foreach (var c in akshara)
        {
            if (Consonants.TryGetValue(c, out var k))
            {
                // A consonant still pending here was joined by virama, so it carries no vowel.
                if (consonant != null) sb.Append(consonant);
                consonant = k;
            }
            else if (c == Nukta) consonant = consonant switch { "j" => "z", "ph" => "f", _ => consonant };
            else if (c == Virama)
            {
                if (consonant != null) sb.Append(consonant);
                consonant = null;
            }
            else if (VowelSigns.TryGetValue(c, out var sign))
            {
                sb.Append(consonant).Append(sign);
                consonant = null;
            }
            else if (Vowels.TryGetValue(c, out var v)) sb.Append(v);
            // A word-final consonant + anusvara (झालं, माझं) is the spoken "-a" ending, not an "n".
            else if (c is '\u0902' or '\u0901' && wordFinal && consonant != null && sb.Length == 0) Flush();
            else if (c is '\u0902' or '\u0901') { Flush(); sb.Append('n'); }
            else if (c == '\u0903') { Flush(); sb.Append('h'); }
            else if (c is '\u200C' or Zwj) { }
            else { Flush(); sb.Append(c); }
        }
        if (consonant != null) sb.Append(consonant).Append(wordFinal ? "" : "a");

        // ज्ञ is said "dny" in Marathi.
        return sb.ToString().Replace("jny", "dny");
    }
}
