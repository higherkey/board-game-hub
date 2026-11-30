using System.Globalization;
using System.Text;
using System.Text.Json;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

public class DeepfakeState
{
    public string Category { get; set; } = string.Empty;
    /// <summary>The secret word. Every Artist sees it; the AI only sees the category.</summary>
    public string Prompt { get; set; } = string.Empty;
    public string AiConnectionId { get; set; } = string.Empty;
    /// <summary>Who was the AI last round, so the same player is not picked twice in a row.</summary>
    public string PreviousAiId { get; set; } = string.Empty;

    /// <summary>Drawing order for this round. Only Hands who were seated when the round began.</summary>
    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, string> Names { get; set; } = new();
    public Dictionary<string, string> Colors { get; set; } = new();
    public List<DeepfakeStroke> Strokes { get; set; } = new();

    /// <summary>How many times the order goes round. Each lap is one stroke per player.</summary>
    public int TotalRounds { get; set; } = 2;
    public int Lap { get; set; }
    public int SeatIndex { get; set; }
    /// <summary>Turns taken so far (lap × players + seat), kept for clients that count turns.</summary>
    public int CurrentTurnIndex { get; set; }
    public string CurrentDrawerId { get; set; } = string.Empty;

    public DeepfakePhase Phase { get; set; } = DeepfakePhase.Drawing;

    /// <summary>Voter → the player they think is the AI.</summary>
    public Dictionary<string, string> Votes { get; set; } = new();
    /// <summary>The player with the most votes, or empty on a tie.</summary>
    public string AccusedId { get; set; } = string.Empty;
    public bool AiCaught { get; set; }
    public bool AiWon { get; set; }
    public string AiGuess { get; set; } = string.Empty;
    public DeepfakeOutcome Outcome { get; set; } = DeepfakeOutcome.None;

    /// <summary>Points this round, by player.</summary>
    public Dictionary<string, int> RoundPoints { get; set; } = new();
    public bool PointsAwarded { get; set; }
}

public class DeepfakeStroke
{
    public string OwnerId { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    /// <summary>Points as "x,y;x,y;…", each 0–1 across and down the 4:3 canvas.</summary>
    public string PathData { get; set; } = string.Empty;
}

public enum DeepfakePhase
{
    Drawing,
    Voting,
    /// <summary>The AI was caught and gets one guess at the secret word.</summary>
    Guessing,
    Results
}

public enum DeepfakeOutcome
{
    None,
    /// <summary>The vote missed the AI, or tied.</summary>
    Escaped,
    /// <summary>The AI was caught but named the secret word.</summary>
    Guessed,
    /// <summary>The AI was caught and missed the word.</summary>
    Caught,
    /// <summary>The round ended early (the AI left, or the host ended it).</summary>
    Abandoned
}

/// <summary>
/// Deepfake: everyone draws one stroke at a time on a shared picture of a secret word, except the AI,
/// who only knows the category and has to bluff. After two laps everyone votes for the AI.
/// A caught AI can still win by guessing the word. RoomService owns the state lock.
/// </summary>
public class DeepfakeGameService : BaseGameService<DeepfakeState>
{
    public const int Laps = 2;
    public const int AiPoints = 2;
    public const int ArtistPoints = 1;
    public const int MaxStrokePoints = 600;
    public const int MaxGuessLength = 60;

    /// <summary>Ten easy-to-tell-apart ink colours, one per seat.</summary>
    public static readonly string[] Palette =
    {
        "#e6194b", "#3cb44b", "#4363d8", "#f58231", "#911eb4",
        "#0aa1a1", "#f032e6", "#9a6324", "#808000", "#000075"
    };

