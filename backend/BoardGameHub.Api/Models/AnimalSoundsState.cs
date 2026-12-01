namespace BoardGameHub.Api.Models;

/// <summary>Animal Sounds: one noisemaker performs a hidden animal, everyone else taps the matching picture.</summary>
public class AnimalSoundsState
{
    /// <summary>Performing, Reveal or GameOver.</summary>
    public string Phase { get; set; } = AnimalSoundsPhase.Performing;
    public List<string> TurnOrder { get; set; } = new();
    /// <summary>Zero-based turn number within the whole game.</summary>
    public int TurnIndex { get; set; }
    public int TotalTurns { get; set; }
    public string NoisemakerId { get; set; } = string.Empty;
    public AnimalCard? Animal { get; set; }
    /// <summary>A silly way the noisemaker has to perform this turn, if any.</summary>
    public AnimalTwist? Twist { get; set; }
    /// <summary>The noisemaker may swap an animal they don't know once per turn, before anyone taps.</summary>
    public bool SwapUsed { get; set; }

    /// <summary>"Little" (4 big easy pictures) or "Big" (9 look-alikes), per player. Missing means Big.</summary>
    public Dictionary<string, string> Levels { get; set; } = new();
    /// <summary>The pictures each guesser chooses from this turn.</summary>
    public Dictionary<string, List<AnimalCard>> Options { get; set; } = new();
    /// <summary>Animal id each guesser tapped this turn.</summary>
    public Dictionary<string, string> Guesses { get; set; } = new();

    /// <summary>Guessers who got this turn right, shown at the reveal.</summary>
    public List<string> LastCorrect { get; set; } = new();
    /// <summary>Points each player earned this turn, shown at the reveal.</summary>
    public Dictionary<string, int> LastPoints { get; set; } = new();

    /// <summary>Shared co-op meter: one animal joins the barn for every right guess.</summary>
    public int BarnCount { get; set; }
    public int BarnGoal { get; set; }
    public bool BarnFull => BarnGoal > 0 && BarnCount >= BarnGoal;
    /// <summary>The emoji of every animal that has joined the barn, oldest first.</summary>
    public List<string> Barn { get; set; } = new();
}

public static class AnimalSoundsPhase
{
    public const string Performing = "Performing";
    public const string Reveal = "Reveal";
    public const string GameOver = "GameOver";
}

public static class AnimalSoundsLevel
{
    public const string Little = "Little";
    public const string Big = "Big";
}

public class AnimalCard
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Emoji { get; set; } = string.Empty;
}

public class AnimalTwist
{
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Emoji { get; set; } = string.Empty;
}
