using System.Text.Json.Serialization;
using BoardGameHub.Api.Services.Games;

namespace BoardGameHub.Api.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FarklePhase
{
    Rolling,    // Dice are rolling (animation state)
    Picking,    // Waiting for player to select scoring dice
    Farkled,    // No scoring dice, turn ending automatically
    Banked,     // Player decided to bank, turn ending
    GameOver    // Someone reached 10,000 and the final round is over
}

public class FarkleDie
{
    public int Value { get; set; }
    public bool IsHeld { get; set; }      // Dice that were scoring in PREVIOUS rolls of this turn
    public bool IsScoring { get; set; }   // Dice that are scoring in the CURRENT roll
    public bool IsReserved { get; set; }  // Player has selected these to keep
}

public class FarklePlayerState
{
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public int TotalScore { get; set; }
    public int LastTurnScore { get; set; }
    public bool IsFinalTurn { get; set; } // Set when a player reaches 10,000
}

public class FarkleState
{
    public string RoomCode { get; set; } = string.Empty;
    public string ActivePlayerId { get; set; } = string.Empty;
    public int CurrentTurnScore { get; set; }
    public List<FarkleDie> Dice { get; set; } = new();
    public FarklePhase Phase { get; set; } = FarklePhase.Picking;
    /// <summary>Goes up by one on every server roll. Screens animate a throw only when it changes, so a refresh never replays one.</summary>
    public int RollId { get; set; }

    // ConnectionId -> PlayerState
    public Dictionary<string, FarklePlayerState> PlayerStates { get; set; } = new();

    public string? WinningPlayerId { get; set; }

    public int? BankableScore => FarkleService.GetBankableScore(this);
    /// <summary>What banking now would score, even when it is not allowed yet.</summary>
    public int? PendingTurnScore => FarkleService.GetPendingTurnScore(this);
    /// <summary>One of <see cref="FarkleBankBlockedReason"/>, or null when the active player may bank.</summary>
    public string? BankBlockedReason => FarkleService.GetBankBlockedReason(this);
    public int OpeningThreshold => FarkleService.OpeningThreshold;
}

/// <summary>Why Bank is unavailable. Sent as plain strings so the Hand can explain it.</summary>
public static class FarkleBankBlockedReason
{
    /// <summary>A kept die does not score.</summary>
    public const string NonScoringDice = "NonScoringDice";
    /// <summary>Nothing scored this turn yet.</summary>
    public const string NothingToBank = "NothingToBank";
    /// <summary>A first bank under the opening threshold.</summary>
    public const string OpeningThreshold = "OpeningThreshold";
}
