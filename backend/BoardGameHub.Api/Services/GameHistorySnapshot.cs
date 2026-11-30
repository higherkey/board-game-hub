using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Helpers for recording each game to history exactly once, when it ends (#238).
/// </summary>
public static class GameHistorySnapshot
{
    /// <summary>True once the whole game is over, not just a round.</summary>
    public static bool IsGameOver(Room room) =>
        room.State == GameState.Finished && room.ResultPhase == ResultPhase.GameOver;

    public static bool IsBetweenRounds(Room room) =>
        room.State == GameState.Finished && room.RoundNumber > 0 &&
        RoomLifecyclePolicy.GetState(room).ResultPhase == ResultPhase.RoundResults;

    /// <summary>
    /// Copies the fields history needs. The caller must hold the room's StateLock,
    /// so the scores are the ones at the moment the game ended.
    /// </summary>
    public static Room Capture(Room room)
    {
        var snapshot = new Room { Code = room.Code, GameType = room.GameType, IsPublic = room.IsPublic };
        foreach (var player in room.Players)
        {
            snapshot.Players.Add(new Player
            {
                Name = player.Name,
                Score = player.Score,
                UserId = player.UserId,
                IsScreen = player.IsScreen,
                ConnectionId = player.ConnectionId
            });
        }
        return snapshot;
    }
}
