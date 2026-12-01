using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services.Games;

/// <summary>
/// Hot Potato: tap to toss a ticking potato to someone else before it pops. Built for mixed ages,
/// so there is nothing to read and nobody is ever out: when the potato pops, everyone else gets a star.
/// The server owns the secret fuse. Screens send TICK so the server can pop it on time,
/// because the platform has no server-side timers. RoomService owns the state lock.
/// </summary>
public class HotPotatoGameService : BaseGameService<HotPotatoState>
{
    public static readonly TimeSpan ReadyPause = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PoppedPause = TimeSpan.FromSeconds(4);
    /// <summary>A just-caught potato can't be tossed straight away, so a toss never lands as a double tap.</summary>
    public static readonly TimeSpan CatchDelay = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan ShortestFuse = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan LongestFuse = TimeSpan.FromSeconds(20);

    private readonly Func<DateTime> _now;
    private readonly Random _random;

    public HotPotatoGameService() : this(() => DateTime.UtcNow, Random.Shared) { }

    internal HotPotatoGameService(Func<DateTime> now, Random random)
    {
        _now = now;
        _random = random;
    }

    public override GameType GameType => GameType.HotPotato;

    public override Task StartRound(Room room, GameSettings settings)
    {
        var now = _now();
        var hands = room.Players.Where(p => !p.IsScreen).ToList();
        var state = new HotPotatoState
        {
            // The room's Rounds setting is the number of potatoes in a game.
            TotalPotatoes = Math.Clamp(settings.TotalRounds, GameSettings.MinTotalRounds, GameSettings.MaxTotalRounds),
            NextPotatoAt = now + ReadyPause
        };
        foreach (var player in hands)
        {
            state.PlayerOrder.Add(player.ConnectionId);
            state.Names[player.ConnectionId] = player.Name;
            state.Stars[player.ConnectionId] = 0;
            state.Splats[player.ConnectionId] = 0;
            player.Score = 0;
        }
        state.HolderId = PickConnected(room, state, exclude: null) ?? string.Empty;
        room.GameData = state;
        room.RoundScores.Clear();
        SyncScores(room, state);
        // The fuse is the only clock. A room timer would show a countdown and spoil the surprise.
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing || state.Phase == HotPotatoPhase.GameOver)
            return Task.FromResult(false);

        var now = _now();
        if (room.IsPaused)
        {
            // Remember when the pause began, so the fuse does not burn while the room is paused.
            state.PausedAt ??= now;
            return Task.FromResult(false);
        }

