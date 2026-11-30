using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services.Games;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Nom de Code: two teams, Red and Blue, race to find their secret agents on a 5x5 grid of words.
/// Each team's spymaster sees the key and gives a one-word clue with a number; their agents point at words
/// and then guess. Hitting a bystander or the other team's agent ends the turn, and the assassin loses the game.
/// One service runs the whole game: team setup, every turn and the end. RoomService owns the state lock.
/// </summary>
public partial class NomDeCodeService : BaseGameService<NomDeCodeState>
{
    public const string Red = "Red";
    public const string Blue = "Blue";
    public const string Neutral = "Neutral";
    public const string Assassin = "Assassin";
    public const int GridSize = 25;
    public const int StartingTeamAgents = 9;
    public const int SecondTeamAgents = 8;
    public const int Bystanders = 7;
    public const int MaxClueNumber = 9;
    public const int MaxClueLength = 24;
    public const int WinBonus = 10;

    private readonly Random _random;

    public NomDeCodeService() : this(Random.Shared) { }

    internal NomDeCodeService(Random random)
    {
        _random = random;
    }

    public override GameType GameType => GameType.NomDeCode;

    /// <summary>
    /// Start in team setup: everyone is dealt onto a team with a spymaster picked for each,
    /// so a group that's happy with the deal can press Start straight away.
    /// </summary>
    public override Task StartRound(Room room, GameSettings settings)
    {
        var state = new NomDeCodeState { Phase = NomDeCodePhase.Setup };
        foreach (var player in Hands(room))
        {
            state.PlayerOrder.Add(player.ConnectionId);
            state.Names[player.ConnectionId] = player.Name;
            player.Score = 0;
        }
        DealTeams(state);
        room.GameData = state;
        room.RoundScores.Clear();
        // Turns end on a wrong guess or End turn, never on a room clock.
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing || room.IsPaused || state.Phase == NomDeCodePhase.GameOver)
            return Task.FromResult(false);

