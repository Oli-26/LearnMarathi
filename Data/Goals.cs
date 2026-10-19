namespace LearnMarathi.Data;

/// <summary>One slice of a data file: every item of <paramref name="Deck"/> (words, phrases, verbs, sentences) in <paramref name="Category"/>.</summary>
public record Source(string Deck, string Category);

/// <summary>A topic the learner prepares for, then is tested on.</summary>
public record GoalDef(string Id, string Title, string Marathi, string Blurb, Source[] Sources);

public static class Goals
{
    private static Source W(string c) => new("words", c);
    private static Source P(string c) => new("phrases", c);
    private static Source V(string c) => new("verbs", c);
    private static Source S(string c) => new("sentences", c);

    public static readonly GoalDef[] All =
    {
        new("greetings", "Hello & introductions", "नमस्कार", "Say hello, introduce yourself and be polite.",
            new[] { W("Greetings"), P("Greetings"), P("Introductions") }),
        new("talk", "Conversation & questions", "संवाद", "Ask questions and keep a simple conversation going.",
            new[] { W("Question"), P("Conversation"), P("Question"), S("Question") }),
        new("out", "Food, shopping & travel", "बाहेर", "Order a meal, buy things and get around.",
            new[] { P("Food"), P("Shopping"), P("Travel") }),
        new("family", "Family & people", "कुटुंब", "Name your family and say who is who.",
            new[] { W("Family"), W("Pronouns") }),
        new("home", "Home & things", "घर", "Everyday objects and saying what something is.",
            new[] { W("Objects"), S("Being") }),
        new("numbers", "Numbers", "अंक", "Count and recognise the numbers.",
            new[] { W("Numbers") }),
        new("colours", "Colours", "रंग", "The basic colours, said and heard.",
            new[] { W("Colors") }),
        new("time", "Days & time", "वेळ", "Days of the week and talking about time.",
            new[] { W("Days"), W("Time") }),
        new("everyday", "Everyday verbs", "रोजचे", "The verbs you use every day, in short sentences.",
            new[] { V("Everyday"), S("Everyday") }),
        new("motion", "Moving, body & senses", "हालचाल", "Verbs for moving, the body, the senses and speaking.",
            new[] { V("Body"), V("Motion"), V("Senses"), V("Speech"), S("Motion"), S("Senses"), S("Speech"), W("Verbs") }),
    };

    public static GoalDef? Find(string? id) => All.FirstOrDefault(g => g.Id == id);
}
