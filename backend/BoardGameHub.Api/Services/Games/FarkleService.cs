using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BoardGameHub.Api.Services.Games;

public class FarkleService : BaseGameService<FarkleState>
{
    private readonly ILogger<FarkleService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly Random _random;

    public override GameType GameType => GameType.Farkle;

    public FarkleService(ILogger<FarkleService> logger, IServiceProvider serviceProvider)
        : this(logger, serviceProvider, Random.Shared)
    {
    }

    internal FarkleService(ILogger<FarkleService> logger, IServiceProvider serviceProvider, Random random)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _random = random;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting Farkle in room {Code}", room.Code);
        var state = new FarkleState { RoomCode = room.Code };

        foreach (var player in room.Players.Where(p => !p.IsScreen && p.IsConnected))
        {
            state.PlayerStates[player.ConnectionId] = new FarklePlayerState
            {
                PlayerId = player.ConnectionId,
                PlayerName = player.Name
            };
        }

        if (state.PlayerStates.Any())
        {
            state.ActivePlayerId = state.PlayerStates.Keys.First();
            ResetDice(state);
            RollDice(state);
        }

        room.GameData = state;
        return Task.CompletedTask;
    }

    public override Task CalculateScores(Room room)
    {
        if (room.GameData is not FarkleState state) return Task.CompletedTask;

        foreach (var pState in state.PlayerStates.Values)
        {
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == pState.PlayerId);
            if (player != null)
            {
                player.Score = pState.TotalScore;
            }
        }

        return Task.CompletedTask;
    }

    public override Task EndRound(Room room)
    {
        room.State = GameState.Finished;
        return CalculateScores(room);
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        if (room.GameData is not FarkleState state) return Task.FromResult(false);
        if (room.IsPaused) return Task.FromResult(false);
        if (action.Payload is { ValueKind: JsonValueKind.Object } payload &&
            payload.TryGetProperty("rollId", out var rollId) &&
            (rollId.ValueKind != JsonValueKind.Number || !rollId.TryGetInt32(out var expectedRoll) || expectedRoll != state.RollId))
            return Task.FromResult(false);
        if (action.Type == "SKIP_DISCONNECTED")
            return Task.FromResult(SkipDisconnectedPlayer(room, state, connectionId));
        if (state.ActivePlayerId != connectionId) return Task.FromResult(false);

        switch (action.Type)
        {
            case "ROLL":
                return Task.FromResult(HandleRoll(state));
            case "BANK":
                return Task.FromResult(HandleBank(room, state));
            case "TOGGLE_DIE":
                return Task.FromResult(HandleToggleDie(state, action.Payload));
            default:
                return Task.FromResult(false);
        }
    }

    private bool HandleRoll(FarkleState state)
    {
        if (state.Phase != FarklePhase.Picking) return false;

        // Must have selected at least one NEW scoring die since the last roll
        var newlyReserved = state.Dice.Where(d => !d.IsHeld && d.IsReserved).ToList();
        if (!newlyReserved.Any()) return false; // No free re-rolls

        // Every die picked must contribute to the score
        var scoringResult = CalculateDetailedScore(newlyReserved.Select(d => d.Value).ToList());
        if (scoringResult.DiceUsed != newlyReserved.Count) return false;

        state.CurrentTurnScore += scoringResult.Score;

        // Move reserved to held
        foreach (var die in state.Dice.Where(d => d.IsReserved))
        {
            die.IsHeld = true;
            die.IsReserved = false;
        }

        // Hot dice check: if all dice are held, reset them but keep the score
        if (state.Dice.All(d => d.IsHeld))
        {
            ResetDice(state);
        }

        RollDice(state);
        return true;
    }

    private bool HandleBank(Room room, FarkleState state)
    {
        if (GetBankableScore(state) is not int potentialTurnScore) return false;

        if (state.PlayerStates.TryGetValue(state.ActivePlayerId, out var pState))
        {
            state.CurrentTurnScore = potentialTurnScore;
            pState.TotalScore += state.CurrentTurnScore;
            pState.LastTurnScore = state.CurrentTurnScore;
            
            if (pState.TotalScore >= 10000 && !pState.IsFinalTurn)
            {
                pState.IsFinalTurn = true;
                // Game continues until it gets back to this player
            }
        }

        AdvanceTurn(room, state);
        return true;
    }

    /// <summary>A player's first bank must be at least this much to get on the score pad.</summary>
    public const int OpeningThreshold = 500;

    internal static int? GetBankableScore(FarkleState state) =>
        GetBankBlockedReason(state) == null ? GetPendingTurnScore(state) : null;

    /// <summary>The turn score so far plus the dice kept this roll, or null when a kept die does not score.</summary>
    internal static int? GetPendingTurnScore(FarkleState state)
    {
        if (state.Phase != FarklePhase.Picking) return null;
        var selected = state.Dice.Where(die => !die.IsHeld && die.IsReserved).Select(die => die.Value).ToList();
        var scoring = CalculateDetailedScore(selected);
        if (scoring.DiceUsed != selected.Count) return null;
        return state.CurrentTurnScore + scoring.Score;
    }

    /// <summary>Why the active player cannot bank right now, so the Hand can say so instead of only greying the button.</summary>
    internal static string? GetBankBlockedReason(FarkleState state)
    {
        if (state.Phase != FarklePhase.Picking) return null;
        if (GetPendingTurnScore(state) is not int score) return FarkleBankBlockedReason.NonScoringDice;
        if (score == 0) return FarkleBankBlockedReason.NothingToBank;
        if (state.PlayerStates.GetValueOrDefault(state.ActivePlayerId)?.TotalScore == 0 && score < OpeningThreshold)
            return FarkleBankBlockedReason.OpeningThreshold;
        return null;
    }

    private bool HandleToggleDie(FarkleState state, JsonElement? payload)
    {
        if (state.Phase != FarklePhase.Picking) return false;
        if (payload is not { ValueKind: JsonValueKind.Object } body ||
            !body.TryGetProperty("index", out var indexProp) || indexProp.ValueKind != JsonValueKind.Number ||
            !indexProp.TryGetInt32(out var index)) return false;
        if (index < 0 || index >= state.Dice.Count) return false;

        var die = state.Dice[index];
        if (die.IsHeld) return false; // Can't toggle already banked dice from previous rolls

        die.IsReserved = !die.IsReserved;
        return true;
    }

    private void RollDice(FarkleState state)
    {
        state.Phase = FarklePhase.Rolling;
        state.RollId++;
        foreach (var die in state.Dice.Where(d => !d.IsHeld))
        {
            die.Value = _random.Next(1, 7);
            die.IsReserved = false;
            die.IsScoring = false;
        }

        // Check for Farkle
        var availableDiceValues = state.Dice.Where(d => !d.IsHeld).Select(d => d.Value).ToList();
        var possibleScore = CalculateDetailedScore(availableDiceValues);

        if (possibleScore.Score == 0)
        {
            state.Phase = FarklePhase.Farkled;
            state.CurrentTurnScore = 0;
            
            // Auto-advance after 3 seconds so players can see the "FARKLE!" animation
            var roomCode = state.RoomCode; 
            _ = Task.Run(async () => {
                await Task.Delay(3000);
                await ExecuteAutoAdvance(roomCode, state);
            });
        }
        else
        {
            state.Phase = FarklePhase.Picking;
        }
    }

    internal async Task ExecuteAutoAdvance(string roomCode, FarkleState scheduledState)
    {
        using var scope = _serviceProvider.CreateScope();
        var roomService = scope.ServiceProvider.GetRequiredService<IRoomService>();
        var gameStateManager = scope.ServiceProvider.GetRequiredService<GameStateManager>();
        
        var room = roomService.GetRoom(roomCode);
        if (room == null) return;

        Room? historySnapshot = null;
        await room.StateLock.WaitAsync();
        try
        {
            if (room.State != GameState.Playing || !ReferenceEquals(room.GameData, scheduledState)
                || scheduledState.Phase != FarklePhase.Farkled) return;
            AdvanceTurn(room, scheduledState);
            RoomLifecyclePolicy.Normalize(room);
            if (GameHistorySnapshot.IsGameOver(room)) historySnapshot = GameHistorySnapshot.Capture(room);
            gameStateManager.MarkDirty(room.Code);
        }
        finally
        {
            room.StateLock.Release();
        }

        // A farkle on the last player's final turn ends the game here, outside RoomService (#238).
        if (historySnapshot != null) await roomService.RecordGameHistoryAsync(historySnapshot);
    }

    private void AdvanceTurn(Room room, FarkleState state)
    {
        // The roster keeps its seat order when a returning player's connection ID changes.
        var playerIds = room.Players.Where(p => !p.IsScreen && state.PlayerStates.ContainsKey(p.ConnectionId))
            .Select(p => p.ConnectionId).ToList();
        if (playerIds.Count == 0) playerIds.AddRange(state.PlayerStates.Keys);
        var currentIndex = playerIds.IndexOf(state.ActivePlayerId);
        var connectedHands = room.Players.Where(p => !p.IsScreen && p.IsConnected)
            .Select(p => p.ConnectionId).ToHashSet();
        var hasConnectedSeat = playerIds.Any(connectedHands.Contains);

        for (var offset = 1; offset <= playerIds.Count; offset++)
        {
            var nextId = playerIds[(currentIndex + offset) % playerIds.Count];
            // The player who reached the target is the end marker even if they left.
            if (state.PlayerStates[nextId].IsFinalTurn)
            {
                state.ActivePlayerId = nextId;
                state.Phase = FarklePhase.GameOver;
                state.WinningPlayerId = state.PlayerStates.Values.OrderByDescending(p => p.TotalScore).First().PlayerId;
                room.State = GameState.Finished;
                _ = CalculateScores(room);
                return;
            }
            if (hasConnectedSeat && !connectedHands.Contains(nextId)) continue;

            state.ActivePlayerId = nextId;
            state.CurrentTurnScore = 0;
            ResetDice(state);
            RollDice(state);
            return;
        }
    }

    private bool SkipDisconnectedPlayer(Room room, FarkleState state, string connectionId)
    {
        if (state.Phase != FarklePhase.Picking) return false;
        var caller = room.Players.Find(p => p.ConnectionId == connectionId && p.IsConnected);
        if (caller == null || (!caller.IsScreen && !state.PlayerStates.ContainsKey(connectionId))) return false;
        if (room.Players.Any(p => p.ConnectionId == state.ActivePlayerId && p.IsConnected && !p.IsScreen)) return false;
        if (!room.Players.Any(p => p.IsConnected && !p.IsScreen && state.PlayerStates.ContainsKey(p.ConnectionId))) return false;

        AdvanceTurn(room, state);
        return true;
    }

    private void ResetDice(FarkleState state)
    {
        state.Dice = Enumerable.Range(0, 6).Select(_ => new FarkleDie()).ToList();
    }

    public record ScoringResult(int Score, int DiceUsed);

    public static int CalculateDiceScore(List<int> dice)
    {
        return CalculateDetailedScore(dice).Score;
    }

    public static ScoringResult CalculateDetailedScore(List<int> dice)
    {
        if (dice == null || !dice.Any()) return new ScoringResult(0, 0);

        var counts = new int[7];
        foreach (var d in dice) counts[d]++;
        int totalDice = dice.Count;

        // Check 6-dice special combinations first
        int best6Score = 0;
        if (totalDice == 6)
        {
            // 1-6 straight (1,500 pts)
            if (counts[1] == 1 && counts[2] == 1 && counts[3] == 1 && counts[4] == 1 && counts[5] == 1 && counts[6] == 1)
                best6Score = Math.Max(best6Score, 1500);

            // Two triplets (2,500 pts)
            int tripletsCount = 0;
            for (int i = 1; i <= 6; i++) if (counts[i] == 3) tripletsCount++;
            if (tripletsCount == 2)
                best6Score = Math.Max(best6Score, 2500);

            // Four of any number with a pair (1,500 pts)
            bool hasFour = false, hasPair = false;
            for (int i = 1; i <= 6; i++)
            {
                if (counts[i] == 4) hasFour = true;
                if (counts[i] == 2) hasPair = true;
            }
            if (hasFour && hasPair)
                best6Score = Math.Max(best6Score, 1500);

            // Three pairs (1,500 pts)
            int totalPairs = 0;
            for (int i = 1; i <= 6; i++) totalPairs += counts[i] / 2;
            if (totalPairs == 3)
                best6Score = Math.Max(best6Score, 1500);

            // Six of any number (3,000 pts)
            if (counts.Any(c => c == 6))
                best6Score = Math.Max(best6Score, 3000);
        }

        // Standard combination scoring
        int score = 0;
        int usedDice = 0;
        var remCounts = (int[])counts.Clone();

        for (int i = 1; i <= 6; i++)
        {
            if (remCounts[i] >= 6)
            {
                score += 3000;
                usedDice += 6;
                remCounts[i] -= 6;
            }
            else if (remCounts[i] == 5)
            {
                score += 2000;
                usedDice += 5;
                remCounts[i] -= 5;
            }
            else if (remCounts[i] == 4)
            {
                score += 1000;
                usedDice += 4;
                remCounts[i] -= 4;
            }
            else if (remCounts[i] == 3)
            {
                int tripletVal = (i == 1) ? 300 : i * 100;
                score += tripletVal;
                usedDice += 3;
                remCounts[i] -= 3;
            }
        }

        // Add singles (1s = 100 pts, 5s = 50 pts)
        if (remCounts[1] > 0)
        {
            score += remCounts[1] * 100;
            usedDice += remCounts[1];
        }
        if (remCounts[5] > 0)
        {
            score += remCounts[5] * 50;
            usedDice += remCounts[5];
        }

        if (totalDice == 6 && best6Score > score)
        {
            return new ScoringResult(best6Score, 6);
        }

        return new ScoringResult(score, usedDice);
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        if (state.PlayerStates.Remove(oldConnectionId, out var playerState))
        {
            playerState.PlayerId = newConnectionId;
            state.PlayerStates[newConnectionId] = playerState;
        }
        if (state.ActivePlayerId == oldConnectionId)
        {
            state.ActivePlayerId = newConnectionId;
        }
        if (state.WinningPlayerId == oldConnectionId)
        {
            state.WinningPlayerId = newConnectionId;
        }
    }
}