        var changed = Reconcile(room, state);
        var acted = action.Type switch
        {
            "JOIN_TEAM" => JoinTeam(state, connectionId, ReadString(action, "team")),
            "BE_SPYMASTER" => BeSpymaster(room, state, connectionId),
            "SHUFFLE_TEAMS" => ShuffleTeams(room, state, connectionId),
            "BEGIN" => Begin(room, state, connectionId),
            "GIVE_CLUE" => GiveClue(state, connectionId, ReadString(action, "word"), ReadInt(action, "number")),
            "POINT" => Point(room, state, connectionId, ReadInt(action, "cardId")),
            "GUESS" => Guess(room, state, connectionId, ReadInt(action, "cardId")),
            "END_TURN" => EndTurn(room, state, connectionId),
            _ => false
        };
        if (acted || changed) SyncScores(room, state);
        return Task.FromResult(acted || changed);
    }

    // ---- Team setup ----

    private void DealTeams(NomDeCodeState state)
    {
        state.Teams.Clear();
        var shuffled = state.PlayerOrder.OrderBy(_ => _random.Next()).ToList();
        for (var i = 0; i < shuffled.Count; i++)
            state.Teams[shuffled[i]] = i % 2 == 0 ? Red : Blue;
        state.RedSpymasterId = shuffled.FirstOrDefault(id => state.Teams[id] == Red) ?? string.Empty;
        state.BlueSpymasterId = shuffled.FirstOrDefault(id => state.Teams[id] == Blue) ?? string.Empty;
    }

    private static bool JoinTeam(NomDeCodeState state, string connectionId, string? team)
    {
        if (state.Phase != NomDeCodePhase.Setup || team is not (Red or Blue)) return false;
        if (!state.Teams.TryGetValue(connectionId, out var current) || current == team) return false;
        if (SpymasterOf(state, current) == connectionId) SetSpymaster(state, current, string.Empty);
        state.Teams[connectionId] = team;
        // A team with nobody in charge of the key gets its first player as spymaster.
        if (string.IsNullOrEmpty(SpymasterOf(state, team))) SetSpymaster(state, team, connectionId);
        FillMissingSpymaster(state, current);
        return true;
    }

    /// <summary>
    /// In setup anyone can take the key for their team. Mid-game only when their spymaster has gone,
    /// so a dropped spymaster never stalls the game.
    /// </summary>
    private static bool BeSpymaster(Room room, NomDeCodeState state, string connectionId)
    {
        if (!state.Teams.TryGetValue(connectionId, out var team)) return false;
        var current = SpymasterOf(state, team);
        if (current == connectionId) return false;
        if (state.Phase != NomDeCodePhase.Setup && IsConnectedHand(room, current)) return false;
        SetSpymaster(state, team, connectionId);
        // Pointing is for agents.
        state.Pointers.Remove(connectionId);
        return true;
    }

    private bool ShuffleTeams(Room room, NomDeCodeState state, string connectionId)
    {
        if (state.Phase != NomDeCodePhase.Setup || !IsHost(room, connectionId)) return false;
        DealTeams(state);
        return true;
    }

    /// <summary>Why the host can't start yet, or null when both teams are ready.</summary>
    public static string? SetupProblem(NomDeCodeState state)
    {
        foreach (var team in new[] { Red, Blue })
        {
            var members = state.Teams.Where(t => t.Value == team).Select(t => t.Key).ToList();
            if (members.Count < 2) return $"{team} needs at least 2 players";
            if (!members.Contains(SpymasterOf(state, team))) return $"{team} needs a spymaster";
        }
        return null;
    }

    private bool Begin(Room room, NomDeCodeState state, string connectionId)
    {
        if (state.Phase != NomDeCodePhase.Setup || !IsHost(room, connectionId) || SetupProblem(state) != null) return false;
        state.StartingTeam = _random.Next(2) == 0 ? Red : Blue;
        state.CurrentTeam = state.StartingTeam;
        state.Grid = DealGrid(state.StartingTeam);
        state.RedTotal = state.Grid.Count(c => c.Type == Red);
        state.BlueTotal = state.Grid.Count(c => c.Type == Blue);
        state.Phase = NomDeCodePhase.ClueGiving;
        return true;
    }

    private List<NomDeCodeCard> DealGrid(string startingTeam)
    {
        var words = NomDeCodeWords.All.OrderBy(_ => _random.Next()).Take(GridSize).ToList();
        var types = Enumerable.Repeat(startingTeam, StartingTeamAgents)
            .Concat(Enumerable.Repeat(Other(startingTeam), SecondTeamAgents))
            .Concat(Enumerable.Repeat(Neutral, Bystanders))
            .Append(Assassin)
            .OrderBy(_ => _random.Next())
            .ToList();
        return words.Select((word, i) => new NomDeCodeCard { Id = i, Word = word, Type = types[i] }).ToList();
    }

    // ---- Turns ----

    private static bool GiveClue(NomDeCodeState state, string connectionId, string? word, int? number)
    {
        if (state.Phase != NomDeCodePhase.ClueGiving || SpymasterOf(state, state.CurrentTeam) != connectionId) return false;
        var clue = (word ?? string.Empty).Trim();
        if (ClueProblem(state, clue) != null || number is not (>= 1 and <= MaxClueNumber)) return false;

        state.CurrentClue = new NomDeCodeClue { Word = clue, Number = number.Value, Team = state.CurrentTeam, GiverId = connectionId };
        state.GuessesLeft = number.Value + 1;
        state.GuessesMade = 0;
        state.Pointers.Clear();
        state.Log.Add(new NomDeCodeTurn { Team = state.CurrentTeam, Clue = clue, Number = number.Value });
        state.Phase = NomDeCodePhase.Guessing;
        return true;
    }

    /// <summary>
    /// A clue is one word that isn't, and isn't part of, a word still on the board ("Fire" can't clue "Firework").
    /// Returns why a clue is not allowed, or null when it is.
    /// </summary>
    public static string? ClueProblem(NomDeCodeState state, string clue)
    {
        if (string.IsNullOrWhiteSpace(clue)) return "Type a clue";
        if (clue.Length > MaxClueLength) return "That clue is too long";
        if (!OneWord().IsMatch(clue)) return "One word only";
        var normal = Normalize(clue);
        var clash = state.Grid.FirstOrDefault(c => !c.IsRevealed &&
            (Normalize(c.Word).Contains(normal, StringComparison.Ordinal) || normal.Contains(Normalize(c.Word), StringComparison.Ordinal)));
        return clash == null ? null : $"\"{clash.Word}\" is on the board";
    }

    /// <summary>Tap a word to point at it so your team sees it; tap it again to stop pointing.</summary>
    private static bool Point(Room room, NomDeCodeState state, string connectionId, int? cardId)
    {
        if (!CanGuess(room, state, connectionId)) return false;
        if (cardId is not { } id || state.Pointers.GetValueOrDefault(connectionId, -1) == id)
            return state.Pointers.Remove(connectionId);
        var card = state.Grid.FirstOrDefault(c => c.Id == id);
        if (card == null || card.IsRevealed) return false;
        state.Pointers[connectionId] = id;
        return true;
    }

    private static bool Guess(Room room, NomDeCodeState state, string connectionId, int? cardId)
    {
        if (!CanGuess(room, state, connectionId)) return false;
        var card = state.Grid.FirstOrDefault(c => c.Id == cardId);
        if (card == null || card.IsRevealed) return false;

        var team = state.CurrentTeam;
        card.IsRevealed = true;
        card.RevealedBy = team;
        state.GuessesMade++;
        state.GuessesLeft--;
        state.LastRevealedId = card.Id;
        state.RevealCount++;
        state.Pointers.Clear();
        state.Log.LastOrDefault()?.Guesses.Add(new NomDeCodeGuess { Word = card.Word, Type = card.Type });
        UpdateFound(state);

        if (card.Type == Assassin)
        {
            Finish(room, state, Other(team), NomDeCodeWin.Assassin);
            return true;
        }
        // Finding the last agent wins, even when it's the other team's agent you found for them.
        if (state.RedFound == state.RedTotal) { Finish(room, state, Red, NomDeCodeWin.AllFound); return true; }
        if (state.BlueFound == state.BlueTotal) { Finish(room, state, Blue, NomDeCodeWin.AllFound); return true; }

        if (card.Type != team || state.GuessesLeft <= 0) PassTurn(state);
        return true;
    }

    /// <summary>A team must make at least one guess on a clue before it can stop.</summary>
    private static bool EndTurn(Room room, NomDeCodeState state, string connectionId)
    {
        if (!CanGuess(room, state, connectionId) || state.GuessesMade == 0) return false;
        PassTurn(state);
        return true;
    }

    private static void PassTurn(NomDeCodeState state)
    {
        state.CurrentTeam = Other(state.CurrentTeam);
        state.CurrentClue = null;
        state.GuessesLeft = 0;
        state.GuessesMade = 0;
        state.Pointers.Clear();
        state.Phase = NomDeCodePhase.ClueGiving;
    }

    private static void Finish(Room room, NomDeCodeState state, string winner, NomDeCodeWin reason)
    {
        state.Winner = winner;
        state.WinReason = reason;
        state.CurrentClue = null;
        state.Pointers.Clear();
        state.Phase = NomDeCodePhase.GameOver;
        // Show the whole key once the game is over. RevealedBy stays null on cards nobody guessed.
        state.Grid.ForEach(c => c.IsRevealed = true);
        room.State = GameState.Finished;
        room.ResultPhase = ResultPhase.GameOver;
        room.RoundEndTime = null;
    }

    /// <summary>
    /// Agents on the team whose turn it is guess. If a team has nobody but its spymaster left,
    /// the spymaster may guess so the game can still finish.
    /// </summary>
    private static bool CanGuess(Room room, NomDeCodeState state, string connectionId)
    {
        if (state.Phase != NomDeCodePhase.Guessing) return false;
        if (state.Teams.GetValueOrDefault(connectionId) != state.CurrentTeam) return false;
        if (SpymasterOf(state, state.CurrentTeam) != connectionId) return true;
        return !state.Teams.Any(t => t.Value == state.CurrentTeam && t.Key != connectionId && IsConnectedHand(room, t.Key));
    }

    // ---- Players coming and going ----

    /// <summary>Drop Hands that left, then seat ones that joined mid-game on the smaller team.</summary>
    private static bool Reconcile(Room room, NomDeCodeState state)
    {
        var changed = false;
        var hands = Hands(room).ToList();

        var gone = state.PlayerOrder.Where(id => hands.TrueForAll(p => p.ConnectionId != id)).ToList();
        foreach (var id in gone)
        {
            state.PlayerOrder.Remove(id);
            state.Names.Remove(id);
            state.Pointers.Remove(id);
            if (state.Teams.Remove(id, out var team) && SpymasterOf(state, team) == id)
            {
                SetSpymaster(state, team, string.Empty);
                if (state.Phase == NomDeCodePhase.Setup) FillMissingSpymaster(state, team);
            }
            changed = true;
        }

        foreach (var player in hands)
        {
            if (!state.PlayerOrder.Contains(player.ConnectionId))
            {
                state.PlayerOrder.Add(player.ConnectionId);
                var reds = state.Teams.Count(t => t.Value == Red);
                var blues = state.Teams.Count(t => t.Value == Blue);
                var team = reds <= blues ? Red : Blue;
                state.Teams[player.ConnectionId] = team;
                if (string.IsNullOrEmpty(SpymasterOf(state, team))) SetSpymaster(state, team, player.ConnectionId);
                changed = true;
            }
            if (state.Names.GetValueOrDefault(player.ConnectionId) != player.Name)
            {
                state.Names[player.ConnectionId] = player.Name;
                changed = true;
            }
        }
        return changed;
    }

    private static void FillMissingSpymaster(NomDeCodeState state, string team)
    {
        if (!string.IsNullOrEmpty(SpymasterOf(state, team))) return;
        var first = state.PlayerOrder.Find(id => state.Teams.GetValueOrDefault(id) == team);
        if (first != null) SetSpymaster(state, team, first);
    }

    // ---- Helpers ----

    private static IEnumerable<Player> Hands(Room room) => room.Players.Where(p => !p.IsScreen);

    private static bool IsHost(Room room, string connectionId) =>
        room.HostPlayerId == connectionId
        || room.HostScreenId == connectionId
        || room.Players.Exists(p => p.ConnectionId == connectionId && p.IsHost);

    private static bool IsConnectedHand(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) &&
        room.Players.Exists(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    public static string SpymasterOf(NomDeCodeState state, string team) => team switch
    {
        Red => state.RedSpymasterId,
        Blue => state.BlueSpymasterId,
        _ => string.Empty
    };

    private static void SetSpymaster(NomDeCodeState state, string team, string connectionId)
    {
        if (team == Red) state.RedSpymasterId = connectionId;
        else if (team == Blue) state.BlueSpymasterId = connectionId;
    }

    public static string Other(string team) => team == Red ? Blue : Red;

    private static void UpdateFound(NomDeCodeState state)
    {
        state.RedFound = state.Grid.Count(c => c.Type == Red && c.IsRevealed);
        state.BlueFound = state.Grid.Count(c => c.Type == Blue && c.IsRevealed);
    }

    /// <summary>Everyone scores the agents their team found, and the winning team gets a bonus so game history shows who won.</summary>
    private static void SyncScores(Room room, NomDeCodeState state)
    {
        foreach (var id in state.PlayerOrder)
        {
            var team = state.Teams.GetValueOrDefault(id);
            var score = team switch { Red => state.RedFound, Blue => state.BlueFound, _ => 0 };
            if (state.Phase == NomDeCodePhase.GameOver && team == state.Winner) score += WinBonus;
            room.RoundScores[id] = score;
            var player = room.Players.Find(p => p.ConnectionId == id);
            if (player != null) player.Score = score;
        }
    }

    private static string Normalize(string word) => new(word.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    [GeneratedRegex(@"^[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*$")]
    private static partial Regex OneWord();

    private static string? ReadString(GameAction action, string name)
    {
        if (action.Payload is not { ValueKind: JsonValueKind.Object } payload) return null;
        return payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static int? ReadInt(GameAction action, string name)
    {
        if (action.Payload is not { ValueKind: JsonValueKind.Object } payload) return null;
        if (!payload.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var s)) return s;
        return null;
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    // The board, not a timer, decides when the game is over; a host's end-game request just ends it.
    public override Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        room.State = GameState.Finished;
        return Task.CompletedTask;
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        state.Teams.RebindKey(oldConnectionId, newConnectionId);
        state.Pointers.RebindKey(oldConnectionId, newConnectionId);
        if (state.RedSpymasterId == oldConnectionId) state.RedSpymasterId = newConnectionId;
        if (state.BlueSpymasterId == oldConnectionId) state.BlueSpymasterId = newConnectionId;
        if (state.CurrentClue?.GiverId == oldConnectionId) state.CurrentClue.GiverId = newConnectionId;
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}

public class NomDeCodeState
{
    public NomDeCodePhase Phase { get; set; } = NomDeCodePhase.Setup;
    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>Connection id to "Red" or "Blue".</summary>
    public Dictionary<string, string> Teams { get; set; } = new();
    public string RedSpymasterId { get; set; } = string.Empty;
    public string BlueSpymasterId { get; set; } = string.Empty;
    public string StartingTeam { get; set; } = NomDeCodeService.Red;
    public string CurrentTeam { get; set; } = NomDeCodeService.Red;
    /// <summary>
    /// Unrevealed card types are in here too, and every device receives them; only spymaster screens show them.
    /// Per-connection filtering of hidden information is tracked in #188.
    /// </summary>
    public List<NomDeCodeCard> Grid { get; set; } = new();
    public NomDeCodeClue? CurrentClue { get; set; }
    public int GuessesLeft { get; set; }
    public int GuessesMade { get; set; }
    /// <summary>Agent connection id to the card they're pointing at, so teammates can see the suggestion.</summary>
    public Dictionary<string, int> Pointers { get; set; } = new();
    public int RedTotal { get; set; }
    public int BlueTotal { get; set; }
    public int RedFound { get; set; }
    public int BlueFound { get; set; }
    public int? LastRevealedId { get; set; }
    /// <summary>Goes up on every guess, so a screen plays its reveal only when it changes.</summary>
    public int RevealCount { get; set; }
    public List<NomDeCodeTurn> Log { get; set; } = new();
    public string? Winner { get; set; }
    public NomDeCodeWin? WinReason { get; set; }
}

public class NomDeCodeCard
{
    public int Id { get; set; }
    public string Word { get; set; } = string.Empty;
    public string Type { get; set; } = NomDeCodeService.Neutral; // Red, Blue, Neutral, Assassin
    public bool IsRevealed { get; set; }
    /// <summary>The team that guessed it; null for cards shown only because the game ended.</summary>
    public string? RevealedBy { get; set; }
}

public class NomDeCodeClue
{
    public string Word { get; set; } = string.Empty;
    public int Number { get; set; }
    public string Team { get; set; } = string.Empty;
    public string GiverId { get; set; } = string.Empty;
}

public class NomDeCodeTurn
{
    public string Team { get; set; } = string.Empty;
    public string Clue { get; set; } = string.Empty;
    public int Number { get; set; }
    public List<NomDeCodeGuess> Guesses { get; set; } = new();
}

public class NomDeCodeGuess
{
    public string Word { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public enum NomDeCodePhase
{
    Setup,
    ClueGiving,
    Guessing,
    GameOver
}

public enum NomDeCodeWin
{
    AllFound,
    Assassin
}
