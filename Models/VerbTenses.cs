namespace LearnMarathi.Models;

/// <summary>
/// A verb's past and future. Its past either follows the person (PastStem, PastEn) or the thing acted on (Past as
/// masculine, feminine, neuter, with Objects to practise on). समजणे has no entry: it takes मला, not a subject.
/// </summary>
public class VerbTenses
{
    public string Infinitive { get; set; } = string.Empty;
    public string En { get; set; } = string.Empty;
    public string PastEn { get; set; } = string.Empty;

    /// <summary>मी, तू, तो and ती, आम्ही, तुम्ही, ते.</summary>
    public List<string> Future { get; set; } = new();
    public string PastStem { get; set; } = string.Empty;
    public List<string> Past { get; set; } = new();
    public List<PastObject> Objects { get; set; } = new();

    public bool FollowsThing => Past.Count > 0;
}

public class PastObject
{
    public string Mr { get; set; } = string.Empty;

    /// <summary>m, f or n.</summary>
    public string G { get; set; } = string.Empty;

    /// <summary>The whole English predicate, since करणे is "made a call" but also "did the work".</summary>
    public string En { get; set; } = string.Empty;
}
