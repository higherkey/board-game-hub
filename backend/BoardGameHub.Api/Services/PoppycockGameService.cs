using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Poppycock: a bluffing game about obscure words, odd laws, strange films, acronyms and unlikely people.
/// Each round one Hand is the Dasher, who sees the real answer. Everyone else writes a fake that sounds real.
/// The server shuffles the real answer in with the fakes, everyone votes for the one they believe, and
/// points go to anyone who finds the truth and to every bluffer whose fake fools someone.
/// Screens never play. The room's Rounds setting decides how many rounds a game lasts. RoomService owns the state lock.
/// </summary>
public class PoppycockGameService : BaseGameService<PoppycockState>
{
    public const string RealId = "REAL";
    public const int MinBluffLength = 2;
    public const int MaxBluffLength = 160;

    public const int PointsForFindingTheTruth = 2;
    public const int PointsPerPlayerFooled = 1;
    public const int PointsForSpotOn = 3;
    public const int PointsForStumpingEveryone = 3;

    private readonly ILogger<PoppycockGameService> _logger;
    private readonly Random _random;

    public override GameType GameType => GameType.Poppycock;

    public PoppycockGameService(ILogger<PoppycockGameService>? logger = null) : this(logger, Random.Shared) { }

    internal PoppycockGameService(ILogger<PoppycockGameService>? logger, Random random)
    {
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<PoppycockGameService>.Instance;
        _random = random;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        var hands = Hands(room);
        var previous = room.RoundNumber > 1 ? GetState(room) : null;

        // The Dasher moves one seat along each round, so everyone gets a turn with the answer.
        var seat = Math.Max(0, room.RoundNumber - 1);
        var dasher = hands.Count > 0 ? hands[seat % hands.Count] : null;

        var used = previous?.UsedWords.ToList() ?? new List<string>();
        var prompt = PickPrompt(used);
        used.Add(prompt.Word);

        room.GameData = new PoppycockState
        {
            Phase = PoppycockPhase.Faking,
            DasherId = dasher?.ConnectionId,
            Category = prompt.Kind,
            CurrentPrompt = prompt,
            UsedWords = used
        };
        // Poppycock has no clock: the Dasher calls the vote when the fakes are in.
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override async Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing) return false;

        string? Read(string name) =>
            action.Payload is { } payload && payload.ValueKind == System.Text.Json.JsonValueKind.Object
            && payload.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
                ? value.GetString()
                : null;

