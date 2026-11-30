namespace BoardGameHub.Api.Models;

/// <summary>
/// Breaking News: one player is the news anchor, everyone else is a writer.
/// Writers secretly fill the blanks of the anchor's script, and may write one surprise bulletin.
/// The anchor then reads the script live, seeing each line for the first time.
/// Writers can interrupt once with their bulletin. Everyone votes, then the next player anchors.
/// Phases: Writing, Broadcast, Voting, Results, GameOver.
/// </summary>
public class BreakingNewsState
{
    public string Phase { get; set; } = BreakingNewsPhase.Writing;
    /// <summary>Hand players in seat order. The anchor seat rotates through it.</summary>
    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, string> Names { get; set; } = new();

    /// <summary>1-based number of the story on air.</summary>
    public int StoryNumber { get; set; } = 1;
    public int TotalStories { get; set; } = 5;
    /// <summary>Seconds writers get for each story; 0 means no clock (writers press Done, or the host goes live).</summary>
    public int WritingSeconds { get; set; }

    public string AnchorConnectionId { get; set; } = string.Empty;
    public string ScriptTitle { get; set; } = string.Empty;
    public string ScriptIcon { get; set; } = string.Empty;
    /// <summary>Index of the script on air in the newsroom's list.</summary>
    public int ScriptIndex { get; set; }
    /// <summary>Lines of the script. {n} marks slot n; {anchor} is the anchor's name.</summary>
    public List<string> ScriptLines { get; set; } = new();
    public List<ScriptSlot> Slots { get; set; } = new();
    /// <summary>Which scripts have aired, so a game doesn't repeat one until it runs out.</summary>
    public List<int> UsedScripts { get; set; } = new();

    /// <summary>Everyone writing this story: the Hands seated when it started, minus the anchor.</summary>
    public List<string> Writers { get; set; } = new();
    /// <summary>Writers who pressed Done this story.</summary>
    public List<string> DoneWriters { get; set; } = new();
    /// <summary>Each writer's optional surprise bulletin for this story.</summary>
    public Dictionary<string, string> Bulletins { get; set; } = new();
    /// <summary>Writers who already interrupted the broadcast this story.</summary>
    public List<string> BulletinsPlayed { get; set; } = new();

    /// <summary>The finished script, built when the story goes live.</summary>
    public List<BroadcastLine> Broadcast { get; set; } = new();
    /// <summary>The line the anchor is reading now (0-based).</summary>
    public int CurrentLine { get; set; }

    /// <summary>Voter → the writer they picked as the best saboteur.</summary>
    public Dictionary<string, string> Votes { get; set; } = new();
    /// <summary>Writer → whether they think the anchor kept a straight face.</summary>
    public Dictionary<string, bool> StraightFace { get; set; } = new();

    /// <summary>Points from the story that just aired.</summary>
    public Dictionary<string, int> StoryPoints { get; set; } = new();
    /// <summary>Points over the whole game.</summary>
    public Dictionary<string, int> Points { get; set; } = new();
    public List<string> WinnerIds { get; set; } = new();
}

public class ScriptSlot
{
    public int Id { get; set; }
    /// <summary>What the writer is asked for, like "An animal" or "A verb ending in -ing".</summary>
    public string Type { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;
    /// <summary>True when nobody filled it in time and the newsroom's spare word went in.</summary>
    public bool IsFallback { get; set; }
}

public class BroadcastLine
{
    public List<BroadcastSegment> Segments { get; set; } = new();
    /// <summary>Set when this line is a writer's interruption.</summary>
    public string BulletinBy { get; set; } = string.Empty;
}

public class BroadcastSegment
{
    public string Text { get; set; } = string.Empty;
    /// <summary>The writer whose word this is; empty for the script's own words.</summary>
    public string AuthorId { get; set; } = string.Empty;
    public bool IsBlank { get; set; }
}

public static class BreakingNewsPhase
{
    public const string Writing = "Writing";
    public const string Broadcast = "Broadcast";
    public const string Voting = "Voting";
    public const string Results = "Results";
    public const string GameOver = "GameOver";
}
