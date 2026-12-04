namespace LearnMarathi.Models;

public class CommuteEpisode
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MarathiTitle { get; set; } = string.Empty;
    public string Topic { get; set; } = string.Empty;
    public int Level { get; set; }
    public Dictionary<string, CommuteSpeaker> Speakers { get; set; } = new();
    public List<CommuteLine> Lines { get; set; } = new();
    public List<CommuteVocab> Vocab { get; set; } = new();
    public List<CommuteQuestion> Questions { get; set; } = new();

    public string AudioUrl => $"audio/commute/{Id}.mp3";
    public string TimingUrl => $"audio/commute/{Id}.json";
    public string RecallAudioUrl => $"audio/commute/{Id}-recall.mp3";
    public string RecallTimingUrl => $"audio/commute/{Id}-recall.json";

    /// <summary>A mix track has no episode of its own; it only exists as recall audio.</summary>
    public bool IsMix => Id.StartsWith("mix-");
}

/// <summary>audio/commute/recall.json: which recall tracks were built, with their durations.</summary>
public class RecallIndex
{
    public Dictionary<string, double> Episodes { get; set; } = new();
    public List<RecallMix> Mixes { get; set; } = new();
}

public class RecallMix
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double Duration { get; set; }
}

/// <summary>One prompt of a recall track. Hint is what the audio adds after the English, often empty.</summary>
public class RecallLine : CommuteLine
{
    public string Episode { get; set; } = string.Empty;
    public string Hint { get; set; } = string.Empty;
}

public class CommuteSpeaker
{
    public string Name { get; set; } = string.Empty;
    public string Voice { get; set; } = string.Empty;
}

public class CommuteLine
{
    public string Speaker { get; set; } = string.Empty;
    public string Marathi { get; set; } = string.Empty;
    public string Roman { get; set; } = string.Empty;
    public string English { get; set; } = string.Empty;
}

public class CommuteVocab
{
    public string Marathi { get; set; } = string.Empty;
    public string Roman { get; set; } = string.Empty;
    public string English { get; set; } = string.Empty;
}

public class CommuteQuestion
{
    public string Question { get; set; } = string.Empty;
    public List<string> Options { get; set; } = new();
    public int Answer { get; set; }
}

/// <summary>Written by tools/commute/build_audio.py next to each episode's mp3.</summary>
public class CommuteTiming
{
    public double Duration { get; set; }
    public List<CommuteSegment> Segments { get; set; } = new();
    /// <summary>Recall tracks only: the prompts that segment line numbers point into.</summary>
    public List<RecallLine> Lines { get; set; } = new();
}

/// <summary>
/// Phase is cue, full, slow, english or repeat (recall tracks: cue, ask or answer); Line is -1 for spoken cues.
/// </summary>
public class CommuteSegment
{
    public double T { get; set; }
    public string Phase { get; set; } = string.Empty;
    public int Line { get; set; }
}
