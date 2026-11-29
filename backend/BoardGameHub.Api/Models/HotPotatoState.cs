using System.Text.Json.Serialization;

namespace BoardGameHub.Api.Models;

/// <summary>
/// Hot Potato: a ticking potato jumps between phones and pops at a secret time.
/// Phases: Ready (short breath before a potato), Passing, Popped (splat on screen), GameOver.
/// </summary>
public class HotPotatoState
{
    public string Phase { get; set; } = HotPotatoPhase.Ready;
    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>Stars: everyone who is not holding the potato when it pops gets one.</summary>
    public Dictionary<string, int> Stars { get; set; } = new();
    /// <summary>How many times the potato popped on each player. Nobody is ever out.</summary>
    public Dictionary<string, int> Splats { get; set; } = new();

    public string HolderId { get; set; } = string.Empty;
    /// <summary>Who tossed it last, so screens can fly the potato from one player to the next.</summary>
    public string PreviousHolderId { get; set; } = string.Empty;
    /// <summary>Goes up on every toss. Screens animate a toss only when it changes, so a refresh never replays one.</summary>
    public int TossId { get; set; }

    /// <summary>1-based number of the potato in play.</summary>
    public int PotatoNumber { get; set; } = 1;
    public int TotalPotatoes { get; set; } = 5;

    /// <summary>0 cool to 3 about to pop. Coarse on purpose: screens speed up the wobble without showing the fuse.</summary>
    public int Heat { get; set; }
    /// <summary>When the Ready or Popped pause ends and the next potato starts (UTC).</summary>
    public DateTime? NextPotatoAt { get; set; }
    /// <summary>Who the last potato popped on.</summary>
    public string PoppedOnId { get; set; } = string.Empty;
    public List<string> WinnerIds { get; set; } = new();

    // Server-only timing. Not sent to screens, so nobody can read the fuse.
    // A restored room (undo, restart) has none, and the next tick lights a fresh fuse.
    [JsonIgnore] public DateTime? FuseLitAt { get; set; }
    [JsonIgnore] public DateTime? FuseEndsAt { get; set; }
    [JsonIgnore] public DateTime? HeldSince { get; set; }
    [JsonIgnore] public DateTime? PausedAt { get; set; }
}

public static class HotPotatoPhase
{
    public const string Ready = "Ready";
    public const string Passing = "Passing";
    public const string Popped = "Popped";
    public const string GameOver = "GameOver";
}
