using System.Text.Json.Serialization;

namespace BoardGameHub.Api.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SushiType
{
    NigiriEgg = 1,     // 1 pt
    NigiriSalmon = 2,  // 2 pts
    NigiriSquid = 3,   // 3 pts
    Wasabi = 4,        // x3 next Nigiri
    Maki1 = 5,         // 1 Maki icon
    Maki2 = 6,         // 2 Maki icons
    Maki3 = 7,         // 3 Maki icons
    Tempura = 8,       // Set x2 = 5pts
    Sashimi = 9,       // Set x3 = 10pts
    Dumpling = 10,     // 1, 3, 6, 10, 15 pts
    Pudding = 11,      // End game scoring
    Chopsticks = 12    // Swap for 2 cards
}

public class SushiCard
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public SushiType Type { get; set; }
    public int Value { get; set; } // Points or Count depending on type

    /// <summary>Played on the latest turn, so the Table can make it pop.</summary>
    public bool IsNew { get; set; }
}

/// <summary>One row of a player's round recap, like "Tempura x2: 5".</summary>
public class SushiScoreLine
{
    public string Label { get; set; } = string.Empty;
    public int Points { get; set; }
}

public class SushiPlayerState
{
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;

    public List<SushiCard> Hand { get; set; } = new();
    public List<SushiCard> Tableau { get; set; } = new();
    /// <summary>Puddings kept from earlier rounds (and this one, once it's scored). They score at the end of the game.</summary>
    public List<SushiCard> Puddings { get; set; } = new();

    public string? SelectedCardId { get; set; }
    /// <summary>The second pick on a Chopsticks turn.</summary>
    public string? SelectedCardId2 { get; set; }
    public bool IsUsingChopsticks { get; set; }
    /// <summary>True once the player has locked in this turn's pick (both picks with Chopsticks).</summary>
    public bool HasSelected { get; set; }

    public int RoundScore { get; set; }
    public int TotalScore { get; set; }
    /// <summary>How the latest scored round added up, for the recap screen.</summary>
    public List<SushiScoreLine> LastRoundLines { get; set; } = new();
    /// <summary>Pudding points at the end of the game (+6, -6 or a split).</summary>
    public int PuddingScore { get; set; }
}

public class SushiTrainState
{
    public const int TotalRounds = 3;

    public int Round { get; set; } = 1; // 1, 2, 3

    // ConnectionId -> State
    public Dictionary<string, SushiPlayerState> PlayerStates { get; set; } = new();

    /// <summary>Seats in passing order. Hands pass to the next seat ("to the left").</summary>
    public List<string> PlayerOrder { get; set; } = new();

    /// <summary>The draw pile. Each round is dealt from what's left, as with a real deck.</summary>
    public List<SushiCard> Deck { get; set; } = new();

    /// <summary>Cards dealt to each player this round.</summary>
    public int HandSize { get; set; }

    /// <summary>The round has been scored and the recap is showing; anyone at the table starts the next round.</summary>
    public bool IsRoundOver { get; set; }
    public bool IsGameOver { get; set; }

    /// <summary>Who won: most points, then most puddings. Several ids means a shared win.</summary>
    public List<string> WinnerIds { get; set; } = new();
}
