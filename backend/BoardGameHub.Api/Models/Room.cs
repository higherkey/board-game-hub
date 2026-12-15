namespace BoardGameHub.Api.Models;

using BoardGameHub.Api.Services;
using System.Collections.Concurrent;

public class Player
{
    public string ConnectionId { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public int Score { get; set; }
    public bool IsHost { get; set; }
    public bool IsConnected { get; set; } = true;
    /// <summary>When this player last dropped off (UTC); null while connected.</summary>
    public DateTime? DisconnectedAt { get; set; }
    public bool IsReady { get; set; } = false;
    public bool IsScreen { get; set; } = false;
    
    // Optional Auth Info. Kept server-side only; clients receive IsRegistered instead.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? UserId { get; set; }

    public bool IsRegistered => !string.IsNullOrEmpty(UserId) && !UserId.StartsWith("guest:", StringComparison.Ordinal);
    public string? AvatarUrl { get; set; }
}


public class Room
{
    public string Code { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly SemaphoreSlim StateLock = new(1, 1);
    public List<Player> Players { get; set; } = new();
    public GameState State { get; set; } = GameState.Lobby;
    public ResultPhase? ResultPhase { get; set; }
    public GameSettings Settings { get; set; } = new();

    public GameType GameType { get; set; } = GameType.None; 
    public bool IsPublic { get; set; } = false;

    // Persistence & Concurrency
    public long Revision { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(4);

    // Server-only logical match identity and immutable history work queue. The state
    // serializer maps these explicitly; ordinary wire and undo JSON must not expose them.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? CurrentGameId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime? GameStartedAt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LastCapturedGameId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public List<GameCompletionSnapshot> PendingGameCompletions { get; } = new();

    public string? HostScreenId { get; set; }
    public string? HostPlayerId { get; set; }
    public string? CreatorConnectionId { get; set; } // The original creator
    public bool IsHostOverride { get; set; } = false; // Host forced room readiness

    /// <summary>
    /// A new game may start only when every non-screen player is ready, or the host forced room readiness (#66).
    /// </summary>
    public bool CanStartNewGame()
    {
        if (IsHostOverride) return true;
        var players = Players.Where(p => !p.IsScreen).ToList();
        return players.Count > 0 && players.All(p => p.IsReady);
    }

    // Generic Game State
    public object? GameData { get; set; }

    internal Room CopyForClient(object? gameData)
    {
        var copy = (Room)MemberwiseClone();
        copy.GameData = gameData;
        return copy;
    }

    public int RoundNumber { get; set; } = 0;
    
    // Voting
    // PlayerId -> Voted GameType
    public Dictionary<string, GameType> NextGameVotes { get; set; } = new();

    // Timer State
    /// <summary>When play starts this round (UTC). Later than the round's creation when the game has a lead-in countdown.</summary>
    public DateTime? RoundStartTime { get; set; }
    public DateTime? RoundEndTime { get; set; }
    public bool IsPaused { get; set; }
    public TimeSpan? TimeRemainingWhenPaused { get; set; }

    // Scoring & Answers
    // PlayerId -> List of Answers (index matches Categories)
    public Dictionary<string, List<string>> PlayerAnswers { get; set; } = new();
    
    // PlayerId -> Round Score
    public Dictionary<string, int> RoundScores { get; set; } = new();

    // Undo System
    // Ten latest JSON snapshots to revert to, newest first.
    [System.Text.Json.Serialization.JsonIgnore]
    public UndoHistory StateHistory { get; } = new();
    public UndoSettings UndoSettings { get; set; } = new();
    
    public UndoVote? CurrentVote { get; set; }

    // Optimization: Track which top-level properties are dirty
    [System.Text.Json.Serialization.JsonIgnore]
    public ConcurrentDictionary<string, byte> DirtyMembers { get; } = new();
}

public class UndoSettings
{
    public bool AllowVoting { get; set; } = true;    // If true, players can request undo -> vote
    public bool HostOnly { get; set; } = false;      // If true, only host can undo (no vote needed)
}

public class UndoVote
{
    public string InitiatorId { get; set; } = string.Empty;
    public string InitiatorName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    // PlayerId -> Bool (True=Yes, False=No)
    public Dictionary<string, bool> Votes { get; set; } = new();
}

public class GameSettings
{
    public int TotalRounds { get; set; } = 5;
    public int TimerDurationSeconds { get; set; } = 180;
    public int BoardSize { get; set; } = 4;
    public ScatterbrainData.LetterMode LetterMode { get; set; } = ScatterbrainData.LetterMode.Normal;
    public int? ListId { get; set; } // Null = Random
    public List<string> CustomCategories { get; set; } = new(); // If populated, use this
    public bool IsGenerative { get; set; } = false;
    public string GenerativeSeed { get; set; } = string.Empty;

    /// <summary>Clover-Minded: each Hand may rotate exactly one placed card per resolution round (default true).</summary>
    public bool CloverAllowPerPlayerSingleCardRotation { get; set; } = true;

    /// <summary>One &amp; Only: clue givers draw their clue (default true). Off means they type one word.</summary>
    public bool OneAndOnlyDrawClues { get; set; } = true;

    /// <summary>Round/card count a game starts with when picked, where the shared default doesn't fit; null keeps the current value.</summary>
    public static int? DefaultTotalRoundsFor(GameType gameType) => gameType switch
    {
        GameType.OneAndOnly => 12,
        _ => null
    };

    public const int MinTotalRounds = 1;
    public const int MaxTotalRounds = 20;
    public const int MinTimerDurationSeconds = 0;
    public const int MaxTimerDurationSeconds = 3600;
    public const int MinBoardSize = 4;
    public const int MaxBoardSize = 6;
    public const int MaxCustomCategories = 20;
    public const int MaxCategoryLength = 100;
    public const int MaxSeedLength = 100;

    /// <summary>Bounds host-supplied values in place so they are safe to store and act on.</summary>
    public void Clamp()
    {
        TotalRounds = Math.Clamp(TotalRounds, MinTotalRounds, MaxTotalRounds);
        TimerDurationSeconds = Math.Clamp(TimerDurationSeconds, MinTimerDurationSeconds, MaxTimerDurationSeconds);
        BoardSize = Math.Clamp(BoardSize, MinBoardSize, MaxBoardSize);

        CustomCategories = (CustomCategories ?? new List<string>())
            .Where(c => c != null)
            .Take(MaxCustomCategories)
            .Select(c => c.Trim())
            .Select(c => c.Length > MaxCategoryLength ? c[..MaxCategoryLength] : c)
            .Where(c => c.Length > 0)
            .ToList();

        var seed = GenerativeSeed ?? string.Empty;
        GenerativeSeed = seed.Length > MaxSeedLength ? seed[..MaxSeedLength] : seed;

        if (!Enum.IsDefined(LetterMode))
            LetterMode = ScatterbrainData.LetterMode.Normal;
    }
}

public enum GameState
{
    Lobby,
    Playing,
    Finished
}

public enum ResultPhase
{
    RoundResults,
    GameOver
}

public enum GameType
{
    None = 0,
    Scatterbrain = 1,
    Babble = 2,
    OneAndOnly = 3,
    BreakingNews = 4,
    Deepfake = 5,
    Poppycock = 6,
    Pictophone = 7,
    UniversalTranslator = 8,
    Symbology = 9,
    Wisecrack = 10,
    SushiTrain = 11,
    GreatMinds = 12,
    NomDeCode = 13,
    Warships = 14,
    FourInARow = 15,
    CloverMinded = 16,
    Farkle = 17,
    Yacht = 18,
    HotPotato = 19,
    PictureBingo = 20,
    AnimalSounds = 21,
    CauldronChaos = 22
}
