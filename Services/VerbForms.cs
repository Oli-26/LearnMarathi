using LearnMarathi.Models;

namespace LearnMarathi.Services;

public enum VerbTense { Present, Past, Future }

public record VerbPerson(string Label, string Subject, string Ending, string Hint);

/// <summary>Form is the position in VerbTenses.Future.</summary>
public record FuturePerson(string Label, string Subject, int Form, string Hint);

/// <summary>Who did it, in a past that follows the thing: तो, ती and ते take -ने here, and तू and तुम्ही add Suffix to the verb.</summary>
public record ThingSubject(string English, string Subject, string Plain, string Suffix = "");

/// <summary>A verb's forms in one tense.</summary>
public record VerbFamily(string Infinitive, VerbTense Tense, bool FollowsThing, List<string> Forms);

public static class VerbForms
{
    // Kept apart from the "verbs" deck, which is the verb's meaning in daily review: a slip on an ending should not reset it.
    public const string PastDeck = "verb_past";
    public const string FutureDeck = "verb_future";

    public static readonly VerbPerson[] PresentPersons =
    {
        new("I (m)",        "मी",     "तो",   "मी takes -तो when the speaker is male."),
        new("I (f)",        "मी",     "ते",   "मी takes -ते when the speaker is female."),
        new("You (m, inf)", "तू",     "तोस",  "तू adds -स on top of the gendered ending."),
        new("You (f, inf)", "तू",     "तेस",  "तू adds -स on top of the gendered ending."),
        new("He",           "तो",     "तो",   "Masculine third person → -तो."),
        new("She",          "ती",     "ते",   "Feminine third person → -ते."),
        new("We",           "आम्ही",  "तो",   "आम्ही takes -तो regardless of gender."),
        new("You (formal)", "तुम्ही", "ता",   "तुम्ही → -ता. This is the polite form."),
        new("They",         "ते",     "तात",  "Plural → -तात."),
    };

    public static readonly VerbPerson[] PastPersons =
    {
        new("I (m)",        "मी",     "लो",   "मी takes -लो when the speaker is male."),
        new("I (f)",        "मी",     "ले",   "मी takes -ले when the speaker is female."),
        new("You (m, inf)", "तू",     "लास",  "तू takes -लास for a man."),
        new("You (f, inf)", "तू",     "लीस",  "तू takes -लीस for a woman."),
        new("He",           "तो",     "ला",   "Masculine third person → -ला."),
        new("She",          "ती",     "ली",   "Feminine third person → -ली."),
        new("We",           "आम्ही",  "लो",   "आम्ही takes -लो regardless of gender."),
        new("You (formal)", "तुम्ही", "लात",  "तुम्ही → -लात. This is the polite form."),
        new("They",         "ते",     "ले",   "Plural → -ले."),
    };

    public static readonly FuturePerson[] FuturePersons =
    {
        new("I",            "मी",     0, "मी ends in -ईन or -एन. People say both (करीन, करेन)."),
        new("You (inf)",    "तू",     1, "तू → -शील, the same for a man or a woman."),
        new("He",           "तो",     2, "He and she share one form in the future."),
        new("She",          "ती",     2, "He and she share one form in the future."),
        new("We",           "आम्ही",  3, "आम्ही → -ऊ. The same form also means let's: चला, जाऊ."),
        new("You (formal)", "तुम्ही", 4, "तुम्ही → -आल. Vowel verbs change: द्याल, घ्याल, याल."),
        new("They",         "ते",     5, "Plural → -तील."),
    };

    public static readonly ThingSubject[] ThingSubjects =
    {
        new("I",            "मी",      "मी"),
        new("You",          "तू",      "तू",     "स"),
        new("He",           "त्याने",   "तो"),
        new("She",          "तिने",    "ती"),
        new("We",           "आम्ही",   "आम्ही"),
        new("You (formal)", "तुम्ही",   "तुम्ही",  "त"),
        new("They",         "त्यांनी",  "ते"),
    };

    public static string PastForm(VerbTenses verb, PastObject thing) => verb.Past["mfn".IndexOf(thing.G)];

    /// <summary>तू आंबा खाल्लास, तुम्ही पोळी खाल्लीत: the verb follows the thing, then takes the ending for who did it.</summary>
    public static string PastForm(VerbTenses verb, PastObject thing, ThingSubject subject) => PastForm(verb, thing) + subject.Suffix;