        var changed = Resume(state, now);
        changed |= Reconcile(room, state);
        changed |= Advance(room, state, now);
        // TICK only moves the clock on. TOSS does too, so a toss that comes too late pops in the holder's hands.
        if (action.Type == "TOSS")
            changed |= Toss(room, state, connectionId, now);
        return Task.FromResult(changed);
    }

    /// <summary>Shift every server clock by the length of a pause that has just ended.</summary>
    private static bool Resume(HotPotatoState state, DateTime now)
    {
        if (state.PausedAt is not { } pausedAt) return false;
        var paused = now - pausedAt;
        state.PausedAt = null;
        if (paused <= TimeSpan.Zero) return false;
        state.FuseLitAt += paused;
        state.FuseEndsAt += paused;
        state.HeldSince += paused;
        state.NextPotatoAt += paused;
        return state.NextPotatoAt != null;
    }

    /// <summary>Seat Hands that joined mid-game, drop ones that left, and never leave the potato with someone who is gone.</summary>
    private bool Reconcile(Room room, HotPotatoState state)
    {
        var changed = false;
        var hands = room.Players.Where(p => !p.IsScreen).ToList();
        foreach (var player in hands)
        {
            if (!state.PlayerOrder.Contains(player.ConnectionId))
            {
                state.PlayerOrder.Add(player.ConnectionId);
                state.Stars.TryAdd(player.ConnectionId, 0);
                state.Splats.TryAdd(player.ConnectionId, 0);
                changed = true;
            }
            if (state.Names.GetValueOrDefault(player.ConnectionId) != player.Name)
            {
                state.Names[player.ConnectionId] = player.Name;
                changed = true;
            }
        }
        changed |= state.PlayerOrder.RemoveAll(id => hands.All(p => p.ConnectionId != id)) > 0;

        if ((state.Phase is HotPotatoPhase.Passing or HotPotatoPhase.Ready) && !IsConnectedHand(room, state.HolderId))
        {
            var next = PickConnected(room, state, exclude: state.HolderId);
            if (next != null)
            {
                state.PreviousHolderId = state.HolderId;
                state.HolderId = next;
                state.HeldSince = _now();
                state.TossId++;
                changed = true;
            }
        }
        if (changed) SyncScores(room, state);
        return changed;
    }

    private bool Advance(Room room, HotPotatoState state, DateTime now)
    {
        switch (state.Phase)
        {
            case HotPotatoPhase.Ready:
                if (state.NextPotatoAt is { } readyEnds && now < readyEnds) return false;
                LightFuse(room, state, now);
                return true;
            case HotPotatoPhase.Passing:
                // A restored room (undo or restart) has no fuse: light a fresh one rather than pop at once.
                if (state.FuseEndsAt == null || state.FuseLitAt == null)
                {
                    state.FuseLitAt = now;
                    state.FuseEndsAt = now + FuseLength();
                    state.HeldSince ??= now;
                }
                if (now >= state.FuseEndsAt)
                {
                    Pop(room, state, now);
                    return true;
                }
                var heat = HeatAt(state, now);
                if (heat == state.Heat) return false;
                state.Heat = heat;
                return true;
            case HotPotatoPhase.Popped:
                if (state.NextPotatoAt is { } poppedEnds && now < poppedEnds) return false;
                state.PotatoNumber++;
                state.PreviousHolderId = string.Empty;
                state.HolderId = PickConnected(room, state, exclude: null) ?? string.Empty;
                LightFuse(room, state, now);
                return true;
            default:
                return false;
        }
    }

    private void LightFuse(Room room, HotPotatoState state, DateTime now)
    {
        if (!IsConnectedHand(room, state.HolderId))
            state.HolderId = PickConnected(room, state, exclude: null) ?? string.Empty;
        state.Phase = HotPotatoPhase.Passing;
        state.NextPotatoAt = null;
        state.Heat = 0;
        state.FuseLitAt = now;
        state.FuseEndsAt = now + FuseLength();
        state.HeldSince = now;
    }

    private TimeSpan FuseLength() =>
        ShortestFuse + TimeSpan.FromMilliseconds(_random.NextDouble() * (LongestFuse - ShortestFuse).TotalMilliseconds);

    internal static int HeatAt(HotPotatoState state, DateTime now)
    {
        if (state.FuseLitAt is not { } lit || state.FuseEndsAt is not { } ends || ends <= lit) return 0;
        var burnt = (now - lit) / (ends - lit);
        return burnt switch
        {
            < 0.5 => 0,
            < 0.75 => 1,
            < 0.9 => 2,
            _ => 3
        };
    }

    private void Pop(Room room, HotPotatoState state, DateTime now)
    {
        var holder = state.HolderId;
        if (!string.IsNullOrEmpty(holder))
        {
            state.Splats[holder] = state.Splats.GetValueOrDefault(holder) + 1;
            foreach (var id in state.PlayerOrder.Where(id => id != holder))
                state.Stars[id] = state.Stars.GetValueOrDefault(id) + 1;
        }
        state.PoppedOnId = holder;
        state.Heat = 0;
        state.FuseLitAt = null;
        state.FuseEndsAt = null;
        state.HeldSince = null;
        SyncScores(room, state);

        if (state.PotatoNumber >= state.TotalPotatoes)
        {
            state.Phase = HotPotatoPhase.GameOver;
            state.NextPotatoAt = null;
            var best = state.PlayerOrder.Count == 0 ? 0 : state.PlayerOrder.Max(id => state.Stars.GetValueOrDefault(id));
            state.WinnerIds = state.PlayerOrder.Where(id => state.Stars.GetValueOrDefault(id) == best).ToList();
            // The game decides when it is over, not the room's round count.
            room.State = GameState.Finished;
            room.ResultPhase = ResultPhase.GameOver;
            room.RoundEndTime = null;
            return;
        }
        state.Phase = HotPotatoPhase.Popped;
        state.NextPotatoAt = now + PoppedPause;
    }

    private bool Toss(Room room, HotPotatoState state, string connectionId, DateTime now)
    {
        if (state.Phase != HotPotatoPhase.Passing || state.HolderId != connectionId) return false;
        if (state.HeldSince is { } caught && now - caught < CatchDelay) return false;

        var targets = state.PlayerOrder.Where(id => id != connectionId && IsConnectedHand(room, id)).ToList();
        // With three or more players, never straight back to whoever just threw it.
        if (targets.Count > 1) targets.Remove(state.PreviousHolderId);
        if (targets.Count == 0) return false;

        state.PreviousHolderId = connectionId;
        state.HolderId = targets[_random.Next(targets.Count)];
        state.HeldSince = now;
        state.TossId++;
        return true;
    }

    private string? PickConnected(Room room, HotPotatoState state, string? exclude)
    {
        var candidates = state.PlayerOrder.Where(id => id != exclude && IsConnectedHand(room, id)).ToList();
        return candidates.Count == 0 ? null : candidates[_random.Next(candidates.Count)];
    }

    private static bool IsConnectedHand(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) &&
        room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    private static void SyncScores(Room room, HotPotatoState state)
    {
        foreach (var id in state.PlayerOrder)
        {
            var stars = state.Stars.GetValueOrDefault(id);
            room.RoundScores[id] = stars;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score = stars;
        }
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    // The potatoes, not a timer or a generic end-round request, decide when the game is over.
    public override Task EndRound(Room room) => CalculateScores(room);

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
        state.WinnerIds.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        state.Stars.RebindKey(oldConnectionId, newConnectionId);
        state.Splats.RebindKey(oldConnectionId, newConnectionId);
        if (state.HolderId == oldConnectionId) state.HolderId = newConnectionId;
        if (state.PreviousHolderId == oldConnectionId) state.PreviousHolderId = newConnectionId;
        if (state.PoppedOnId == oldConnectionId) state.PoppedOnId = newConnectionId;
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}
