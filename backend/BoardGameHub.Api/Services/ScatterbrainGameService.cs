using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace BoardGameHub.Api.Services;

public enum ScatterbrainPhase
{
    Writing,
    Validation,
    Result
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
    
    // PlayerId -> List of indices (matching Categories) that are flagged/vetoed
    public Dictionary<string, List<int>> Vetoes { get; set; } = new();

    public ChallengeState? ActiveChallenge { get; set; }
    public HashSet<string> FinalizedHands { get; set; } = new();
}

public class ScatterbrainGameService : BaseGameService<ScatterbrainState>
{
    internal static readonly TimeSpan AnswerGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FinalDeliveryWindow = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions ClientPayloadOptions = new(JsonSerializerDefaults.Web);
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
        // Pick random letter based on mode
        room.GameData = new ScatterbrainState
        {
            CurrentLetter = ScatterbrainData.GetLetter(room.Settings.LetterMode),
            Categories = room.Settings.IsGenerative && !string.IsNullOrEmpty(room.Settings.GenerativeSeed)
                ? ScatterbrainData.GenerateList(room.Settings.GenerativeSeed).Take(12).ToList()
                : room.Settings.ListId.HasValue 
                    ? ScatterbrainData.GetList(room.Settings.ListId.Value).Take(12).ToList()
                    : ScatterbrainData.GetRandomList().Take(12).ToList()
        };

