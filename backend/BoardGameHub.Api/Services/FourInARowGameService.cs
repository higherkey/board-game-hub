using System.Text.Json;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

/// <summary>Server-authoritative drops; RoomService serializes mutations with StateLock.</summary>
public class FourInARowGameService : BaseGameService<FourInARowState>
{
    public override GameType GameType => GameType.FourInARow;

    /// <summary>How long a seated player must be gone before the other may claim the win.</summary>
    public static readonly TimeSpan ClaimWinGrace = TimeSpan.FromSeconds(30);

    public override Task StartRound(Room room, GameSettings settings)
    {
        var players = room.Players.Where(p => !p.IsScreen).ToList();
        if (players.Count != 2)
            throw new InvalidOperationException("Four in a Row requires exactly two Hand players.");

        // A rematch between the same two seats keeps their colours and running wins, and the other player opens.
        var previous = GetState(room);
        var ids = players.Select(p => p.ConnectionId).ToList();
        var rematch = previous is { Phase: FourInARowPhase.GameOver, PlayerOrder.Count: 2 } &&
            previous.PlayerOrder.OrderBy(id => id).SequenceEqual(ids.OrderBy(id => id));
        var order = rematch ? previous!.PlayerOrder : ids;
        // Matches saved before OpenerId existed always opened with the first seat.
        var lastOpener = !rematch ? order[1] : order.Contains(previous!.OpenerId) ? previous.OpenerId : order[0];
        var opener = order[0] == lastOpener ? order[1] : order[0];
        if (!rematch)
            foreach (var player in players) player.Score = 0;

        room.GameData = new FourInARowState
        {
            PlayerOrder = order.ToList(),
            CurrentPlayerId = opener,
            OpenerId = opener,
            MatchNumber = rematch ? previous!.MatchNumber + 1 : 1,
            Draws = rematch ? previous!.Draws : 0
        };
        room.RoundScores.Clear();
        settings.TotalRounds = 1;
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing || room.IsPaused ||
            state.Phase != FourInARowPhase.Playing || state.PlayerOrder.Count != 2 ||
            !state.PlayerOrder.Contains(connectionId) ||
            !room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen))
            return Task.FromResult(false);

        if (action.Type == "CLAIM_WIN")
        {
            // Only when the other seat has been gone past the grace period, so a locked phone does not forfeit.
            var opponentId = state.PlayerOrder.First(id => id != connectionId);
            var opponent = room.Players.FirstOrDefault(p => p.ConnectionId == opponentId);
            if (opponent == null || opponent.IsConnected || opponent.DisconnectedAt == null ||
                DateTime.UtcNow - opponent.DisconnectedAt.Value < ClaimWinGrace)
                return Task.FromResult(false);
            state.WonByForfeit = true;
            Finish(room, state, connectionId);
            return Task.FromResult(true);
        }

        if (state.CurrentPlayerId != connectionId || action.Type != "DROP" || !TryColumn(action.Payload, out var column))
            return Task.FromResult(false);

        var row = Array.FindLastIndex(state.Grid[column], cell => cell == 0);
        if (row < 0) return Task.FromResult(false);
        var token = state.PlayerOrder.IndexOf(connectionId) + 1;
        state.Grid[column][row] = token;
        state.LastMove = new FourInARowCell(column, row);
        state.MoveCount++;
        state.WinningCells = FindWinningCells(state.Grid, column, row, token);
        if (state.WinningCells.Count > 0) Finish(room, state, connectionId);
        else if (state.MoveCount == 42) { state.Draws++; Finish(room, state, string.Empty); }
        else state.CurrentPlayerId = state.PlayerOrder[token % 2];
        return Task.FromResult(true);
    }

    private static void Finish(Room room, FourInARowState state, string winnerId)
    {
        state.WinnerId = winnerId;
        state.Phase = FourInARowPhase.GameOver;
        state.CurrentPlayerId = string.Empty;
        foreach (var id in state.PlayerOrder)
        {
            var score = id == winnerId ? 1 : 0;
            room.RoundScores[id] = score;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score += score;
        }
        room.State = GameState.Finished;
        room.RoundEndTime = null;
    }

    private static bool TryColumn(JsonElement? payload, out int column)
    {
        column = -1;
        return payload is { ValueKind: JsonValueKind.Object } value &&
            value.TryGetProperty("column", out var property) && property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt32(out column) && column is >= 0 and < 7;
    }

    /// <summary>Every line of four or more through the new disc; one drop can complete two lines.</summary>
    private static List<FourInARowCell> FindWinningCells(int[][] grid, int column, int row, int token)
    {
        var winning = new List<FourInARowCell>();
        foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
        {
            var cells = new List<FourInARowCell> { new(column, row) };
            foreach (var sign in new[] { -1, 1 })
            {
                var x = column + dx * sign;
                var y = row + dy * sign;
                while (x is >= 0 and < 7 && y is >= 0 and < 6 && grid[x][y] == token)
                {
                    cells.Add(new(x, y));
                    x += dx * sign;
                    y += dy * sign;
                }
            }
            if (cells.Count >= 4) winning.AddRange(cells.Where(cell => !winning.Contains(cell)));
        }
        return winning;
    }

    // A match ends on a win/draw, never on a generic timer or score request.
    public override Task EndRound(Room room) => Task.CompletedTask;

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        state.PlayerOrder = state.PlayerOrder.Select(id => id == oldConnectionId ? newConnectionId : id).ToList();
        if (state.CurrentPlayerId == oldConnectionId) state.CurrentPlayerId = newConnectionId;
        if (state.WinnerId == oldConnectionId) state.WinnerId = newConnectionId;
        if (state.OpenerId == oldConnectionId) state.OpenerId = newConnectionId;
        if (room.RoundScores.Remove(oldConnectionId, out var score)) room.RoundScores[newConnectionId] = score;
    }
}

public record FourInARowCell(int Column, int Row);

public class FourInARowState
{
    public FourInARowPhase Phase { get; set; } = FourInARowPhase.Playing;
    // Column-major; row zero is the top of the board.
    public int[][] Grid { get; set; } = Enumerable.Range(0, 7).Select(_ => new int[6]).ToArray();
    public List<string> PlayerOrder { get; set; } = [];
    public string CurrentPlayerId { get; set; } = string.Empty;
    public string WinnerId { get; set; } = string.Empty;
    public int MoveCount { get; set; }
    public FourInARowCell? LastMove { get; set; }
    public List<FourInARowCell> WinningCells { get; set; } = [];
    /// <summary>Who moved first this match; the next rematch between the same seats starts with the other player.</summary>
    public string OpenerId { get; set; } = string.Empty;
    /// <summary>1 for a new pairing, then counts rematches between the same two seats.</summary>
    public int MatchNumber { get; set; } = 1;
    /// <summary>Drawn matches in this run of rematches; wins are each player's Score.</summary>
    public int Draws { get; set; }
    /// <summary>The match ended because the other player left and the winner claimed it.</summary>
    public bool WonByForfeit { get; set; }
}

public enum FourInARowPhase { Playing, GameOver }