    internal static readonly (string Category, string[] Words)[] Prompts =
    {
        ("Animals", new[] { "Giraffe", "Elephant", "Penguin", "Kangaroo", "Octopus", "Snail", "Crab", "Owl", "Snake", "Turtle" }),
        ("Food", new[] { "Pizza", "Ice Cream", "Banana", "Taco", "Hot Dog", "Pineapple", "Cupcake", "Carrot", "Pretzel", "Watermelon" }),
        ("At home", new[] { "Toaster", "Lamp", "Bathtub", "Couch", "Clock", "Umbrella", "Toothbrush", "Teapot", "Ladder", "Scissors" }),
        ("Places", new[] { "Lighthouse", "Castle", "Pyramid", "Volcano", "Island", "Igloo", "Windmill", "Bridge", "Tent", "Waterfall" }),
        ("Transport", new[] { "Bicycle", "Rocket", "Helicopter", "Sailboat", "Train", "Tractor", "Skateboard", "Hot Air Balloon", "Submarine", "Bus" }),
        ("Fantasy", new[] { "Dragon", "Unicorn", "Wizard", "Mermaid", "Ghost", "Robot", "Alien", "Fairy", "Treasure Chest", "Crown" }),
        ("Sports", new[] { "Basketball", "Bowling", "Surfing", "Golf", "Tennis", "Skiing", "Fishing", "Karate", "Archery", "Boxing" }),
        ("Music", new[] { "Guitar", "Drum", "Piano", "Trumpet", "Violin", "Microphone", "Headphones", "Harp", "Saxophone", "Xylophone" }),
        ("Nature", new[] { "Rainbow", "Cactus", "Mushroom", "Tornado", "Snowman", "Palm Tree", "Moon", "Flower", "Lightning", "Mountain" })
    };

    private readonly ILogger<DeepfakeGameService> _logger;
    private readonly Random _random;

    public DeepfakeGameService(ILogger<DeepfakeGameService> logger) : this(logger, Random.Shared) { }

    internal DeepfakeGameService(ILogger<DeepfakeGameService> logger, Random random)
    {
        _logger = logger;
        _random = random;
    }

    public override GameType GameType => GameType.Deepfake;

    public override Task StartRound(Room room, GameSettings settings)
    {
        var previous = GetState(room);
        var hands = room.Players.Where(p => !p.IsScreen).ToList();
        var state = new DeepfakeState
        {
            TotalRounds = Laps,
            PreviousAiId = previous?.AiConnectionId ?? string.Empty
        };

        // Seats keep the room's order so colours stay put between rounds; the first drawer moves on each round.
        for (var i = 0; i < hands.Count; i++)
        {
            state.Names[hands[i].ConnectionId] = hands[i].Name;
            state.Colors[hands[i].ConnectionId] = Palette[i % Palette.Length];
        }

        state.AiConnectionId = PickAi(hands, state.PreviousAiId) ?? string.Empty;
        state.PlayerOrder = DrawingOrder(hands.Select(h => h.ConnectionId).ToList(), state.AiConnectionId, room.RoundNumber);

        var (category, words) = Prompts[_random.Next(Prompts.Length)];
        state.Category = category;
        state.Prompt = words[_random.Next(words.Length)];

        foreach (var id in state.PlayerOrder) state.RoundPoints[id] = 0;
        UpdateTurn(state);
        room.GameData = state;
        room.RoundScores.Clear();
        foreach (var id in state.PlayerOrder) room.RoundScores[id] = 0;
        // Turns, not a clock, end the drawing.
        settings.TimerDurationSeconds = 0;
        _logger.LogInformation("Deepfake round {Round} started in room {Code} with {Count} artists", room.RoundNumber, room.Code, hands.Count);
        return Task.CompletedTask;
    }

    private string? PickAi(List<Player> hands, string previousAi)
    {
        if (hands.Count == 0) return null;
        var pool = hands.Where(h => h.ConnectionId != previousAi).ToList();
        if (pool.Count == 0) pool = hands;
        return pool[_random.Next(pool.Count)].ConnectionId;
    }

