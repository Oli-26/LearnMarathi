using System.Net.Http.Json;
using LearnMarathi.Data;
using LearnMarathi.Models;

namespace LearnMarathi.Services;

/// <summary>Forms is more than one when people say it both ways (केले, केलं). Spoken is what a tap reads out.</summary>
public record FormCell(IReadOnlyList<string> Forms, string Spoken)
{
    public string Text => string.Join(" / ", Forms);
}

/// <summary>Two cells are male then female; one means the form does not change.</summary>
public record FormRow(string Label, IReadOnlyList<FormCell> Cells);

public record FormTable(string Name, string Title, IReadOnlyList<FormRow> Rows, string? Note = null, bool Unchecked = true)
{
    public bool Has(string form) => Rows.Any(r => r.Cells.Any(c => c.Forms.Contains(form)));
}

/// <summary>Start is the table to open on: the one the tapped word is from.</summary>
public record WordFormSet(string Head, bool IsVerb, IReadOnlyList<FormTable> Tables, int Start = 0);

public class WordFormData
{
    public List<VerbFormEntry> Verbs { get; set; } = new();
    public List<string> Describing { get; set; } = new();
    public List<IrregularForms> Irregular { get; set; } = new();
    public List<List<string>> ThreeWay { get; set; } = new();
    public List<List<string>> Pairs { get; set; } = new();
}

public class IrregularForms
{
    public List<string> Forms { get; set; } = new();
}

/// <summary>Kind: person (मी गेलो), thing (मी आंबा खाल्ला), mala (मला आंबा मिळाला) or it (तास संपला).</summary>
public class VerbFormEntry
{
    public string Infinitive { get; set; } = "";
    public string Stem { get; set; } = "";
    public string Kind { get; set; } = "person";
    public string? PastStem { get; set; }
    public List<string>? Past { get; set; }
    public List<string>? Future { get; set; }
    public List<string>? PresentForms { get; set; }
    public List<string>? PastForms { get; set; }
    public string? PresentIt { get; set; }
    public string? PastIt { get; set; }
    public string? PresentNote { get; set; }
}

public interface IWordFormsService
{
    /// <summary>The verb tables or male and female forms for a tapped word, or null if it has none.</summary>
    Task<WordFormSet?> FindAsync(string form);
}

public class WordFormsService : IWordFormsService
{
    private readonly HttpClient _http;
    private readonly IGlossaryService _glossary;
    private readonly IVerbRepository _verbs;
    private readonly IVerbTenseRepository _tenses;

    private Dictionary<string, WordFormSet>? _verbTables;
    private Dictionary<string, WordFormSet> _verbByForm = new();
    private Dictionary<string, WordFormSet> _genderByForm = new();

    public WordFormsService(HttpClient http, IGlossaryService glossary, IVerbRepository verbs, IVerbTenseRepository tenses)
    {
        _http = http;
        _glossary = glossary;
        _verbs = verbs;
        _tenses = tenses;
    }

    public async Task<WordFormSet?> FindAsync(string form)
    {
        await LoadAsync();
        var info = await _glossary.FindAsync(form);
        var pos = await _glossary.PosAsync(form);

        var verb = info?.Base is { } b && _verbTables!.TryGetValue(b, out var byBase) ? byBase
                 : _verbTables!.TryGetValue(form, out var self) ? self
                 : pos is "verb" or null ? _verbByForm.GetValueOrDefault(form)
                 : null;
        // A name can look like a form: ओली is the app's Oli, not the feminine of ओला.
        var gender = pos == "name" ? null
                   : _genderByForm.GetValueOrDefault(form) ?? (info?.Base is { } gb ? _genderByForm.GetValueOrDefault(gb) : null);

        var found = pos == "verb" ? verb ?? gender : gender ?? verb;
        return found == null ? null : found with { Start = StartTable(found, form, info?.Note) };
    }

    private static int StartTable(WordFormSet set, string form, string? note)
    {
        for (var i = 0; i < set.Tables.Count; i++)
            if (set.Tables[i].Has(form)) return i;
        // केलीत, नव्हती ("not, past") and झालाय ("spoken form of झाला आहे") are not in the tables, but their note points to one.
        var words = note?.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        for (var i = 0; i < set.Tables.Count; i++)
            if (words.Any(w => w.Equals(set.Tables[i].Name, StringComparison.OrdinalIgnoreCase) || set.Tables[i].Has(w))) return i;
        return 0;
    }

