namespace BoardGameHub.Api.Models;

/// <summary>
/// Breaking News: one player is the news anchor, everyone else is a writer.
/// Writers secretly fill the blanks of the anchor's script, then the story goes live on an auto-scrolling
/// teleprompter and writers keep changing words in the lines the anchor hasn't reached yet.
/// Laughs at a writer's words score them, and enough laughs earn that writer one Breaking News interrupt.
/// Everyone votes, then the next player anchors.
/// Phases: Writing, Broadcast, Voting, Results, GameOver.
/// Timing: during the broadcast the room's RoundEndTime is when the last line finishes. Line n starts at
/// RoundEndTime minus the length of lines n onward, so every device scrolls in step from that one value,
/// and the room's pause and resume (which move RoundEndTime) pause the teleprompter too.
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
    /// <summary>Legacy icon value retained for clients that do not support script icon classes.</summary>
    public string ScriptIcon { get; set; } = string.Empty;
    /// <summary>Bootstrap Icons class for clients that support script icons, such as <c>bi-cloud-sun</c>.</summary>
    public string ScriptIconClass { get; set; } = string.Empty;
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
    /// <summary>The line the anchor is reading now (0-based), as of the server's last look at the clock.</summary>
    public int CurrentLine { get; set; }
    /// <summary>Milliseconds the teleprompter gives each word.</summary>
    public int MsPerWord { get; set; } = 450;
    /// <summary>
    /// Game time left in the broadcast, counted from the start of the lines (the lead-in is negative time).
    /// Game time runs at the clock's rate; speed changes how far the script moves in it. The room's RoundEndTime
    /// is this value measured from now, so pauses stay correct.
    /// </summary>
    public double BroadcastGameMs { get; set; }
    /// <summary>Speed windows, in game time from the start of the lines. Outside them the script moves at 1x.</summary>
    public List<SpeedSegment> SpeedSegments { get; set; } = new();
    /// <summary>The writers' shared sabotage meter, refilled over real time up to SabotageMeterMax.</summary>
    public double SabotageMeter { get; set; }
    /// <summary>When the sabotage meter was last brought up to date.</summary>
    public DateTime? SabotageMeterUpdatedAt { get; set; }
    /// <summary>Gives every line, including writers' interrupts, a stable id for edits and laughs.</summary>
    public int NextLineId { get; set; }
    /// <summary>Live word edits each writer has left this story.</summary>
    public Dictionary<string, int> EditsLeft { get; set; } = new();
    /// <summary>"lineId:playerId" for every laugh this story, so each player laughs at a line once.</summary>
    public List<string> Laughs { get; set; } = new();
    /// <summary>Laughs each writer's words got this story.</summary>
    public Dictionary<string, int> LaughsEarned { get; set; } = new();
    /// <summary>Writers whose laughs earned them a Breaking News interrupt this story.</summary>
    public List<string> BreakingEarned { get; set; } = new();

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

/// <summary>A stretch of the broadcast where the script moves at Speed times the normal rate.</summary>
public class SpeedSegment
{
    public double StartMs { get; set; }
    public double EndMs { get; set; }
    /// <summary>Above 1 is a Speed up (technical difficulties on air); below 1 is a Slow down.</summary>
    public double Speed { get; set; }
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
    public int Id { get; set; }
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
    /// <summary>False when the word attaches to the one before, like "'s" after a blank.</summary>
    public bool SpaceBefore { get; set; } = true;
    /// <summary>The writer who changed this word live, or empty.</summary>
    public string EditedBy { get; set; } = string.Empty;
    /// <summary>What the word said before its first live edit, for the replay.</summary>
    public string Original { get; set; } = string.Empty;
}

public static class BreakingNewsPhase
{
    public const string Writing = "Writing";
    public const string Broadcast = "Broadcast";
    public const string Voting = "Voting";
    public const string Results = "Results";
    public const string GameOver = "GameOver";
}