    /// <summary>
    /// Start one seat further round each round. The AI never draws first, so there is always a stroke to copy.
    /// </summary>
    internal static List<string> DrawingOrder(List<string> seats, string aiId, int roundNumber)
    {
        if (seats.Count == 0) return seats;
        var start = Math.Max(0, roundNumber - 1) % seats.Count;
        var order = seats.Skip(start).Concat(seats.Take(start)).ToList();
        if (order.Count > 1 && order[0] == aiId)
        {
            order.RemoveAt(0);
            order.Insert(1, aiId);
        }
        return order;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing) return Task.FromResult(false);

        var changed = Reconcile(room, state);
        if (state.Phase == DeepfakePhase.Results) return Task.FromResult(changed);

        var payload = action.Payload;
        var acted = action.Type switch
        {
            "SUBMIT_STROKE" => SubmitStroke(room, connectionId, Text(payload, "pathData")),
            "SUBMIT_VOTE" => SubmitVote(room, connectionId, Text(payload, "accusedId")),
            "SUBMIT_AI_GUESS" => SubmitAiGuess(room, connectionId, Text(payload, "guess")),
            "SKIP" => Skip(room, state, connectionId),
            _ => false
        };
        return Task.FromResult(changed || acted);
    }

    private static string Text(JsonElement? payload, string name) =>
        payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    // ---- Drawing ----

    public bool SubmitStroke(Room room, string connectionId, string pathData)
    {
        var state = GetState(room);
        if (state == null || state.Phase != DeepfakePhase.Drawing) return false;
        if (string.IsNullOrEmpty(connectionId) || state.CurrentDrawerId != connectionId) return false;

        var path = NormalizePath(pathData);
        if (path == null) return false;

        state.Strokes.Add(new DeepfakeStroke
        {
            OwnerId = connectionId,
            // The server picks the ink, so a stroke always matches its artist.
            Color = state.Colors.GetValueOrDefault(connectionId, Palette[0]),
            PathData = path
        });
        AdvanceTurn(state);
        return true;
    }

    /// <summary>Clean up a stroke: 2–600 points, each clamped to the canvas, rounded to 4 places. Null if unusable.</summary>
    internal static string? NormalizePath(string? pathData)
    {
        if (string.IsNullOrWhiteSpace(pathData)) return null;
        var pairs = pathData.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pairs.Length < 2) return null;

