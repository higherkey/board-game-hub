using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;

namespace BoardGameHub.Api.Services;

public enum ScatterbrainPhase
{
    Writing,
    Validation,
    Result
}

/// <summary>Why an answer scored what it did. Shown next to every answer while checking and on the results.</summary>
public enum ScatterbrainMark
{
    Empty,
    Unique,
    Duplicate,
    WrongLetter,
    Vetoed
}

public class ScatterbrainAnswerResult
{
    public int Points { get; set; }
    public ScatterbrainMark Mark { get; set; }
}

public class ChallengeRequest
{
    public string TargetPlayerId { get; set; } = string.Empty;
    public int CategoryIndex { get; set; }
}

public class ChallengeState
{
    public string TargetPlayerId { get; set; } = string.Empty;
    public int CategoryIndex { get; set; }
    public string ChallengerId { get; set; } = string.Empty;
    public Dictionary<string, bool> Votes { get; set; } = new(); // PlayerId -> Approve (True = Keep, False = Reject)
}

public class ScatterbrainState
{
    public ScatterbrainPhase Phase { get; set; } = ScatterbrainPhase.Writing;
    public char? CurrentLetter { get; set; }
    public List<string> Categories { get; set; } = new();
    /// <summary>The numbered list the categories came from, or null for a generated list.</summary>
    public int? ListId { get; set; }

    // PlayerId -> List of indices (matching Categories) that are flagged/vetoed
    public Dictionary<string, List<int>> Vetoes { get; set; } = new();

    public ChallengeState? ActiveChallenge { get; set; }

    /// <summary>PlayerId -> one result per category. Live while checking, final on the results.</summary>
    public Dictionary<string, List<ScatterbrainAnswerResult>> Results { get; set; } = new();

    /// <summary>Hands that sent their final sheet after the buzzer. Writing ends once every connected Hand has.</summary>
    public HashSet<string> FinalizedHands { get; set; } = new();

    /// <summary>Letters and lists already played this game, so a game never repeats one.</summary>
    public List<char> UsedLetters { get; set; } = new();
    public List<int> UsedListIds { get; set; } = new();
}

/// <summary>
/// Scatterbrain: everyone gets the same letter and twelve categories, and writes one answer per category
/// before the clock runs out. Answers nobody else wrote score, with a point for every word that starts
/// with the letter. Then the table checks the answers together: the host can strike one out, and anyone
/// can challenge one to a vote.
/// </summary>
public class ScatterbrainGameService : BaseGameService<ScatterbrainState>
{
    public const int CategoryCount = 12;
    public const int MaxAnswerLength = 150;
    /// <summary>After the buzzer, a Hand can finish the answer it is typing for this long.</summary>
    internal static readonly TimeSpan AnswerGrace = TimeSpan.FromSeconds(5);
    /// <summary>After the grace, how long to wait for the final sheets still on their way.</summary>
    private static readonly TimeSpan FinalDeliveryWindow = TimeSpan.FromSeconds(2);

    private static readonly string[] Articles = { "the", "a", "an" };

    private readonly ILogger<ScatterbrainGameService> _logger;
    private readonly TimeProvider _clock;
    public override GameType GameType => GameType.Scatterbrain;

