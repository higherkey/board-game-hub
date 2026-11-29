using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;

namespace BoardGameHub.Tests.Services.Games;

public class HotPotatoGameServiceTests
{
    private DateTime _now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private readonly HotPotatoGameService _service;

    public HotPotatoGameServiceTests()
    {
        _service = new HotPotatoGameService(() => _now, new Random(7));
    }

    private async Task<Room> Start(int players = 3, int potatoes = 5)
    {
        var room = new Room { State = GameState.Playing, GameType = GameType.HotPotato };
        room.Settings.TotalRounds = potatoes;
        room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", Score = 9 });
        await _service.StartRound(room, room.Settings);
        return room;
    }

    private static HotPotatoState State(Room room) => (HotPotatoState)room.GameData!;

    private Task<bool> Act(Room room, string type, string id) =>
        _service.HandleAction(room, new GameAction(type, JsonSerializer.SerializeToElement(new { })), id);

    private void Wait(double seconds) => _now = _now.AddSeconds(seconds);
    private void Wait(TimeSpan time) => _now = _now.Add(time);

    /** Start a game and get the first potato moving. */
    private async Task<Room> Passing(int players = 3, int potatoes = 5)
    {
        var room = await Start(players, potatoes);
        Wait(HotPotatoGameService.ReadyPause);
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Passing, State(room).Phase);
        return room;
    }

    [Fact]
    public async Task StartRound_SeatsHandsOnly_AndUsesRoundsAsPotatoes()
    {
        var room = await Start(players: 4, potatoes: 3);
        var state = State(room);

        Assert.Equal(new[] { "p1", "p2", "p3", "p4" }, state.PlayerOrder);
        Assert.Equal(HotPotatoPhase.Ready, state.Phase);
        Assert.Equal(3, state.TotalPotatoes);
        Assert.Equal(1, state.PotatoNumber);
        Assert.Contains(state.HolderId, state.PlayerOrder);
        Assert.All(room.Players.Where(p => !p.IsScreen), p => Assert.Equal(0, p.Score));
        Assert.Equal(0, room.Settings.TimerDurationSeconds);
    }

    [Fact]
    public async Task Ready_WaitsForItsPause_ThenLightsTheFuse()
    {
        var room = await Start();
        Assert.False(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Ready, State(room).Phase);

        Wait(3);
        Assert.True(await Act(room, "TICK", "p1"));
        Assert.Equal(HotPotatoPhase.Passing, State(room).Phase);
        Assert.Null(State(room).NextPotatoAt);
    }

    [Fact]
    public async Task Toss_OnlyTheHolderCanToss_AfterTheCatchDelay()
    {
        var room = await Passing();
        var state = State(room);
        var holder = state.HolderId;
        var other = state.PlayerOrder.First(id => id != holder);

        Assert.False(await Act(room, "TOSS", other));
        Assert.False(await Act(room, "TOSS", holder));

        Wait(HotPotatoGameService.CatchDelay);
        Assert.True(await Act(room, "TOSS", holder));
        Assert.NotEqual(holder, state.HolderId);
        Assert.Equal(holder, state.PreviousHolderId);
        Assert.Equal(1, state.TossId);
    }

    [Fact]
    public async Task Toss_WithThreeOrMore_NeverGoesStraightBack()
    {
        var room = await Passing(players: 3, potatoes: 1);
        var state = State(room);
        // Ten quick tosses fit inside the shortest fuse.
        for (var i = 0; i < 10; i++)
        {
            var thrower = state.HolderId;
            var previous = state.PreviousHolderId;
            Wait(0.7);
            Assert.True(await Act(room, "TOSS", thrower));
            Assert.Equal(HotPotatoPhase.Passing, state.Phase);
            Assert.NotEqual(thrower, state.HolderId);
            if (!string.IsNullOrEmpty(previous)) Assert.NotEqual(previous, state.HolderId);
        }
    }

    [Fact]
    public async Task Toss_WithTwoPlayers_GoesToTheOtherPlayer()
    {
        var room = await Passing(players: 2);
        var state = State(room);
        var holder = state.HolderId;
        Wait(1);
        Assert.True(await Act(room, "TOSS", holder));
        Wait(1);
        Assert.True(await Act(room, "TOSS", state.HolderId));
        Assert.Equal(holder, state.HolderId);
    }

    [Fact]
    public async Task Fuse_PopsOnTheHolder_AndEveryoneElseGetsAStar()
    {
        var room = await Passing(players: 3);
        var state = State(room);
        var holder = state.HolderId;

        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        Assert.True(await Act(room, "TICK", "screen"));

        Assert.Equal(HotPotatoPhase.Popped, state.Phase);
        Assert.Equal(holder, state.PoppedOnId);
        Assert.Equal(1, state.Splats[holder]);
        Assert.Equal(0, state.Stars[holder]);
        foreach (var id in state.PlayerOrder.Where(id => id != holder))
        {
            Assert.Equal(1, state.Stars[id]);
            Assert.Equal(1, room.Players.Single(p => p.ConnectionId == id).Score);
            Assert.Equal(1, room.RoundScores[id]);
        }
        Assert.Equal(GameState.Playing, room.State);
    }

    [Fact]
    public async Task Fuse_NeverPopsBeforeTheShortestFuse()
    {
        var room = await Passing();
        Wait(HotPotatoGameService.ShortestFuse.TotalSeconds - 0.5);
        await Act(room, "TICK", "screen");
        Assert.Equal(HotPotatoPhase.Passing, State(room).Phase);
    }

    [Fact]
    public async Task LateToss_PopsInTheHoldersHands()
    {
        var room = await Passing();
        var state = State(room);
        var holder = state.HolderId;

        Wait(HotPotatoGameService.LongestFuse.TotalSeconds + 1);
        Assert.True(await Act(room, "TOSS", holder));
        Assert.Equal(HotPotatoPhase.Popped, state.Phase);
        Assert.Equal(holder, state.PoppedOnId);
    }

    [Fact]
    public async Task Popped_WaitsForItsPause_ThenStartsTheNextPotato()
    {
        var room = await Passing();
        var state = State(room);
        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        await Act(room, "TICK", "screen");

        Wait(1);
        Assert.False(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Popped, state.Phase);

        Wait(HotPotatoGameService.PoppedPause.TotalSeconds);
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Passing, state.Phase);
        Assert.Equal(2, state.PotatoNumber);
        Assert.Equal(string.Empty, state.PreviousHolderId);
    }

    [Fact]
    public async Task LastPotato_EndsTheGame_WithTheMostStarsWinning()
    {
        var room = await Passing(players: 3, potatoes: 1);
        var state = State(room);
        var holder = state.HolderId;

        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        Assert.True(await Act(room, "TICK", "screen"));

        Assert.Equal(HotPotatoPhase.GameOver, state.Phase);
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        Assert.Equal(state.PlayerOrder.Where(id => id != holder), state.WinnerIds);

        // The room's lifecycle keeps the game's own ending.
        RoomLifecyclePolicy.Normalize(room);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);

        // Nothing moves after the end.
        Wait(30);
        Assert.False(await Act(room, "TICK", "screen"));
    }

    [Fact]
    public async Task Pause_StopsTheFuseBurning()
    {
        var room = await Passing();
        Wait(1);
        room.IsPaused = true;
        Assert.False(await Act(room, "TICK", "screen"));

        Wait(120);
        room.IsPaused = false;
        await Act(room, "TICK", "screen");
        Assert.Equal(HotPotatoPhase.Passing, State(room).Phase);

        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Popped, State(room).Phase);
    }

    [Fact]
    public async Task Pause_DuringThePopPause_DelaysTheNextPotato()
    {
        var room = await Passing();
        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        await Act(room, "TICK", "screen");
        var nextAt = State(room).NextPotatoAt;

        room.IsPaused = true;
        await Act(room, "TICK", "screen");
        Wait(60);
        room.IsPaused = false;
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Popped, State(room).Phase);
        Assert.Equal(nextAt!.Value.AddSeconds(60), State(room).NextPotatoAt);
    }

    [Fact]
    public void Heat_RisesAsTheFuseBurns()
    {
        var lit = _now;
        var state = new HotPotatoState { FuseLitAt = lit, FuseEndsAt = lit.AddSeconds(10) };
        Assert.Equal(0, HotPotatoGameService.HeatAt(state, lit.AddSeconds(4)));
        Assert.Equal(1, HotPotatoGameService.HeatAt(state, lit.AddSeconds(6)));
        Assert.Equal(2, HotPotatoGameService.HeatAt(state, lit.AddSeconds(8)));
        Assert.Equal(3, HotPotatoGameService.HeatAt(state, lit.AddSeconds(9.5)));
        Assert.Equal(0, HotPotatoGameService.HeatAt(new HotPotatoState(), lit));
    }

    [Fact]
    public async Task Tick_BroadcastsOnlyWhenTheHeatChanges()
    {
        var room = await Passing();
        int changes = 0, quiet = 0;
        while (State(room).Phase == HotPotatoPhase.Passing)
        {
            Wait(0.5);
            if (await Act(room, "TICK", "screen")) changes++;
            else quiet++;
        }
        // Three heat steps and the pop at most; every other tick changes nothing and sends nothing.
        Assert.InRange(changes, 1, 4);
        Assert.True(quiet >= 10);
        Assert.Equal(HotPotatoPhase.Popped, State(room).Phase);
    }

    [Fact]
    public async Task HolderDisconnects_PotatoMovesToSomeoneStillHere()
    {
        var room = await Passing();
        var state = State(room);
        var holder = state.HolderId;
        room.Players.Single(p => p.ConnectionId == holder).IsConnected = false;

        Assert.True(await Act(room, "TICK", "screen"));
        Assert.NotEqual(holder, state.HolderId);
        Assert.Contains(state.HolderId, state.PlayerOrder);
    }

    [Fact]
    public async Task Toss_SkipsDisconnectedPlayers()
    {
        var room = await Passing(players: 3);
        var state = State(room);
        var holder = state.HolderId;
        var gone = state.PlayerOrder.First(id => id != holder);
        room.Players.Single(p => p.ConnectionId == gone).IsConnected = false;

        Wait(1);
        Assert.True(await Act(room, "TOSS", holder));
        Assert.NotEqual(gone, state.HolderId);
        Assert.NotEqual(holder, state.HolderId);
    }

    [Fact]
    public async Task PlayersWhoJoinOrLeave_AreSeatedOrDropped()
    {
        var room = await Passing(players: 3);
        var state = State(room);
        room.Players.Add(new Player { ConnectionId = "p4", Name = "Late Larry" });
        var leaver = state.PlayerOrder.First(id => id != state.HolderId);
        room.Players.RemoveAll(p => p.ConnectionId == leaver);

        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Contains("p4", state.PlayerOrder);
        Assert.Equal("Late Larry", state.Names["p4"]);
        Assert.Equal(0, state.Stars["p4"]);
        Assert.DoesNotContain(leaver, state.PlayerOrder);
    }

    [Fact]
    public async Task UnknownActions_AndFinishedRooms_AreIgnored()
    {
        var room = await Start();
        Assert.False(await Act(room, "DANCE", "p1"));
        room.State = GameState.Lobby;
        Wait(10);
        Assert.False(await Act(room, "TICK", "p1"));
        room.GameData = null;
        Assert.False(await _service.HandleAction(room, new GameAction("TICK", null), "p1"));
    }

    [Fact]
    public async Task Fuse_IsNeverSentToScreens_AndARestoredGameLightsAFreshFuse()
    {
        var room = await Passing();
        var json = JsonSerializer.Serialize(State(room), RoomStateSerializer.GameOptions);
        Assert.DoesNotContain("fuse", json, StringComparison.OrdinalIgnoreCase);

        // Undo and restarts restore from JSON, which has no fuse: it must not pop straight away.
        room.GameData = JsonSerializer.Deserialize<JsonElement>(json);
        Wait(HotPotatoGameService.LongestFuse.TotalSeconds * 3);
        await Act(room, "TICK", "screen");
        Assert.Equal(HotPotatoPhase.Passing, State(room).Phase);

        Wait(HotPotatoGameService.LongestFuse.TotalSeconds);
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Equal(HotPotatoPhase.Popped, State(room).Phase);
    }

    [Fact]
    public async Task RebindPlayer_FollowsAReconnect()
    {
        var room = await Passing();
        var state = State(room);
        var holder = state.HolderId;
        state.PoppedOnId = holder;
        state.Stars[holder] = 2;
        room.RoundScores[holder] = 2;

        _service.RebindPlayer(room, holder, "fresh");

        Assert.Equal("fresh", state.HolderId);
        Assert.Equal("fresh", state.PoppedOnId);
        Assert.Contains("fresh", state.PlayerOrder);
        Assert.DoesNotContain(holder, state.PlayerOrder);
        Assert.Equal(2, state.Stars["fresh"]);
        Assert.Equal(2, room.RoundScores["fresh"]);
    }

    [Fact]
    public async Task EndRound_KeepsScoresInStep()
    {
        var room = await Passing();
        State(room).Stars["p1"] = 4;
        await _service.EndRound(room);
        Assert.Equal(4, room.Players.Single(p => p.ConnectionId == "p1").Score);
        Assert.Equal(GameType.HotPotato, _service.GameType);
    }
}
