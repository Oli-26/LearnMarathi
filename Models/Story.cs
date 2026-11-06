namespace LearnMarathi.Models;

/// <summary>A short graded reader from wwwroot/data/stories.json; lines and questions share the Commute shapes.</summary>
public class Story
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MarathiTitle { get; set; } = string.Empty;
    public int Level { get; set; }
    public List<CommuteLine> Lines { get; set; } = new();
    public List<CommuteQuestion> Questions { get; set; } = new();
}