        var points = new List<string>(Math.Min(pairs.Length, MaxStrokePoints));
        foreach (var pair in pairs.Take(MaxStrokePoints))
        {
            var parts = pair.Split(',');
            if (parts.Length != 2) return null;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !double.IsFinite(x) || !double.IsFinite(y))
                return null;
            points.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(x, 0, 1):0.####},{Math.Clamp(y, 0, 1):0.####}"));
        }
        return string.Join(';', points);
    }

    private static void AdvanceTurn(DeepfakeState state)
    {
        state.SeatIndex++;
        if (state.SeatIndex >= state.PlayerOrder.Count)
        {
            state.SeatIndex = 0;
            state.Lap++;
        }
        UpdateTurn(state);
    }

    private static void UpdateTurn(DeepfakeState state)
    {
        var count = state.PlayerOrder.Count;
        state.CurrentTurnIndex = state.Lap * count + state.SeatIndex;
        if (state.Phase == DeepfakePhase.Drawing && (count == 0 || state.Lap >= state.TotalRounds))
        {
            state.Phase = DeepfakePhase.Voting;
            state.CurrentDrawerId = string.Empty;
            return;
        }
        state.CurrentDrawerId = state.Phase == DeepfakePhase.Drawing ? state.PlayerOrder[state.SeatIndex] : string.Empty;
    }

    // ---- Voting ----

    public bool SubmitVote(Room room, string voterId, string accusedId)
    {
        var state = GetState(room);
        if (state == null || state.Phase != DeepfakePhase.Voting) return false;
        if (!state.PlayerOrder.Contains(voterId) || !state.PlayerOrder.Contains(accusedId) || voterId == accusedId) return false;

        state.Votes[voterId] = accusedId;
        // Votes are counted once every artist has voted. Someone who dropped out holds it open until the host skips them.
        if (state.PlayerOrder.All(state.Votes.ContainsKey)) CountVotes(room, state);
        return true;
    }

    private static void CountVotes(Room room, DeepfakeState state)
    {
        var tally = state.Votes.Values.GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        var top = tally.Values.Max();
        var leaders = tally.Where(t => t.Value == top).Select(t => t.Key).ToList();
        // A tie lets the AI slip away: the group has to agree on one suspect.
        state.AccusedId = leaders.Count == 1 ? leaders[0] : string.Empty;

        if (state.AccusedId == state.AiConnectionId)
        {
            state.AiCaught = true;
            state.Phase = DeepfakePhase.Guessing;
            return;
        }
        Resolve(room, state, DeepfakeOutcome.Escaped);
    }

    // ---- The AI's last chance ----

    public bool SubmitAiGuess(Room room, string connectionId, string guess)
    {
        var state = GetState(room);
        if (state == null || state.Phase != DeepfakePhase.Guessing) return false;
        if (connectionId != state.AiConnectionId || string.IsNullOrWhiteSpace(guess)) return false;

        var trimmed = guess.Trim();
        state.AiGuess = trimmed.Length > MaxGuessLength ? trimmed[..MaxGuessLength] : trimmed;
        Resolve(room, state, GuessMatches(state.AiGuess, state.Prompt) ? DeepfakeOutcome.Guessed : DeepfakeOutcome.Caught);
        return true;
    }

    /// <summary>Forgiving match: case, spaces, punctuation, accents, a leading "a"/"an"/"the" and a plural don't count.</summary>
    internal static bool GuessMatches(string guess, string prompt)
    {
        var g = Simplify(guess);
        var p = Simplify(prompt);
        if (g.Length == 0) return false;
        return g == p || g == p + "s" || g + "s" == p || g == p + "es" || g + "es" == p;
    }

    private static string Simplify(string text)
    {
        var lower = text.Trim().ToLowerInvariant();
        foreach (var article in new[] { "the ", "an ", "a " })
        {
            if (!lower.StartsWith(article, StringComparison.Ordinal)) continue;
            lower = lower[article.Length..];
            break;
        }
        var sb = new StringBuilder(lower.Length);
        foreach (var c in lower.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    // ---- Results ----

    private static void Resolve(Room room, DeepfakeState state, DeepfakeOutcome outcome)
    {
        state.Outcome = outcome;
        state.AiWon = outcome is DeepfakeOutcome.Escaped or DeepfakeOutcome.Guessed;
        state.Phase = DeepfakePhase.Results;
        state.CurrentDrawerId = string.Empty;

        foreach (var id in state.PlayerOrder) state.RoundPoints[id] = 0;
        if (state.AiWon && state.PlayerOrder.Contains(state.AiConnectionId))
            state.RoundPoints[state.AiConnectionId] = AiPoints;
        else if (outcome == DeepfakeOutcome.Caught)
            foreach (var id in state.PlayerOrder.Where(id => id != state.AiConnectionId))
                state.RoundPoints[id] = ArtistPoints;

        if (!state.PointsAwarded)
        {
            state.PointsAwarded = true;
            foreach (var (id, points) in state.RoundPoints)
            {
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
                if (player != null) player.Score += points;
            }
        }
        SyncRoundScores(room, state);
    }

    private static void SyncRoundScores(Room room, DeepfakeState state)
    {
        room.RoundScores ??= new Dictionary<string, int>();
        foreach (var (id, points) in state.RoundPoints) room.RoundScores[id] = points;
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncRoundScores(room, state);
        return Task.CompletedTask;
    }

    /// <summary>The host ending the round early settles it with no points.</summary>
    public override Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state != null && state.Phase != DeepfakePhase.Results)
            Resolve(room, state, DeepfakeOutcome.Abandoned);
        room.State = GameState.Finished;
        return CalculateScores(room);
    }

    // ---- People coming and going ----

    /// <summary>
    /// The host or the Table can move the game past someone who has dropped out: a drawer, a missing vote or the AI's guess.
    /// </summary>
    private static bool Skip(Room room, DeepfakeState state, string connectionId)
    {
        var caller = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (caller == null || !(caller.IsHost || caller.IsScreen)) return false;

        switch (state.Phase)
        {
            case DeepfakePhase.Drawing when !IsConnected(room, state.CurrentDrawerId):
                AdvanceTurn(state);
                return true;
            case DeepfakePhase.Voting when state.Votes.Count > 0 &&
                                           state.PlayerOrder.All(id => state.Votes.ContainsKey(id) || !IsConnected(room, id)):
                CountVotes(room, state);
                return true;
            case DeepfakePhase.Guessing when !IsConnected(room, state.AiConnectionId):
                Resolve(room, state, DeepfakeOutcome.Caught);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Keep names fresh and drop players who left the room. If the AI leaves, the round is off.</summary>
    private static bool Reconcile(Room room, DeepfakeState state)
    {
        var changed = false;
        foreach (var player in room.Players.Where(p => !p.IsScreen && state.Names.ContainsKey(p.ConnectionId)))
        {
            if (state.Names[player.ConnectionId] == player.Name) continue;
            state.Names[player.ConnectionId] = player.Name;
            changed = true;
        }
        if (state.Phase == DeepfakePhase.Results) return changed;

        var present = room.Players.Where(p => !p.IsScreen).Select(p => p.ConnectionId).ToHashSet();
        var gone = state.PlayerOrder.Where(id => !present.Contains(id)).ToList();
        if (gone.Count == 0) return changed;

        if (gone.Contains(state.AiConnectionId))
        {
            state.PlayerOrder.RemoveAll(gone.Contains);
            Resolve(room, state, DeepfakeOutcome.Abandoned);
            return true;
        }

        foreach (var id in gone)
        {
            var seat = state.PlayerOrder.IndexOf(id);
            state.PlayerOrder.RemoveAt(seat);
            if (seat < state.SeatIndex) state.SeatIndex--;
            state.Votes.Remove(id);
            // A vote for someone who left no longer counts; that voter votes again.
            foreach (var voter in state.Votes.Where(v => v.Value == id).Select(v => v.Key).ToList()) state.Votes.Remove(voter);
            state.RoundPoints.Remove(id);
        }
        if (state.Phase == DeepfakePhase.Drawing && state.SeatIndex >= state.PlayerOrder.Count)
        {
            state.SeatIndex = 0;
            state.Lap++;
        }
        UpdateTurn(state);
        if (state.Phase == DeepfakePhase.Voting && state.Votes.Count > 0 && state.PlayerOrder.All(state.Votes.ContainsKey))
            CountVotes(room, state);
        return true;
    }

    private static bool IsConnected(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) &&
        room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        state.Votes.RebindKey(oldConnectionId, newConnectionId);
        state.Votes.RebindValues(oldConnectionId, newConnectionId);
        state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        state.Colors.RebindKey(oldConnectionId, newConnectionId);
        state.RoundPoints.RebindKey(oldConnectionId, newConnectionId);
        if (state.AiConnectionId == oldConnectionId) state.AiConnectionId = newConnectionId;
        if (state.PreviousAiId == oldConnectionId) state.PreviousAiId = newConnectionId;
        if (state.CurrentDrawerId == oldConnectionId) state.CurrentDrawerId = newConnectionId;
        if (state.AccusedId == oldConnectionId) state.AccusedId = newConnectionId;
        foreach (var stroke in state.Strokes)
        {
            if (stroke.OwnerId == oldConnectionId) stroke.OwnerId = newConnectionId;
        }
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}
