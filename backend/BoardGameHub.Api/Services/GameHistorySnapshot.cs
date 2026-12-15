using System.Collections.Immutable;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

public static class GameHistorySnapshot
{
    public static bool IsGameOver(Room room) =>
        room.State == GameState.Finished && room.ResultPhase == ResultPhase.GameOver;

    public static bool IsBetweenRounds(Room room) =>
        room.State == GameState.Finished && room.RoundNumber > 0 &&
        RoomLifecyclePolicy.GetState(room).ResultPhase == ResultPhase.RoundResults;

    // Caller holds StateLock. The completion is detached from Room and its players.
    public static GameCompletionSnapshot? Capture(Room room, DateTime? completedAt = null)
    {
        if (room.CurrentGameId == null || room.LastCapturedGameId == room.CurrentGameId) return null;

        var id = room.CurrentGameId;
        var completion = new GameCompletionSnapshot(
            id,
            room.Code,
            room.GameType.ToString(),
            room.IsPublic,
            room.GameStartedAt ?? room.CreatedAt,
            completedAt ?? DateTime.UtcNow,
            room.Players.Select(p => new GameCompletionPlayerSnapshot(p.Name, p.UserId, p.Score, p.IsScreen)).ToImmutableArray());

        room.LastCapturedGameId = id;
        if (room.PendingGameCompletions.All(item => item.Id != id))
            room.PendingGameCompletions.Add(completion);
        return completion;
    }

    public static void EnsureIdentity(Room room)
    {
        if (room.CurrentGameId != null) return;
        room.CurrentGameId = Guid.NewGuid().ToString("N");
        room.GameStartedAt = room.RoundStartTime ?? DateTime.UtcNow;
    }
}
