namespace BoardGameHub.Api.Models;

/// <summary>
/// Picture Bingo: the Table calls pictures, every Hand marks its own 4×4 card.
/// Times are server UTC. Nothing here is nullable on purpose: merge patches cannot clear a value to null.
/// </summary>
public class PictureBingoState
{
    /// <summary>"Calling", "RoundOver" or "GameOver".</summary>
    public string Phase { get; set; } = "Calling";
    public int Round { get; set; } = 1;
    public int TotalRounds { get; set; } = 3;
    /// <summary>The winning shape this round: "Line", "Corners" or "BigX".</summary>
    public string Shape { get; set; } = "Line";

    /// <summary>Picture ids called this round, oldest first.</summary>
    public List<string> Calls { get; set; } = new();
    /// <summary>Goes up by one on every call. Clients name it when they ask for the next call, so duplicates are ignored.</summary>
    public int CallNumber { get; set; }
    public string CurrentCall { get; set; } = string.Empty;
    public bool CurrentCallGolden { get; set; }
    public DateTime CalledAt { get; set; }
    public DateTime NextCallAt { get; set; }
    /// <summary>The call number of the last golden call, so golden calls stay a treat.</summary>
    public int LastGoldenCallNumber { get; set; }

    /// <summary>After a bingo, other cards that finish on the same call until this time win too.</summary>
    public DateTime TieGraceUntil { get; set; }
    public DateTime NextRoundAt { get; set; }

    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, PictureBingoCard> Cards { get; set; } = new();
    public List<string> RoundWinnerIds { get; set; } = new();
    public List<string> WinnerIds { get; set; } = new();
    public string LastEvent { get; set; } = string.Empty;
}

public class PictureBingoCard
{
    public string PlayerName { get; set; } = string.Empty;
    /// <summary>A little one sharing this phone. Empty when the card is played alone.</summary>
    public string BuddyName { get; set; } = string.Empty;
    /// <summary>16 picture ids, row by row.</summary>
    public List<string> Pictures { get; set; } = new();
    public List<bool> Marked { get; set; } = new();
    public int Stars { get; set; }
    public int Bingos { get; set; }
    public int Score { get; set; }
    /// <summary>Marks earned from golden calls: each one marks any square.</summary>
    public int WildMarks { get; set; }
    /// <summary>A tap on a picture that has not been called locks the card until this time.</summary>
    public DateTime OopsUntil { get; set; }
}
