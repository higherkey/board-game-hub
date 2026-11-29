namespace BoardGameHub.Api.Models;

/// <summary>
/// Cauldron Chaos: a co-op shouting game. Every Hand shows its own panel of controls, each Hand is given an
/// order for a control on someone else's panel, and the team calls the orders out before they fizzle.
/// Each player says whether they read; players who don't get picture controls and picture orders only.
/// </summary>
public class CauldronChaosState
{
    public CauldronPhase Phase { get; set; } = CauldronPhase.Setup;
    public CauldronPreset Preset { get; set; } = CauldronPreset.Mixed;
    public int Level { get; set; }
    /// <summary>Orders finished this level; the level is brewed at <see cref="Target"/>.</summary>
    public int Progress { get; set; }
    public int Target { get; set; }
    /// <summary>Drops by one for every missed order. Only the Everyone reads preset can boil over at zero.</summary>
    public int Stability { get; set; } = CauldronRules.MaxStability;
    public int MaxStability { get; set; } = CauldronRules.MaxStability;
    public int Completed { get; set; }
    public int Missed { get; set; }
    public int LevelsCleared { get; set; }
    /// <summary>True when the game ended because the cauldron boiled over, false for a finished celebration.</summary>
    public bool BoiledOver { get; set; }
    /// <summary>When the short level-up break ends and the next level's panels are dealt.</summary>
    public DateTime? LevelUpUntil { get; set; }
    /// <summary>Goes up with every order and control so ids stay unique across levels.</summary>
    public int NextId { get; set; } = 1;
    public List<CauldronSeat> Seats { get; set; } = [];
}

/// <summary>One Hand player: whether they read, their panel and the order they have to call out.</summary>
public class CauldronSeat
{
    public string PlayerId { get; set; } = string.Empty;
    public bool ReadsText { get; set; } = true;
    /// <summary>True once the player picked reading or pictures on their own phone.</summary>
    public bool HasChosen { get; set; }
    public List<CauldronControl> Controls { get; set; } = [];
    public CauldronOrder? Order { get; set; }
}

public class CauldronControl
{
    public string Id { get; set; } = string.Empty;
    public CauldronControlKind Kind { get; set; }
    /// <summary>Spoken name for readers, like "Sleepy Kettle". Picture controls use the picture's word.</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>Picture controls only.</summary>
    public string Emoji { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    /// <summary>Switch: 0 off, 1 on. Dial: 0 to <see cref="CauldronRules.DialMax"/>. Buttons keep 0.</summary>
    public int Value { get; set; }
}

public class CauldronOrder
{
    public string Id { get; set; } = string.Empty;
    public string ControlId { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public CauldronControlKind Kind { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Emoji { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    /// <summary>Switch or dial setting the order asks for; ignored for buttons and pictures.</summary>
    public int TargetValue { get; set; }
    /// <summary>True when the order goes to, or comes from, a picture player, so it gets the longer timer.</summary>
    public bool IsPictureOrder { get; set; }
    public int Seconds { get; set; }
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public enum CauldronPhase { Setup, Brewing, LevelUp, GameOver }

/// <summary>Mixed lets every player choose; the other two set everyone at once.</summary>
public enum CauldronPreset { Mixed, Readers, Pictures }

public enum CauldronControlKind { Button, Switch, Dial, Picture }

public static class CauldronRules
{
    public const int MinPlayers = 2;
    public const int MaxPlayers = 12;
    public const int MaxStability = 10;
    public const int DialMax = 3;
    /// <summary>How many pictures each picture player should have to call for on readers' panels in a mixed game.</summary>
    public const int PictureTargetsPerPicturePlayer = 3;
    /// <summary>Mixed and Everyone pictures games end with a celebration after this many levels.</summary>
    public const int FriendlyLevels = 3;
    public const int LevelUpSeconds = 4;

    public static int ReaderSeconds(int level) => Math.Max(6, 13 - 2 * level);
    public static int PictureSeconds(int level) => Math.Max(14, 26 - 3 * level);
    public static int LevelTarget(int hands) => Math.Max(6, hands * 3);

    /// <summary>Small groups get bigger panels so everyone has more to do; big groups get smaller ones.</summary>
    public static int ReaderControls(int hands) => hands switch { <= 2 => 7, <= 4 => 6, <= 6 => 5, _ => 4 };

    public static int PictureControls(int hands) => hands switch { <= 2 => 6, <= 4 => 5, <= 6 => 4, _ => 3 };

    /// <summary>
    /// Picture tiles on each reader's panel in a mixed game: enough that every picture player has a few to call for,
    /// at least one, and never more than half the reader's panel.
    /// </summary>
    public static int ReaderPictureTiles(int hands, int readers, int picturePlayers)
    {
        if (readers == 0 || picturePlayers == 0) return 0;
        var wanted = (PictureTargetsPerPicturePlayer * picturePlayers + readers - 1) / readers;
        return Math.Clamp(wanted, 1, ReaderControls(hands) / 2);
    }
}