    public ScatterbrainGameService(ILogger<ScatterbrainGameService> logger, TimeProvider? clock = null)
    {
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting Scatterbrain round in room {Code}", room.Code);
        settings ??= room.Settings;

        // Later rounds of the same game carry forward what was already played.
        var previous = room.RoundNumber > 1 ? GetState(room) : null;
        var usedLetters = previous?.UsedLetters.ToList() ?? new List<char>();
        var usedLists = previous?.UsedListIds.ToList() ?? new List<int>();

        var letter = ScatterbrainData.GetLetter(settings.LetterMode, usedLetters);
        if (usedLetters.Count >= ScatterbrainData.LetterPool(settings.LetterMode).Length) usedLetters.Clear();
        usedLetters.Add(letter);

        int? listId = null;
        List<string> categories;
        if (settings.IsGenerative && !string.IsNullOrWhiteSpace(settings.GenerativeSeed))
        {
            categories = ScatterbrainData.GenerateList(settings.GenerativeSeed);
        }
        else
        {
            listId = ScatterbrainData.PickListId(settings.ListId, usedLists);
            if (usedLists.Count >= ScatterbrainData.GlobalLists.Count) usedLists.Clear();
            usedLists.Add(listId.Value);
            categories = ScatterbrainData.GetList(listId.Value);
        }

        room.GameData = new ScatterbrainState
        {
            CurrentLetter = letter,
            ListId = listId,
            Categories = categories.Take(CategoryCount).ToList(),
            UsedLetters = usedLetters,
            UsedListIds = usedLists
        };

        room.State = GameState.Playing;
        if (settings.TimerDurationSeconds == 0) settings.TimerDurationSeconds = 180;
        room.RoundEndTime = _clock.GetUtcNow().UtcDateTime.AddSeconds(settings.TimerDurationSeconds);
        return Task.CompletedTask;
    }