        return action.Type switch
        {
            "SUBMIT_DEFINITION" => SubmitDefinition(room, connectionId, Read("definition") ?? string.Empty),
            "MARK_SPOT_ON" => MarkSpotOn(room, connectionId, Read("playerId") ?? string.Empty, true),
            "UNMARK_SPOT_ON" => MarkSpotOn(room, connectionId, Read("playerId") ?? string.Empty, false),
            "START_VOTING" => await StartVoting(room, connectionId),
            "SUBMIT_VOTE" => await SubmitVote(room, connectionId, Read("votedId") ?? string.Empty),
            "REVEAL" => await Reveal(room, connectionId),
            _ => false
        };
    }

    /// <summary>A Hand writes, or rewrites, their fake. One that matches the real answer counts as spot on.</summary>
    public bool SubmitDefinition(Room room, string playerId, string definition)
    {
        var state = GetState(room);
        if (state == null || state.Phase != PoppycockPhase.Faking) return false;
        if (!IsHand(room, playerId) || playerId == state.DasherId) return false;

        var text = Tidy(definition);
        if (text.Length < MinBluffLength) return false;
        if (text.Length > MaxBluffLength) text = text[..MaxBluffLength].TrimEnd();

        state.PlayerSubmissions[playerId] = text;
        state.CorrectSubmissions.Remove(playerId);
        if (Normalize(text) == Normalize(state.CurrentPrompt.RealDefinition))
            state.CorrectSubmissions.Add(playerId);
        return true;
    }

    /// <summary>The Dasher (or the host, if the Dasher has gone) decides a fake is close enough to the truth.</summary>
    public bool MarkSpotOn(Room room, string callerId, string playerId, bool spotOn)
    {
        var state = GetState(room);
        if (state == null || state.Phase != PoppycockPhase.Faking) return false;
        if (!CanRun(room, state, callerId) || !state.PlayerSubmissions.ContainsKey(playerId)) return false;

        if (spotOn)
        {
            if (state.CorrectSubmissions.Contains(playerId)) return false;
            state.CorrectSubmissions.Add(playerId);
            return true;
        }
        return state.CorrectSubmissions.Remove(playerId);
    }

    /// <summary>Shuffles the real answer in with the fakes and opens the vote. Anyone still writing sits this one out.</summary>
    public async Task<bool> StartVoting(Room room, string callerId)
    {
        var state = GetState(room);
        if (state == null || state.Phase != PoppycockPhase.Faking) return false;
        if (!CanRun(room, state, callerId)) return false;
        if (state.PlayerSubmissions.Count == 0) return false;

        // Matching fakes become one choice, and every author shares the credit for it.
        var options = new List<PoppycockOption>
        {
            new() { Id = RealId, Text = state.CurrentPrompt.RealDefinition }
        };
        foreach (var (authorId, text) in state.PlayerSubmissions.Where(s => !state.CorrectSubmissions.Contains(s.Key)))
        {
            var twin = options.FirstOrDefault(o => o.Id != RealId && Normalize(o.Text) == Normalize(text));
            if (twin != null) twin.AuthorIds.Add(authorId);
            else options.Add(new PoppycockOption { Id = authorId, Text = text, AuthorIds = { authorId } });
        }
        for (var i = options.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (options[i], options[j]) = (options[j], options[i]);
        }

        state.Options = options;
        state.VoterIds = Hands(room)
            .Where(p => p.ConnectionId != state.DasherId && !state.CorrectSubmissions.Contains(p.ConnectionId))
            .Select(p => p.ConnectionId)
            .ToList();
        state.Votes.Clear();
        state.Phase = PoppycockPhase.Voting;

        // Everyone was spot on, or nobody is left to vote: go straight to the answer.
        if (state.VoterIds.Count == 0) await Finish(room, state);
        return true;
    }

    public async Task<bool> SubmitVote(Room room, string playerId, string votedId)
    {
        var state = GetState(room);
        if (state == null || state.Phase != PoppycockPhase.Voting) return false;
        if (!state.VoterIds.Contains(playerId)) return false;

        var option = state.Options.FirstOrDefault(o => o.Id == votedId);
        if (option == null || option.AuthorIds.Contains(playerId)) return false;

        state.Votes[playerId] = votedId;

        var stillVoting = state.VoterIds.Where(id => IsConnectedHand(room, id)).ToList();
        if (stillVoting.All(state.Votes.ContainsKey)) await Finish(room, state);
        return true;
    }

    /// <summary>The Dasher or host reveals the answer without waiting for a voter who has wandered off.</summary>
    public async Task<bool> Reveal(Room room, string callerId)
    {
        var state = GetState(room);
        if (state == null || state.Phase != PoppycockPhase.Voting) return false;
        if (!CanRun(room, state, callerId) || state.Votes.Count == 0) return false;
        await Finish(room, state);
        return true;
    }

    private async Task Finish(Room room, PoppycockState state)
    {
        await CalculateScores(room);
        state.Phase = PoppycockPhase.Result;
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state == null || state.Scored) return Task.CompletedTask;

        try
        {
            room.RoundScores ??= new Dictionary<string, int>();
            foreach (var p in Hands(room)) room.RoundScores[p.ConnectionId] = 0;

            foreach (var (voterId, votedId) in state.Votes)
            {
                if (votedId == RealId)
                {
                    AddPoints(room, voterId, PointsForFindingTheTruth);
                    continue;
                }
                var option = state.Options.FirstOrDefault(o => o.Id == votedId);
                foreach (var authorId in option?.AuthorIds ?? new List<string>())
                    AddPoints(room, authorId, PointsPerPlayerFooled);
            }

            foreach (var id in state.CorrectSubmissions)
                AddPoints(room, id, PointsForSpotOn);

            var anyoneFoundIt = state.CorrectSubmissions.Count > 0 || state.Votes.Values.Any(v => v == RealId);
            state.DasherBonus = state.DasherId != null && !anyoneFoundIt;
            if (state.DasherBonus) AddPoints(room, state.DasherId!, PointsForStumpingEveryone);

            state.Scored = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in Poppycock CalculateScores");
            throw;
        }
        return Task.CompletedTask;
    }

    /// <summary>The host ended the round early: score what was voted and show the answer.</summary>
    public override async Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state == null)
        {
            room.State = GameState.Finished;
            return;
        }
        if (state.Phase == PoppycockPhase.Faking && state.Options.Count == 0)
        {
            state.Options = new List<PoppycockOption> { new() { Id = RealId, Text = state.CurrentPrompt.RealDefinition } };
        }
        await CalculateScores(room);
        state.Phase = PoppycockPhase.Result;
        room.State = GameState.Finished;
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        state.Votes.RebindKey(oldConnectionId, newConnectionId);
        state.Votes.RebindValues(oldConnectionId, newConnectionId);
        state.PlayerSubmissions.RebindKey(oldConnectionId, newConnectionId);
        state.CorrectSubmissions.RebindItems(oldConnectionId, newConnectionId);
        state.VoterIds.RebindItems(oldConnectionId, newConnectionId);
        foreach (var option in state.Options)
        {
            if (option.Id == oldConnectionId) option.Id = newConnectionId;
            option.AuthorIds.RebindItems(oldConnectionId, newConnectionId);
        }
        if (state.DasherId == oldConnectionId) state.DasherId = newConnectionId;
    }

    private static List<Player> Hands(Room room) => room.Players.Where(p => !p.IsScreen).ToList();

    private static bool IsHand(Room room, string id) => room.Players.Any(p => p.ConnectionId == id && !p.IsScreen);

    private static bool IsConnectedHand(Room room, string id) =>
        room.Players.Any(p => p.ConnectionId == id && !p.IsScreen && p.IsConnected);

    /// <summary>The Dasher runs the round. The host can step in, so a lost phone never stalls the table.</summary>
    private static bool CanRun(Room room, PoppycockState state, string callerId) =>
        callerId == state.DasherId || room.Players.Any(p => p.ConnectionId == callerId && p.IsHost);

    private void AddPoints(Room room, string playerId, int points)
    {
        room.RoundScores[playerId] = room.RoundScores.GetValueOrDefault(playerId) + points;
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == playerId);
        if (player != null) player.Score += points;
    }

    private static string Tidy(string text) =>
        string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Compare answers on their letters and digits, so "Pertaining to breakfast!" matches "pertaining to breakfast".</summary>
    internal static string Normalize(string text) =>
        string.Join(' ', new string((text ?? string.Empty).ToLowerInvariant()
                .Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private PoppycockPrompt PickPrompt(IReadOnlyCollection<string> usedWords)
    {
        var fresh = PoppycockPrompts.All.Where(p => !usedWords.Contains(p.Word)).ToList();
        var pool = fresh.Count > 0 ? fresh : PoppycockPrompts.All.ToList();
        var pick = pool[_random.Next(pool.Count)];
        return new PoppycockPrompt(pick.Word, pick.RealDefinition, pick.Category) { Kind = pick.Kind };
    }
}

public class PoppycockState
{
    public PoppycockPhase Phase { get; set; }
    public PoppycockPrompt CurrentPrompt { get; set; } = new();

    /// <summary>The Hand who sees the real answer this round and judges whether a fake is spot on.</summary>
    public string? DasherId { get; set; }
    public PoppycockCategory Category { get; set; }

    /// <summary>Author's connection id to their fake.</summary>
    public Dictionary<string, string> PlayerSubmissions { get; set; } = new();

    /// <summary>Voter's connection id to the option they chose: an author's id, or REAL.</summary>
    public Dictionary<string, string> Votes { get; set; } = new();

    /// <summary>Hands whose fake was spot on. They score and skip the vote.</summary>
    public List<string> CorrectSubmissions { get; set; } = new();

    /// <summary>The real answer and the fakes, shuffled once by the server so the Table and every Hand show the same letters.</summary>
    public List<PoppycockOption> Options { get; set; } = new();

    /// <summary>The Hands who vote this round, fixed when the vote opens.</summary>
    public List<string> VoterIds { get; set; } = new();

    /// <summary>True when nobody found the answer and the Dasher scored.</summary>
    public bool DasherBonus { get; set; }

    public bool Scored { get; set; }

    /// <summary>Prompts already played this game, so a game never repeats one until the deck runs out.</summary>
    public List<string> UsedWords { get; set; } = new();
}

public class PoppycockOption
{
    /// <summary>REAL, or the connection id of the first Hand to write this fake.</summary>
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public List<string> AuthorIds { get; set; } = new();
}

public class PoppycockPrompt
{
    public string Word { get; set; } = string.Empty;
    public string RealDefinition { get; set; } = string.Empty;
    /// <summary>The question every player answers, such as "What does it mean?".</summary>
    public string Category { get; set; } = string.Empty;
    public PoppycockCategory Kind { get; set; }

    public PoppycockPrompt() { }
    public PoppycockPrompt(string w, string d, string c) { Word = w; RealDefinition = d; Category = c; }
}

public enum PoppycockPhase
{
    Faking,
    Voting,
    Result
}

public enum PoppycockCategory
{
    Words,    // Obscure words: what does it mean?
    Movies,   // Strange films: what is it about?
    Laws,     // Odd rules: what is the rule here?
    Initials, // Acronyms: what do the letters stand for?
    People    // Unlikely people: who were they?
}