    public static string GenderName(string g) => g switch { "m" => "masculine", "f" => "feminine", _ => "neuter" };

    /// <summary>The -े plural of a past that follows the thing: मोदक केले, beside काम केलं.</summary>
    public static string PluralPast(IReadOnlyList<string> past) => past[0][..^1] + "े";

    /// <summary>Each simple form of each verb, mapped to the family it can be swapped within.</summary>
    public static Dictionary<string, VerbFamily> Families(IEnumerable<Verb> verbs, IEnumerable<VerbTenses> tenses)
    {
        var families = new Dictionary<string, VerbFamily>();
        void Add(VerbFamily family, IEnumerable<string>? extraForms = null)
        {
            foreach (var form in family.Forms.Concat(extraForms ?? Enumerable.Empty<string>()))
                families.TryAdd(form, family);
        }

        foreach (var verb in verbs)
            Add(new VerbFamily(verb.Infinitive, VerbTense.Present, false, PresentPersons.Select(p => verb.PresentStem + p.Ending).Distinct().ToList()),
                new[] { verb.PresentStem + "तं" });

        foreach (var t in tenses)
        {
            Add(new VerbFamily(t.Infinitive, VerbTense.Future, false, t.Future));
            if (t.FollowsThing) Add(new VerbFamily(t.Infinitive, VerbTense.Past, true, t.Past), new[] { PluralPast(t.Past) });
            else Add(new VerbFamily(t.Infinitive, VerbTense.Past, false, PastPersons.Select(p => t.PastStem + p.Ending).Distinct().ToList()),
                new[] { t.PastStem + "लं" });
        }
        return families;
    }

    /// <summary>
    /// Other forms to offer against the answer, leaving out any that would also be right. मी गेलो and मी गेले differ only
    /// by who is speaking, so they are only offered against each other when a तो or ती, or the English, says who that is.
    /// </summary>
    public static List<string> WrongForms(VerbFamily family, string answer, IReadOnlyCollection<string> lineTokens, bool englishNamesGender = false)
    {
        // Never केलं against केले: written text spells the one as the other.
        var wrong = family.Forms.Where(f => f != answer && !SpeechMatch.SameWhenSpoken(f, answer)).ToList();
        if (family.FollowsThing)
        {
            // खाल्लो is what an English speaker reaches for after मी, and is not a word.
            if (lineTokens.Contains("मी")) wrong.Add(family.Forms[0][..^1] + "ो");
        }
        else if (family.Tense != VerbTense.Future && !englishNamesGender && !NamesGender(lineTokens))
        {
            wrong.Remove(GenderTwin(answer));
        }
        return wrong;
    }

    // With मी or तू in the line, a तो or ती is "that": मी तो चित्रपट बघतो.
    private static bool NamesGender(IReadOnlyCollection<string> tokens) =>
        (tokens.Contains("तो") || tokens.Contains("ती")) && !tokens.Contains("मी") && !tokens.Contains("तू");

    private static readonly (string A, string B)[] GenderEndings = { ("तोस", "तेस"), ("लास", "लीस"), ("तो", "ते"), ("लो", "ले") };

    private static string GenderTwin(string form)
    {
        foreach (var (a, b) in GenderEndings)
        {
            if (form.EndsWith(a)) return form[..^a.Length] + b;
            if (form.EndsWith(b)) return form[..^b.Length] + a;
        }
        return form;
    }

    // No tense named for the present: Marathi uses it for "I'll do it" too, and the English shown may say so.
    public static string FormNote(VerbFamily family, string answer, string? thing) => family switch
    {
        { Tense: VerbTense.Present } => "The ending shows who is doing it.",
        { Tense: VerbTense.Future } => "The future ending shows who will do it.",
        { FollowsThing: true } => $"{answer} follows {thing}, the thing, not the person.",
        _ => "This past follows who or what did it."
    };

    /// <summary>Spelled like a form of the verb, but nearly always meant as "that's fine", not "will walk".</summary>
    public static bool IsIdiom(string form) => form == "चालेल";

    /// <summary>The -ऊ form means "we will" only when आम्ही or आपण says so. करू नका is "don't", and बोलू का is "shall I".</summary>
    public static bool IsPlainWeForm(VerbFamily family, string form, IReadOnlyCollection<string> lineTokens) =>
        family.Tense != VerbTense.Future || form != family.Forms[3] || lineTokens.Contains("आम्ही") || lineTokens.Contains("आपण");
}