    /// <summary>Scores the round from the answers and the vetoes, and shows the results.</summary>
    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state == null) return Task.CompletedTask;

        Evaluate(room, state);
        room.RoundScores ??= new Dictionary<string, int>();
        foreach (var p in room.Players.Where(p => !p.IsScreen)) room.RoundScores[p.ConnectionId] = 0;

        foreach (var (playerId, results) in state.Results)
        {
            var points = results.Sum(r => r.Points);
            if (points == 0) continue;
            room.RoundScores[playerId] = points;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == playerId);
            if (player != null) player.Score += points;
        }

        state.ActiveChallenge = null;
        state.Phase = ScatterbrainPhase.Result;
        room.GameData = state;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null) return Task.FromResult(false);
        var actor = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);

        var handled = action.Type switch
        {
            "SUBMIT_DRAFT" or "SUBMIT_ANSWER" or "SUBMIT_ANSWERS" => SubmitAnswers(room, state, actor, action.Payload),
            "TICK" => AdvanceWriting(room, state),
            "TOGGLE_VETO" => ToggleVeto(room, state, connectionId, Read<ChallengeRequest>(action.Payload)),
            "CHALLENGE_WORD" => Challenge(room, state, actor, Read<ChallengeRequest>(action.Payload)),
            "VOTE_WORD" => Vote(room, state, actor, action.Payload),
            "RESOLVE_CHALLENGE" => IsHost(room, connectionId) && ResolveChallenge(room, state),
            "NEXT_PHASE" => IsHost(room, connectionId) && Advance(room, state),
            _ => false
        };
        return Task.FromResult(handled);
    }

    /// <summary>
    /// The room's End round (the host's button, or anyone once the clock has run out) moves the round on one step:
    /// writing stops (after the short grace for answers being typed) and checking starts, or checking stops and
    /// the round is scored.
    /// </summary>
    public override async Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state == null)
        {
            room.State = GameState.Finished;
            return;
        }

        switch (state.Phase)
        {
            case ScatterbrainPhase.Writing:
                if (!StartGrace(room)) AdvanceWriting(room, state);
                break;
            case ScatterbrainPhase.Validation:
                if (state.ActiveChallenge != null) ResolveChallenge(room, state);
                await FinishRound(room, state);
                break;
        }
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        state.Vetoes.RebindKey(oldConnectionId, newConnectionId);
        state.Results.RebindKey(oldConnectionId, newConnectionId);
        state.FinalizedHands.RebindSet(oldConnectionId, newConnectionId);

        if (state.ActiveChallenge != null)
        {
            if (state.ActiveChallenge.ChallengerId == oldConnectionId) state.ActiveChallenge.ChallengerId = newConnectionId;
            if (state.ActiveChallenge.TargetPlayerId == oldConnectionId) state.ActiveChallenge.TargetPlayerId = newConnectionId;
            state.ActiveChallenge.Votes.RebindKey(oldConnectionId, newConnectionId);
        }
    }

    // ---- Actions -------------------------------------------------------------------------------------------

    /// <summary>
    /// Saves a Hand's sheet. Drafts arrive while writing; at the buzzer the Hand can finish the answer it is typing,
    /// then sends its final sheet. Writing ends once every connected Hand has sent one, or shortly after the grace.
    /// </summary>
    private bool SubmitAnswers(Room room, ScatterbrainState state, Player? actor, JsonElement? payload)
    {
        if (actor == null || actor.IsScreen || !actor.IsConnected || state.Phase != ScatterbrainPhase.Writing ||
            room.IsPaused || state.FinalizedHands.Contains(actor.ConnectionId) || payload is not { } body) return false;

        var final = false;
        if (body.ValueKind == JsonValueKind.Object)
        {
            if (body.TryGetProperty("roundNumber", out var round) && round.ValueKind != JsonValueKind.Null &&
                (round.ValueKind != JsonValueKind.Number || !round.TryGetInt32(out var roundNumber) || roundNumber != room.RoundNumber))
                return false;
            final = body.TryGetProperty("final", out var flag) && flag.ValueKind == JsonValueKind.True;
            if (!body.TryGetProperty("answers", out body)) return false;
        }
        if (body.ValueKind != JsonValueKind.Array) return false;

        var now = _clock.GetUtcNow().UtcDateTime;
        if (room.RoundEndTime is { } end)
        {
            if (now > end + AnswerGrace + FinalDeliveryWindow) return false;
            if (final && now < end + AnswerGrace) return false;
        }

        var sent = body.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).ToList();
        var answers = Enumerable.Range(0, state.Categories.Count)
            .Select(i => i < sent.Count ? Clean(sent[i]) : string.Empty)
            .ToList();

        var changed = !room.PlayerAnswers.TryGetValue(actor.ConnectionId, out var previous) || previous == null || !answers.SequenceEqual(previous);
        if (changed) room.PlayerAnswers[actor.ConnectionId] = answers;
        if (final) changed |= state.FinalizedHands.Add(actor.ConnectionId);
        return AdvanceWriting(room, state) || changed;
    }

    /// <summary>Stops the clock now, which starts the grace for answers being typed.</summary>
    private bool StartGrace(Room room)
    {
        if (room.IsPaused) return false;
        var now = _clock.GetUtcNow().UtcDateTime;
        if (room.RoundEndTime is not { } end || end <= now) return false;
        room.RoundEndTime = now;
        return true;
    }

    /// <summary>Moves on to checking once the grace is over and every connected Hand has sent its final sheet.</summary>
    private bool AdvanceWriting(Room room, ScatterbrainState state)
    {
        if (state.Phase != ScatterbrainPhase.Writing || room.IsPaused || room.RoundEndTime is not { } end) return false;
        var now = _clock.GetUtcNow().UtcDateTime;
        if (now < end + AnswerGrace) return false;
        if (now < end + AnswerGrace + FinalDeliveryWindow && room.Players.Any(p =>
            !p.IsScreen && p.IsConnected && !state.FinalizedHands.Contains(p.ConnectionId))) return false;

        BeginValidation(room, state);
        return true;
    }

    private bool ToggleVeto(Room room, ScatterbrainState state, string connectionId, ChallengeRequest? request)
    {
        if (!IsHost(room, connectionId) || state.Phase != ScatterbrainPhase.Validation || request == null) return false;
        if (string.IsNullOrEmpty(AnswerOf(room, request.TargetPlayerId, request.CategoryIndex, state))) return false;
        // A vote in progress decides that answer; the host can't overrule it mid-vote.
        if (IsChallenged(state, request)) return false;

        if (!state.Vetoes.TryGetValue(request.TargetPlayerId, out var list))
        {
            list = new List<int>();
            state.Vetoes[request.TargetPlayerId] = list;
        }
        if (!list.Remove(request.CategoryIndex)) list.Add(request.CategoryIndex);
        Evaluate(room, state);
        return true;
    }

    private bool Challenge(Room room, ScatterbrainState state, Player? actor, ChallengeRequest? request)
    {
        if (actor == null || actor.IsScreen || state.Phase != ScatterbrainPhase.Validation || request == null) return false;
        if (state.ActiveChallenge != null || request.TargetPlayerId == actor.ConnectionId) return false;
        if (string.IsNullOrEmpty(AnswerOf(room, request.TargetPlayerId, request.CategoryIndex, state))) return false;

        state.ActiveChallenge = new ChallengeState
        {
            TargetPlayerId = request.TargetPlayerId,
            CategoryIndex = request.CategoryIndex,
            ChallengerId = actor.ConnectionId,
            // Challenging an answer is a vote against it.
            Votes = new Dictionary<string, bool> { [actor.ConnectionId] = false }
        };
        if (EligibleVoters(room).All(v => state.ActiveChallenge.Votes.ContainsKey(v))) ResolveChallenge(room, state);
        return true;
    }

    private bool Vote(Room room, ScatterbrainState state, Player? actor, JsonElement? payload)
    {
        var challenge = state.ActiveChallenge;
        if (challenge == null || actor == null || actor.IsScreen || payload is not { ValueKind: JsonValueKind.Object } body) return false;
        if (!TryGetBool(body, "approve", out var approve)) return false;

        challenge.Votes[actor.ConnectionId] = approve;
        if (EligibleVoters(room).All(v => challenge.Votes.ContainsKey(v))) ResolveChallenge(room, state);
        return true;
    }

    /// <summary>Settles the vote with the votes cast so far. Most votes wins, and a tie keeps the answer.</summary>
    private bool ResolveChallenge(Room room, ScatterbrainState state)
    {
        var challenge = state.ActiveChallenge;
        if (challenge == null) return false;

        var keep = challenge.Votes.Values.Count(v => v);
        var reject = challenge.Votes.Values.Count(v => !v);
        if (!state.Vetoes.TryGetValue(challenge.TargetPlayerId, out var list))
        {
            list = new List<int>();
            state.Vetoes[challenge.TargetPlayerId] = list;
        }
        list.Remove(challenge.CategoryIndex);
        if (reject > keep) list.Add(challenge.CategoryIndex);

        state.ActiveChallenge = null;
        Evaluate(room, state);
        return true;
    }

    private bool Advance(Room room, ScatterbrainState state)
    {
        switch (state.Phase)
        {
            case ScatterbrainPhase.Writing:
                return StartGrace(room) || AdvanceWriting(room, state);
            case ScatterbrainPhase.Validation when state.ActiveChallenge == null:
                FinishRound(room, state).GetAwaiter().GetResult();
                return true;
            default:
                return false;
        }
    }

    private void BeginValidation(Room room, ScatterbrainState state)
    {
        state.Phase = ScatterbrainPhase.Validation;
        // Checking has no clock: the table takes as long as it needs.
        room.RoundEndTime = null;
        room.IsPaused = false;
        room.TimeRemainingWhenPaused = null;
        Evaluate(room, state);
    }

    private async Task FinishRound(Room room, ScatterbrainState state)
    {
        await CalculateScores(room);
        room.State = GameState.Finished;
    }

    // ---- Scoring -------------------------------------------------------------------------------------------

    /// <summary>Marks every answer and works out its points, without touching the scoreboard.</summary>
    public static void Evaluate(Room room, ScatterbrainState state)
    {
        var letter = char.ToLowerInvariant(state.CurrentLetter ?? ' ');
        var writers = room.Players.Where(p => !p.IsScreen).Select(p => p.ConnectionId)
            .Union(room.PlayerAnswers.Keys).ToList();
        var results = writers.ToDictionary(id => id,
            _ => Enumerable.Range(0, state.Categories.Count).Select(_ => new ScatterbrainAnswerResult()).ToList());

        for (var i = 0; i < state.Categories.Count; i++)
        {
            var valid = new List<(string PlayerId, string Key, int Points)>();
            foreach (var id in writers)
            {
                var answer = room.PlayerAnswers.TryGetValue(id, out var list) && list != null && i < list.Count ? list[i]?.Trim() ?? "" : "";
                var result = results[id][i];
                if (answer.Length == 0) { result.Mark = ScatterbrainMark.Empty; continue; }
                if (state.Vetoes.TryGetValue(id, out var vetoes) && vetoes != null && vetoes.Contains(i)) { result.Mark = ScatterbrainMark.Vetoed; continue; }

                var words = Words(answer);
                if (words.Count == 0 || words[0][0] != letter) { result.Mark = ScatterbrainMark.WrongLetter; continue; }
                valid.Add((id, string.Join(' ', words), words.Count(w => w[0] == letter)));
            }

            foreach (var group in valid.GroupBy(v => v.Key))
            {
                var unique = group.Count() == 1;
                foreach (var entry in group)
                {
                    var result = results[entry.PlayerId][i];
                    result.Mark = unique ? ScatterbrainMark.Unique : ScatterbrainMark.Duplicate;
                    result.Points = unique ? entry.Points : 0;
                }
            }
        }

        state.Results = results;
    }

    /// <summary>
    /// The answer's words in lower case, letters and digits only, with a leading "the", "a" or "an" dropped,
    /// so "The Beatles" counts for B and matches "beatles".
    /// </summary>
    public static List<string> Words(string answer)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in answer.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) current.Append(ch);
            else if (ch is ' ' or '-' or '\t' or '/' or '&' or '+')
            {
                if (current.Length > 0) words.Add(current.ToString());
                current.Clear();
            }
            // Apostrophes, dots and other punctuation join the letters around them ("Rock 'n' Roll", "St. Louis").
        }
        if (current.Length > 0) words.Add(current.ToString());
        if (words.Count > 1 && Articles.Contains(words[0])) words.RemoveAt(0);
        return words;
    }

    // ---- Helpers -------------------------------------------------------------------------------------------

    private static bool IsHost(Room room, string id) => room.HostScreenId == id || room.HostPlayerId == id ||
        room.Players.Any(p => p.ConnectionId == id && p.IsHost);

    private static IEnumerable<string> EligibleVoters(Room room) =>
        room.Players.Where(p => !p.IsScreen && p.IsConnected).Select(p => p.ConnectionId);

    private static bool IsChallenged(ScatterbrainState state, ChallengeRequest request) =>
        state.ActiveChallenge is { } c && c.TargetPlayerId == request.TargetPlayerId && c.CategoryIndex == request.CategoryIndex;

    private static string AnswerOf(Room room, string playerId, int index, ScatterbrainState state)
    {
        if (index < 0 || index >= state.Categories.Count) return string.Empty;
        return room.PlayerAnswers.TryGetValue(playerId, out var list) && list != null && index < list.Count
            ? list[index]?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static string Clean(string? answer)
    {
        var text = string.Join(' ', (answer ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > MaxAnswerLength ? text[..MaxAnswerLength].TrimEnd() : text;
    }

    private static T? Read<T>(JsonElement? payload) where T : class
    {
        if (payload is not { ValueKind: JsonValueKind.Object } body) return null;
        try
        {
            return body.Deserialize<T>(RoomStateSerializer.GameOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGetBool(JsonElement body, string name, out bool value)
    {
        value = false;
        foreach (var prop in body.EnumerateObject())
        {
            if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (prop.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            value = prop.Value.GetBoolean();
            return true;
        }
        return false;
    }
}