    private async Task LoadAsync()
    {
        if (_verbTables != null) return;
        var data = await _http.GetFromJsonAsync<WordFormData>("data/word_forms.json") ?? new();
        var tenses = (await _tenses.GetAllAsync()).ToDictionary(t => t.Infinitive);
        var tables = new Dictionary<string, WordFormSet>();

        foreach (var entry in data.Verbs) tables[entry.Infinitive] = FromEntry(entry);
        foreach (var verb in await _verbs.GetAllAsync())
        {
            if (!tables.ContainsKey(verb.Infinitive) && tenses.TryGetValue(verb.Infinitive, out var t))
                tables[verb.Infinitive] = FromTaught(verb, t);
        }

        foreach (var set in tables.Values)
            foreach (var f in set.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Forms))
                _verbByForm.TryAdd(f, set);

        foreach (var head in data.Describing) AddGender(Describing(head));
        foreach (var irregular in data.Irregular) AddGender(DescribingRows(irregular.Forms));
        foreach (var trio in data.ThreeWay) AddGender(Single(trio[0], new[] { "Male", "Female", "Neuter" }, trio));
        foreach (var pair in data.Pairs) AddGender(Single(pair[0], new[] { "Male", "Female" }, pair));

        _verbTables = tables;
    }

    private void AddGender(WordFormSet set)
    {
        foreach (var f in set.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Forms))
            _genderByForm.TryAdd(f, set);
    }

    private static WordFormSet Describing(string head)
    {
        var stem = head[..^1];
        // र takes the eyelash form here: दुसऱ्या, not दुसर्या.
        var joined = stem.EndsWith('र') ? stem[..^1] + "ऱ्या" : stem + "्या";
        return DescribingRows(new[] { head, stem + "ी", stem + "ं", stem + "े", joined });
    }

    private static WordFormSet DescribingRows(IReadOnlyList<string> f) =>
        Single(f[0], new[] { "Male", "Female", "Neuter", "Plural", "With an ending" }, f,
            $"{f[4]} is also the female plural, and what this word becomes when its noun has an ending (-त, -ला, -ने).", isChecked: false);

    private static WordFormSet Single(string head, IReadOnlyList<string> labels, IReadOnlyList<string> forms, string? note = null, bool isChecked = true)
    {
        var rows = forms.Select((f, i) => new FormRow(labels[i], new[] { new FormCell(new[] { f }, f) })).ToList();
        return new WordFormSet(head, false, new[] { new FormTable("Forms", "Male and female", rows, note, Unchecked: !isChecked) });
    }

    private static WordFormSet FromTaught(Verb verb, VerbTenses t)
    {
        var present = new FormTable("Present", "Present habitual", PersonRows(VerbForms.PresentPersons, i => verb.PresentStem + VerbForms.PresentPersons[i].Ending, verb.PresentStem + "तं"), Unchecked: false);
        var past = t.FollowsThing
            ? ThingPast(t.Past, t.Objects)
            : new FormTable("Past", "Past · follows the person", PersonRows(VerbForms.PastPersons, i => t.PastStem + VerbForms.PastPersons[i].Ending, t.PastStem + "लं"));
        return new WordFormSet(verb.Infinitive, true, new[] { present, past, FutureTable(t.Future, verb.Infinitive) });
    }

    private static WordFormSet FromEntry(VerbFormEntry e)
    {
        if (e.Kind is "mala" or "it") return Agreeing(e);

        var present = new FormTable("Present", "Present habitual",
            PersonRows(VerbForms.PresentPersons, i => e.PresentForms?[i] ?? e.Stem + VerbForms.PresentPersons[i].Ending, e.PresentIt ?? e.Stem + "तं"), e.PresentNote);

        var pastStem = e.PastStem ?? e.Stem;
        var past = e.Kind == "thing"
            ? ThingPast(e.Past ?? new[] { "ला", "ली", "ले" }.Select(x => pastStem + x).ToList(), Array.Empty<PastObject>())
            : new FormTable("Past", "Past · follows the person",
                PersonRows(VerbForms.PastPersons, i => e.PastForms?[i] ?? pastStem + VerbForms.PastPersons[i].Ending, e.PastIt ?? pastStem + "लं"));

        // Spoken both ways; -ीन is usual for verbs that take a thing (करीन) and -ेन for the rest (बसेन).
        var first = e.Kind == "thing" ? "ीन" : "ेन";
        var future = e.Future ?? new[] { first, "शील", "ेल", "ू", "ाल", "तील" }.Select(x => e.Stem + x).ToList();
        return new WordFormSet(e.Infinitive, true, new[] { present, past, FutureTable(future, e.Infinitive) });
    }

    private static List<FormRow> PersonRows(VerbPerson[] p, Func<int, string> form, string it)
    {
        FormCell Cell(int i) => new(new[] { form(i) }, $"{p[i].Subject} {form(i)}");
        FormRow Both(string label, int male, int female) => new(label, new[] { Cell(male), Cell(female) });
        FormRow One(string label, int i) => new(label, new[] { Cell(i) });
        return new()
        {
            Both("मी", 0, 1),
            Both("तू", 2, 3),
            Both("तो / ती", 4, 5),
            new("It", new[] { new FormCell(new[] { it }, it) }),
            One("आम्ही", 6),
            One("तुम्ही", 7),
            One("ते", 8)
        };
    }

    /// <summary>जाणे becomes जाणार: the everyday "will", the same for everyone.</summary>
    private static string WillForm(string infinitive) => infinitive[..^1] + "ार";

    private static FormTable FutureTable(IReadOnlyList<string> f, string infinitive)
    {
        var rows = new (string Label, string Subject, int Form)[]
        {
            ("मी", "मी", 0), ("तू", "तू", 1), ("तो / ती", "तो", 2), ("आम्ही", "आम्ही", 3), ("तुम्ही", "तुम्ही", 4), ("ते", "ते", 5)
        };
        var will = WillForm(infinitive);
        var table = rows.Select(r => new FormRow(r.Label, new[] { new FormCell(new[] { f[r.Form] }, $"{r.Subject} {f[r.Form]}") })).ToList();
        table.Add(new FormRow("Anyone", new[] { new FormCell(new[] { will }, will) }));
        return new FormTable("Future", "Future", table, $"He and she share one form. {will} is the everyday way to say will, the same for everyone.");
    }

    private static readonly string[] GenderLabels = { "Male", "Female", "Neuter" };

    private static FormTable ThingPast(IReadOnlyList<string> past, IReadOnlyList<PastObject> objects)
    {
        var rows = new List<FormRow>();
        for (var i = 0; i < 3; i++)
        {
            var thing = objects.FirstOrDefault(o => o.G == "mfn"[i].ToString());
            var forms = i == 2 ? new[] { past[2], VerbForms.SpokenNeuter(past[2]) } : new[] { past[i] };
            var spoken = thing == null ? forms[^1] : $"मी {thing.Mr} {forms[^1]}";
            rows.Add(new FormRow(thing == null ? $"{GenderLabels[i]} thing" : $"{GenderLabels[i]}: {thing.Mr}", new[] { new FormCell(forms, spoken) }));
        }
        var female = past[1][..^1] + "्या";
        rows.Add(new FormRow("Plural", new[] { new FormCell(new[] { past[2], female }, past[2]) }));
        var note = $"Follows the thing, whoever did it, so a man and a woman say the same. तू adds -स ({past[0]}स) and तुम्ही adds -त ({past[0]}त). तो, ती and ते become त्याने, तिने and त्यांनी.";
        return new FormTable("Past", "Past · follows the thing", rows, note);
    }

    /// <summary>मला आंबा मिळाला, मला पोळी मिळाली: what agrees is the thing, so there is no row for मी or for your gender.</summary>
    private static WordFormSet Agreeing(VerbFormEntry e)
    {
        var lead = e.Kind == "mala" ? "मला " : "";
        var note = e.Kind == "mala"
            ? $"Said with मला, as in मला {e.Stem}तं. The ending follows the thing, not you, so a man and a woman say the same."
            : "Mostly said of things, so the ending follows the thing.";
        FormRow Row(string label, params string[] forms) => new(label, new[] { new FormCell(forms, lead + forms[^1]) });
        var pastStem = e.PastStem ?? e.Stem;
        var present = new FormTable("Present", "Present · follows the thing", new[]
        {
            Row("Male thing", e.Stem + "तो"), Row("Female thing", e.Stem + "ते"), Row("Neuter thing", e.Stem + "तं"), Row("Plural", e.Stem + "तात")
        }, note);
        var past = new FormTable("Past", "Past · follows the thing", new[]
        {
            Row("Male thing", pastStem + "ला"), Row("Female thing", pastStem + "ली"), Row("Neuter thing", pastStem + "ले", pastStem + "लं"), Row("Plural", pastStem + "ले", pastStem + "ल्या")
        }, note);
        var future = new FormTable("Future", "Future · follows the thing", new[]
        {
            Row("One thing", e.Stem + "ेल"), Row("Several", e.Stem + "तील"), Row("Anything", WillForm(e.Infinitive))
        }, note);
        return new WordFormSet(e.Infinitive, true, new[] { present, past, future });
    }
}
