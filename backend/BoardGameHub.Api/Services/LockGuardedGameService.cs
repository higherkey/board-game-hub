using BoardGameHub.Api.Models;
using System.Text.Json;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Wraps a game service so that every state-changing call checks the room's <see cref="Room.StateLock"/> is held (#115).
/// RoomService keeps owning the lock, because it does more than the game call under it (undo snapshots, lifecycle,
/// dirty tracking); this guard only makes a forgotten lock loud instead of a silent race.
/// </summary>
public sealed class LockGuardedGameService : IGameService
{
    /// <summary>AppContext switch the test project turns on, so a missing lock fails the build's tests.</summary>
    public const string StrictSwitch = "BoardGameHub.StrictStateLock";

    private readonly ILogger _logger;

    public LockGuardedGameService(IGameService inner, ILogger logger)
    {
        Inner = inner;
        _logger = logger;
    }

    /// <summary>The wrapped service, for callers that need its concrete type.</summary>
    public IGameService Inner { get; }

    /// <summary>Throw on a violation (tests and Development); otherwise log an error and carry on.</summary>
    public static bool Strict =>
        (AppContext.TryGetSwitch(StrictSwitch, out var strict) && strict) ||
        string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase);

    public GameType GameType => Inner.GameType;
    public int RoundLeadInSeconds => Inner.RoundLeadInSeconds;

    public Task StartRound(Room room, GameSettings settings)
    {
        EnsureLockHeld(room, nameof(StartRound));
        return Inner.StartRound(room, settings);
    }

    public Task CalculateScores(Room room)
    {
        EnsureLockHeld(room, nameof(CalculateScores));
        return Inner.CalculateScores(room);
    }

    public Task EndRound(Room room)
    {
        EnsureLockHeld(room, nameof(EndRound));
        return Inner.EndRound(room);
    }

    public Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        EnsureLockHeld(room, nameof(HandleAction));
        return Inner.HandleAction(room, action, connectionId);
    }

    public object DeserializeState(JsonElement json) => Inner.DeserializeState(json);

    // Rebinding also runs on detached undo snapshots, which have their own unshared lock, so it isn't guarded.
    public void RebindPlayer(Room room, string oldConnectionId, string newConnectionId) =>
        Inner.RebindPlayer(room, oldConnectionId, newConnectionId);

    private void EnsureLockHeld(Room room, string call)
    {
        // SemaphoreSlim has no owner, so this proves someone holds the lock, which is what catches a forgotten one.
        if (room.StateLock.CurrentCount != 0)
        {
            _logger.LogError("{Game}.{Call} ran for room {Code} without its StateLock held", GameType, call, room.Code);
            if (Strict)
                throw new InvalidOperationException($"{GameType}.{call} must run with room {room.Code}'s StateLock held.");
        }
    }
}
