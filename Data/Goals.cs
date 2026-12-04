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
        new("eating", "Food & drink", "जेवण", "Name what is on the table and say what you like.",
            new[] { W("Food"), P("Eating"), S("Eating") }),
        new("places", "Places & directions", "रस्ता", "Find your way and say where things are.",
            new[] { W("Places"), P("Directions"), S("Directions") }),
        new("body", "Body & health", "आरोग्य", "Say what hurts and ask for help.",
            new[] { W("Body"), P("Health"), S("Health") }),
        new("feelings", "Feelings & describing", "भावना", "Say how you feel and what things are like.",
            new[] { W("Feelings"), P("Feelings"), S("Feelings") }),
        new("shopping", "Shopping & money", "खरेदी", "Ask the price, bargain and pay.",
            new[] { W("Shopping"), P("Bargaining"), S("Shopping") }),
        new("weather", "Weather & clothes", "हवामान", "Talk about the day outside and what to wear.",
            new[] { W("Weather"), P("Weather"), S("Weather") }),
        new("work", "Work & the week", "काम", "Talk about work, study and when things happen.",
            new[] { W("Work"), P("Work"), S("Work") }),
        new("tenses", "Past & future", "काळ", "Say what happened and what will happen.",
            new[] { S("Tenses") }),
        new("motion", "Moving, body & senses", "हालचाल", "Verbs for moving, the body, the senses and speaking.",
            new[] { V("Body"), V("Motion"), V("Senses"), V("Speech"), S("Motion"), S("Senses"), S("Speech"), W("Verbs") }),
        new("wants", "Want, can, have to", "इच्छा", "Say what you want, what you can do and what you must do.",
            new[] { P("Wants"), S("Wanting"), S("Can"), S("Must") }),
        new("asking", "Asking & saying no", "प्रश्न आणि नकार", "Ask everyday questions and say what is not so.",
            new[] { S("Asking"), S("Negation") }),
        new("house", "Around the house", "घरात", "Rooms, things at home and what you do with them.",
            new[] { W("House"), V("Home"), P("House"), S("House") }),
        new("animals", "Animals", "प्राणी", "Animals and birds, and what they get up to.",
            new[] { W("Animals"), S("Animals") }),
        new("journey", "Journeys", "प्रवास", "Tickets, buses and trains, setting off and arriving.",
            new[] { W("Journey"), V("Journey"), P("Journey"), S("Journey") }),
        new("position", "Little words after nouns", "शब्दयोगी अव्यये", "On, under, with, without, for: the endings that go on a noun.",
            new[] { W("Position"), S("Position") }),
        new("linking", "Linking words", "जोडशब्द", "And, but, because, if: join two thoughts together.",
            new[] { W("Linking"), S("Linking") }),
        new("people", "People & describing", "माणसे", "Say who people are and what things are like.",
            new[] { W("People"), W("Describing"), S("Describing") }),
        new("plans", "Yesterday & tomorrow", "काल आणि उद्या", "Say what you did, what you will do and how often.",
            new[] { V("Dealing"), V("Life"), W("Often"), P("Plans"), S("Plans") }),
    };

    public static GoalDef? Find(string? id) => All.FirstOrDefault(g => g.Id == id);
}