        room.State = GameState.Playing;
        if (settings.TimerDurationSeconds == 0) settings.TimerDurationSeconds = 180;
        room.RoundEndTime = _clock.GetUtcNow().UtcDateTime.AddSeconds(settings.TimerDurationSeconds);
        return Task.CompletedTask;
    }

    public override Task CalculateScores(Room room)
    {
        if (room == null || room.GameData is not ScatterbrainState state) return Task.CompletedTask;

        try
        {
            var categoryCount = state.Categories.Count;
            var currentLetter = char.ToLowerInvariant(state.CurrentLetter ?? ' ');

            // Ensure RoundScores is initialized for all players
            if (room.RoundScores == null) room.RoundScores = new Dictionary<string, int>();
            foreach (var p in room.Players.Where(p => !p.IsScreen)) room.RoundScores[p.ConnectionId] = 0;

            for (int i = 0; i < categoryCount; i++)
            {
                var answersForCategory = new List<(string PlayerId, string Answer, int Score)>();

                // Collect non-empty answers
                foreach (var player in room.Players.Where(p => !p.IsScreen))
                {
                    if (room.PlayerAnswers.TryGetValue(player.ConnectionId, out var pAnswers) && pAnswers != null && i < pAnswers.Count)
                    {
                        var originalAns = pAnswers[i]?.Trim() ?? "";
                        var ans = originalAns.ToLowerInvariant();

                        if (!string.IsNullOrWhiteSpace(ans))
                        {
                            // Check Veto
                            bool isVetoed = state.Vetoes.TryGetValue(player.ConnectionId, out var playerVetoes) && playerVetoes != null && playerVetoes.Contains(i);
                            if (isVetoed) continue;

                            // Check initial letter
                            if (ans.Length > 0 && ans[0] != currentLetter) continue;

                            // Calculate points (Alliteration Bonus)
                            var words = originalAns.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
                            int points = 0;
                            foreach (var word in words)
                            {
                                if (word.Length > 0 && char.ToLowerInvariant(word[0]) == currentLetter) points++;
                            }

                            if (points > 0)
                            {
                                answersForCategory.Add((player.ConnectionId, ans, points));
                            }
                        }
                    }
                }

                // Group by answer text to find duplicates
                var grouped = answersForCategory.GroupBy(x => x.Answer);

                foreach (var group in grouped)
                {
                    // Unique answer!
                    if (group.Count() == 1)
                    {
                        var winner = group.First();
                        if (room.RoundScores.ContainsKey(winner.PlayerId))
                        {
                            room.RoundScores[winner.PlayerId] += winner.Score;
                        }

                        var playerObj = room.Players.FirstOrDefault(p => p.ConnectionId == winner.PlayerId);
                        if (playerObj != null) playerObj.Score += winner.Score;
                    }
                }
            }

            state.Phase = ScatterbrainPhase.Result;
            room.GameData = state;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in Scatterbrain CalculateScores");
            throw;
        }
        return Task.CompletedTask;
    }

    public override async Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        if (room.GameData is not ScatterbrainState state) return false;

        switch (action.Type)
        {
            case "SUBMIT_DRAFT":
            case "SUBMIT_ANSWER":
            case "SUBMIT_ANSWERS":
                return SubmitAnswers(room, state, connectionId, action.Payload);

            case "TICK":
                return AdvanceWriting(room, state);

            case "TOGGLE_VETO":
                if (action.Payload.HasValue && state.Phase == ScatterbrainPhase.Validation && IsHost(room, connectionId))
                {
                    try
                    {
                        var data = action.Payload.Value.Deserialize<ChallengeRequest>(ClientPayloadOptions);
                        if (data != null)
                        {
                            if (!state.Vetoes.ContainsKey(data.TargetPlayerId))
                            {
                                state.Vetoes[data.TargetPlayerId] = new List<int>();
                            }

                            var list = state.Vetoes[data.TargetPlayerId];
                            if (list.Contains(data.CategoryIndex))
                            {
                                list.Remove(data.CategoryIndex);
                            }
                            else
                            {
                                list.Add(data.CategoryIndex);
                            }
                            return true;
                        }
                    }
                    catch { }
                }
                break;
            case "CHALLENGE_WORD":
                if (action.Payload.HasValue && state.Phase == ScatterbrainPhase.Validation)
                {
                    try
                    {
                        var data = action.Payload.Value.Deserialize<ChallengeRequest>(ClientPayloadOptions);
                        if (data != null)
                        {
                            state.ActiveChallenge = new ChallengeState
                            {
                                TargetPlayerId = data.TargetPlayerId,
                                CategoryIndex = data.CategoryIndex,
                                ChallengerId = connectionId
                            };
                            return true;
                        }
                    }
                    catch { }
                }
                break;

            case "VOTE_WORD":
                if (action.Payload.HasValue && state.ActiveChallenge != null && IsConnectedHand(room, connectionId))
                {
                    bool approve = action.Payload.Value.GetProperty("approve").GetBoolean();
                    state.ActiveChallenge.Votes[connectionId] = approve;

                    // If everyone has voted (except maybe the target if we want to exclude them, 
                    // but usually everyone can vote)
                    var voters = room.Players.Where(p => !p.IsScreen && p.IsConnected);
                    if (voters.All(p => state.ActiveChallenge.Votes.ContainsKey(p.ConnectionId)))
                    {
                        // Resolve Challenge
                        int yesCount = state.ActiveChallenge.Votes.Values.Count(v => v);
                        int noCount = state.ActiveChallenge.Votes.Values.Count(v => !v);

                        // Official rule tie-break: challenged player's vote doesn't count if tie? 
                        // Let's just do simple majority. Tie = Approved (Keep).
                        if (noCount > yesCount)
                        {
                            // REJECTED
                            if (!state.Vetoes.ContainsKey(state.ActiveChallenge.TargetPlayerId))
                                state.Vetoes[state.ActiveChallenge.TargetPlayerId] = new List<int>();
                            
                            if (!state.Vetoes[state.ActiveChallenge.TargetPlayerId].Contains(state.ActiveChallenge.CategoryIndex))
                                state.Vetoes[state.ActiveChallenge.TargetPlayerId].Add(state.ActiveChallenge.CategoryIndex);
                        }
                        else
                        {
                            // ACCEPTED (or Tie) -> Ensure it's not vetoed
                            if (state.Vetoes.ContainsKey(state.ActiveChallenge.TargetPlayerId))
                                state.Vetoes[state.ActiveChallenge.TargetPlayerId].Remove(state.ActiveChallenge.CategoryIndex);
                        }

                        state.ActiveChallenge = null;
                    }
                    return true;
                }
                break;

            case "NEXT_PHASE" when IsHost(room, connectionId):
                if (state.Phase == ScatterbrainPhase.Writing)
                    return StartGrace(room) || AdvanceWriting(room, state);
                if (state.Phase == ScatterbrainPhase.Validation && state.ActiveChallenge == null)
                {
                    await EndRound(room);
                    return true;
                }
                break;
        }

        return false;
    }

    private bool SubmitAnswers(Room room, ScatterbrainState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != ScatterbrainPhase.Writing || room.IsPaused || !IsConnectedHand(room, connectionId) ||
            state.FinalizedHands.Contains(connectionId) || payload is not { } body) return false;

        var final = false;
        if (body.ValueKind == JsonValueKind.Object)
        {
            if (body.TryGetProperty("roundNumber", out var round) &&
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

        var answers = body.EnumerateArray().Take(state.Categories.Count)
            .Select(value => value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "")
            .Select(value => value.Length > 150 ? value[..150] : value).ToList();
        while (answers.Count < state.Categories.Count) answers.Add("");

        var changed = !room.PlayerAnswers.TryGetValue(connectionId, out var previous) || !answers.SequenceEqual(previous);
        if (changed) room.PlayerAnswers[connectionId] = answers;
        if (final) changed |= state.FinalizedHands.Add(connectionId);
        return AdvanceWriting(room, state) || changed;
    }

    private bool StartGrace(Room room)
    {
        if (room.IsPaused) return false;
        var now = _clock.GetUtcNow().UtcDateTime;
        if (room.RoundEndTime <= now) return false;
        room.RoundEndTime = now;
        return true;
    }

    private bool AdvanceWriting(Room room, ScatterbrainState state)
    {
        if (state.Phase != ScatterbrainPhase.Writing || room.IsPaused || room.RoundEndTime is not { } end) return false;
        var now = _clock.GetUtcNow().UtcDateTime;
        if (now < end + AnswerGrace) return false;
        if (now < end + AnswerGrace + FinalDeliveryWindow && room.Players.Any(p =>
            !p.IsScreen && p.IsConnected && !state.FinalizedHands.Contains(p.ConnectionId))) return false;

        state.Phase = ScatterbrainPhase.Validation;
        room.RoundEndTime = null;
        return true;
    }

    private static bool IsHost(Room room, string id) => room.HostScreenId == id || room.HostPlayerId == id ||
        room.Players.Any(p => p.ConnectionId == id && p.IsHost);

    private static bool IsConnectedHand(Room room, string id) =>
        room.Players.Any(p => p.ConnectionId == id && p.IsConnected && !p.IsScreen);

    public override async Task EndRound(Room room)
    {
        if (GetState(room) is not { } state) return;
        if (state.Phase == ScatterbrainPhase.Writing)
        {
            if (!StartGrace(room)) AdvanceWriting(room, state);
            return;
        }
        if (state.Phase != ScatterbrainPhase.Validation || state.ActiveChallenge != null) return;
        await CalculateScores(room);
        room.State = GameState.Finished;
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        state.Vetoes.RebindKey(oldConnectionId, newConnectionId);
        state.FinalizedHands.RebindSet(oldConnectionId, newConnectionId);

        if (state.ActiveChallenge != null)
        {
            if (state.ActiveChallenge.ChallengerId == oldConnectionId) state.ActiveChallenge.ChallengerId = newConnectionId;
            if (state.ActiveChallenge.TargetPlayerId == oldConnectionId) state.ActiveChallenge.TargetPlayerId = newConnectionId;
            state.ActiveChallenge.Votes.RebindKey(oldConnectionId, newConnectionId);
        }
    }
}
