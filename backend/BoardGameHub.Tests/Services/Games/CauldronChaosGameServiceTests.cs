using System.Text.Json;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BoardGameHub.Tests.Services.Games;

public class CauldronChaosGameServiceTests
{
    private readonly CauldronChaosGameService _service = new(null, new Random(7));

    private async Task<Room> Start(int hands = 2, bool table = true)
    {
        var room = new Room { Code = "CAUL", State = GameState.Playing, GameType = GameType.CauldronChaos };
        if (table) room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true, IsHost = true });
        for (var i = 1; i <= hands; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", IsHost = !table && i == 1 });
        await _service.StartRound(room, room.Settings);
        return room;
    }

    private static CauldronChaosState State(Room room) => (CauldronChaosState)room.GameData!;

    private Task<bool> Act(Room room, string id, string action, object? payload = null) =>
        _service.HandleAction(room, new GameAction(action, payload == null ? null : JsonSerializer.SerializeToElement(payload)), id);

    private async Task<Room> Brewing(int hands = 2, int pictures = 0, string preset = "Mixed")
    {
        var room = await Start(hands);
        (await Act(room, "screen", "SET_PRESET", new { preset })).Should().BeTrue();
        for (var i = 1; i <= pictures; i++) await Act(room, $"p{i}", "SET_READER", new { reads = false });
        (await Act(room, "screen", "BEGIN")).Should().BeTrue();
        return room;
    }

    /// <summary>The owner of the first open order sets its control exactly as asked.</summary>
    private async Task<bool> FinishAnOrder(Room room)
    {
        var order = State(room).Seats.First(s => s.Order != null).Order!;
        return await Act(room, order.OwnerId, "OPERATE", new { controlId = order.ControlId, value = order.TargetValue });
    }

    [Fact]
    public async Task StartRound_SeatsEveryHandInSetupAndTurnsOffTheRoomTimer()
    {
        var room = await Start(3);
        var state = State(room);
        state.Phase.Should().Be(CauldronPhase.Setup);
        state.Preset.Should().Be(CauldronPreset.Mixed);
        state.Seats.Select(s => s.PlayerId).Should().Equal("p1", "p2", "p3");
        state.Seats.Should().OnlyContain(s => s.ReadsText && !s.HasChosen);
        room.Settings.TimerDurationSeconds.Should().Be(0);
        room.Settings.TotalRounds.Should().Be(1);
    }

    [Fact]
    public async Task PlayAgain_KeepsEachPlayersReadingChoiceAndThePreset()
    {
        var room = await Start(2);
        await Act(room, "p2", "SET_READER", new { reads = false });
        await Act(room, "screen", "SET_PRESET", new { preset = "Pictures" });
        await _service.StartRound(room, room.Settings);
        var state = State(room);
        state.Preset.Should().Be(CauldronPreset.Pictures);
        state.Seats.Single(s => s.PlayerId == "p2").Should().Match<CauldronSeat>(s => !s.ReadsText && s.HasChosen);
    }

    [Fact]
    public async Task SetReader_OnlyHandsChooseAndOnlyInMixedSetup()
    {
        var room = await Start(2);
        (await Act(room, "p1", "SET_READER", new { reads = false })).Should().BeTrue();
        State(room).Seats[0].Should().Match<CauldronSeat>(s => !s.ReadsText && s.HasChosen);
        (await Act(room, "screen", "SET_READER", new { reads = false })).Should().BeFalse();
        (await Act(room, "p1", "SET_READER", new { reads = "no" })).Should().BeFalse();
        (await Act(room, "p1", "SET_READER")).Should().BeFalse();
        (await Act(room, "nobody", "SET_READER", new { reads = true })).Should().BeFalse();

        await Act(room, "screen", "SET_PRESET", new { preset = "Readers" });
        (await Act(room, "p2", "SET_READER", new { reads = false })).Should().BeFalse();
    }

    [Fact]
    public async Task SetReader_SeatsAHandThatJoinedDuringSetup()
    {
        var room = await Start(2);
        room.Players.Add(new Player { ConnectionId = "late", Name = "Late" });
        (await Act(room, "late", "SET_READER", new { reads = false })).Should().BeTrue();
        State(room).Seats.Should().Contain(s => s.PlayerId == "late" && !s.ReadsText);
    }

    [Fact]
    public async Task SetPreset_OnlyTheHostOrTableWithAKnownPreset()
    {
        var room = await Start(2);
        (await Act(room, "p1", "SET_PRESET", new { preset = "Readers" })).Should().BeFalse();
        (await Act(room, "screen", "SET_PRESET", new { preset = "Grownups" })).Should().BeFalse();
        (await Act(room, "screen", "SET_PRESET", new { preset = "7" })).Should().BeFalse();
        (await Act(room, "screen", "SET_PRESET", new { preset = 1 })).Should().BeFalse();
        (await Act(room, "screen", "SET_PRESET", new { preset = "pictures" })).Should().BeTrue();
        State(room).Preset.Should().Be(CauldronPreset.Pictures);
    }

    [Fact]
    public async Task Begin_NeedsTheHostAndTwoHands()
    {
        var lonely = await Start(1);
        (await Act(lonely, "screen", "BEGIN")).Should().BeFalse();

        var room = await Start(2, table: false);
        (await Act(room, "p2", "BEGIN")).Should().BeFalse();
        (await Act(room, "p1", "BEGIN")).Should().BeTrue();
        State(room).Phase.Should().Be(CauldronPhase.Brewing);
        (await Act(room, "p1", "BEGIN")).Should().BeFalse();
    }

    [Fact]
    public async Task AllReaders_GetNamedControlsAndOrdersForOtherPanels()
    {
        var room = await Brewing(3, preset: "Readers");
        var state = State(room);
        state.Level.Should().Be(1);
        state.Target.Should().Be(9);
        foreach (var seat in state.Seats)
        {
            seat.Controls.Should().HaveCount(6);
            seat.Controls.Should().NotContain(c => c.Kind == CauldronControlKind.Picture);
            seat.Controls.Should().OnlyContain(c => c.Label.Contains(' '));
            seat.Order.Should().NotBeNull();
            seat.Order!.OwnerId.Should().NotBe(seat.PlayerId);
            seat.Order.Seconds.Should().Be(CauldronRules.ReaderSeconds(1));
            seat.Order.IsPictureOrder.Should().BeFalse();
        }
        state.Seats.SelectMany(s => s.Controls).Select(c => c.Label).Should().OnlyHaveUniqueItems();
        state.Seats.Select(s => s.Order!.ControlId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Mixed_PicturePlayersGetPicturePanelsAndOnlyPictureOrders()
    {
        var room = await Brewing(4, pictures: 2);
        var state = State(room);
        var kids = state.Seats.Where(s => !s.ReadsText).ToList();
        var readers = state.Seats.Where(s => s.ReadsText).ToList();
        kids.Should().HaveCount(2);
        foreach (var kid in kids)
        {
            kid.Controls.Should().HaveCount(5).And.OnlyContain(c => c.Kind == CauldronControlKind.Picture && c.Emoji != "");
            kid.Order!.Kind.Should().Be(CauldronControlKind.Picture);
            kid.Order.IsPictureOrder.Should().BeTrue();
            kid.Order.Seconds.Should().Be(CauldronRules.PictureSeconds(1));
            kid.Order.OwnerId.Should().NotBe(kid.PlayerId);
        }
        foreach (var reader in readers)
        {
            reader.Controls.Should().HaveCount(6);
            reader.Controls.Count(c => c.Kind == CauldronControlKind.Picture).Should().Be(3);
        }
        state.Seats.SelectMany(s => s.Controls).Where(c => c.Kind == CauldronControlKind.Picture)
            .Select(c => c.Emoji).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task TwoPlayers_OneReadingOnePictures_BothGetBigPanels()
    {
        var room = await Brewing(2, pictures: 1);
        var state = State(room);
        var kid = state.Seats.Single(s => !s.ReadsText);
        var reader = state.Seats.Single(s => s.ReadsText);
        kid.Controls.Should().HaveCount(6);
        reader.Controls.Should().HaveCount(7);
        // The picture player has three different pictures to call for on the reader's panel, not just one.
        reader.Controls.Count(c => c.Kind == CauldronControlKind.Picture).Should().Be(3);
        reader.Controls.Count(c => c.Kind != CauldronControlKind.Picture).Should().Be(4);
        kid.Order!.OwnerId.Should().Be(reader.PlayerId);
    }

    [Fact]
    public async Task BigGroups_GetSmallerPanels()
    {
        var readers = State(await Brewing(8, preset: "Readers"));
        readers.Seats.Should().OnlyContain(s => s.Controls.Count == 4);
        var kids = State(await Brewing(8, preset: "Pictures"));
        kids.Seats.Should().OnlyContain(s => s.Controls.Count == 3);
        kids.Seats.SelectMany(s => s.Controls).Select(c => c.Emoji).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(2, 7, 6)]
    [InlineData(3, 6, 5)]
    [InlineData(4, 6, 5)]
    [InlineData(6, 5, 4)]
    [InlineData(8, 4, 3)]
    [InlineData(12, 4, 3)]
    public void PanelSizes_ShrinkAsTheGroupGrows(int hands, int readerControls, int pictureControls)
    {
        CauldronRules.ReaderControls(hands).Should().Be(readerControls);
        CauldronRules.PictureControls(hands).Should().Be(pictureControls);
    }

    [Theory]
    [InlineData(2, 1, 1, 3)]
    [InlineData(3, 1, 2, 3)]
    [InlineData(3, 2, 1, 2)]
    [InlineData(4, 2, 2, 3)]
    [InlineData(10, 9, 1, 1)]
    [InlineData(12, 6, 6, 2)]
    [InlineData(4, 4, 0, 0)]
    [InlineData(4, 0, 4, 0)]
    public void ReaderPictureTiles_GiveEachPicturePlayerAFewToCall(int hands, int readers, int pictures, int expected)
    {
        CauldronRules.ReaderPictureTiles(hands, readers, pictures).Should().Be(expected);
    }

    [Fact]
    public async Task PicturesPreset_MakesEveryoneAPicturePlayer()
    {
        var room = await Brewing(3, preset: "Pictures");
        State(room).Seats.Should().OnlyContain(s => !s.ReadsText && s.Controls.All(c => c.Kind == CauldronControlKind.Picture));
    }

    [Fact]
    public async Task Operate_FinishingAnOrderFillsTheCauldronAndDealsANewOrder()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        var caller = state.Seats.First();
        var oldOrder = caller.Order!;
        (await Act(room, oldOrder.OwnerId, "OPERATE", new { controlId = oldOrder.ControlId, value = oldOrder.TargetValue })).Should().BeTrue();
        state.Progress.Should().Be(1);
        state.Completed.Should().Be(1);
        caller.Order.Should().NotBeNull();
        caller.Order!.Id.Should().NotBe(oldOrder.Id);
    }

    [Fact]
    public async Task Operate_RejectsOtherPanelsUnknownControlsAndBadValues()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        var mine = state.Seats.Single(s => s.PlayerId == "p1");
        var theirs = state.Seats.Single(s => s.PlayerId == "p2").Controls[0];
        (await Act(room, "p1", "OPERATE", new { controlId = theirs.Id })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE", new { controlId = "nope" })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE", new { controlId = 3 })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE")).Should().BeFalse();

        var dial = mine.Controls.First(c => c.Kind == CauldronControlKind.Dial);
        (await Act(room, "p1", "OPERATE", new { controlId = dial.Id })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE", new { controlId = dial.Id, value = 9 })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE", new { controlId = dial.Id, value = dial.Value })).Should().BeFalse();

        var toggle = mine.Controls.First(c => c.Kind == CauldronControlKind.Switch);
        (await Act(room, "p1", "OPERATE", new { controlId = toggle.Id, value = toggle.Value })).Should().BeFalse();
        (await Act(room, "p1", "OPERATE", new { controlId = toggle.Id, value = 2 })).Should().BeFalse();
    }

    [Fact]
    public async Task Operate_SwitchesToggleAndDialsMoveEvenWithoutAnOrder()
    {
        var room = await Brewing(2, preset: "Readers");
        var mine = State(room).Seats.Single(s => s.PlayerId == "p1");
        var toggle = mine.Controls.First(c => c.Kind == CauldronControlKind.Switch);
        var before = toggle.Value;
        (await Act(room, "p1", "OPERATE", new { controlId = toggle.Id })).Should().BeTrue();
        toggle.Value.Should().Be(1 - before);
        var dial = mine.Controls.First(c => c.Kind == CauldronControlKind.Dial);
        var next = (dial.Value + 1) % (CauldronRules.DialMax + 1);
        (await Act(room, "p1", "OPERATE", new { controlId = dial.Id, value = next })).Should().BeTrue();
        dial.Value.Should().Be(next);
    }

    [Fact]
    public async Task Operate_IsIgnoredOutsideBrewingOrWhilePaused()
    {
        var room = await Start(2);
        (await Act(room, "p1", "OPERATE", new { controlId = "c1" })).Should().BeFalse();
        (await Act(room, "p1", "DANCE")).Should().BeFalse();
        room.IsPaused = true;
        (await Act(room, "screen", "BEGIN")).Should().BeFalse();
    }

    [Fact]
    public async Task Tick_AMissShakesTheCauldronAndDealsAFreshOrder()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        var later = state.Seats[0].Order!.ExpiresAt.AddSeconds(1);
        _service.Tick(room, state, later).Should().BeTrue();
        state.Missed.Should().Be(2);
        state.Stability.Should().Be(CauldronRules.MaxStability - 2);
        state.Seats.Should().OnlyContain(s => s.Order != null && s.Order.ExpiresAt > later);
        _service.Tick(room, state, later).Should().BeFalse();
    }

    [Fact]
    public async Task Tick_EveryoneReadsBoilsOverAtZeroStability()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        var now = DateTime.UtcNow;
        for (var i = 0; i < 10 && state.Phase == CauldronPhase.Brewing; i++)
        {
            now = state.Seats.Where(s => s.Order != null).Max(s => s.Order!.ExpiresAt).AddSeconds(1);
            _service.Tick(room, state, now);
        }
        state.Phase.Should().Be(CauldronPhase.GameOver);
        state.BoiledOver.Should().BeTrue();
        state.Stability.Should().Be(0);
        room.State.Should().Be(GameState.Finished);
        RoomLifecyclePolicy.GetState(room).ResultPhase.Should().Be(ResultPhase.GameOver);
    }

    [Fact]
    public async Task Tick_MixedGamesNeverBoilOver()
    {
        var room = await Brewing(2, pictures: 1);
        var state = State(room);
        for (var i = 0; i < 20; i++)
            _service.Tick(room, state, state.Seats.Max(s => s.Order!.ExpiresAt).AddSeconds(1));
        state.Phase.Should().Be(CauldronPhase.Brewing);
        state.Stability.Should().Be(1);
    }

    [Fact]
    public async Task Tick_RefillsASeatThatHadNothingToCall()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        state.Seats[0].Order = null;
        _service.Tick(room, state, DateTime.UtcNow).Should().BeTrue();
        state.Seats[0].Order.Should().NotBeNull();
    }

    [Fact]
    public async Task IssueOrder_FallsBackToTheirOwnPanelWhenOthersAreGone()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        room.Players.Single(p => p.ConnectionId == "p2").IsConnected = false;
        var seat = state.Seats.Single(s => s.PlayerId == "p1");
        _service.IssueOrder(room, state, seat, DateTime.UtcNow);
        seat.Order!.OwnerId.Should().Be("p1");
    }

    [Fact]
    public async Task Levels_ClearIntoABreakThenAHarderLevel()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        while (state.Phase == CauldronPhase.Brewing) (await FinishAnOrder(room)).Should().BeTrue();
        state.Phase.Should().Be(CauldronPhase.LevelUp);
        state.LevelsCleared.Should().Be(1);
        state.Seats.Should().OnlyContain(s => s.Order == null);

        _service.Tick(room, state, DateTime.UtcNow).Should().BeFalse();
        _service.Tick(room, state, state.LevelUpUntil!.Value).Should().BeTrue();
        state.Phase.Should().Be(CauldronPhase.Brewing);
        state.Level.Should().Be(2);
        state.Progress.Should().Be(0);
        state.Seats.Should().OnlyContain(s => s.Order!.Seconds == CauldronRules.ReaderSeconds(2));
        CauldronRules.ReaderSeconds(2).Should().BeLessThan(CauldronRules.ReaderSeconds(1));
    }

    [Fact]
    public async Task Levels_MixedGamesCelebrateAfterThreeLevels()
    {
        var room = await Brewing(2, pictures: 1);
        var state = State(room);
        for (var level = 1; level <= CauldronRules.FriendlyLevels; level++)
        {
            while (state.Phase == CauldronPhase.Brewing) (await FinishAnOrder(room)).Should().BeTrue();
            if (state.Phase == CauldronPhase.LevelUp) _service.Tick(room, state, state.LevelUpUntil!.Value);
        }
        state.Phase.Should().Be(CauldronPhase.GameOver);
        state.BoiledOver.Should().BeFalse();
        room.State.Should().Be(GameState.Finished);
        room.Players.Where(p => !p.IsScreen).Should().OnlyContain(p => p.Score == CauldronRules.FriendlyLevels);
        room.RoundScores.Should().HaveCount(2);
    }

    [Fact]
    public async Task StartLevel_DealsInHandsWhoJoinedAndDropsHandsWhoLeft()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        room.Players.RemoveAll(p => p.ConnectionId == "p2");
        room.Players.Add(new Player { ConnectionId = "p3", Name = "New" });
        _service.StartLevel(room, state, 2, DateTime.UtcNow);
        state.Seats.Select(s => s.PlayerId).Should().Equal("p1", "p3");
    }

    [Fact]
    public async Task Rebind_MovesTheSeatOrdersAndScores()
    {
        var room = await Brewing(2, preset: "Readers");
        var state = State(room);
        room.RoundScores["p2"] = 3;
        _service.RebindPlayer(room, "p2", "p2b");
        state.Seats.Should().Contain(s => s.PlayerId == "p2b").And.NotContain(s => s.PlayerId == "p2");
        state.Seats.Single(s => s.PlayerId == "p1").Order!.OwnerId.Should().Be("p2b");
        room.RoundScores.Should().ContainKey("p2b").And.NotContainKey("p2");
        _service.RebindPlayer(new Room(), "a", "b");
    }

    [Fact]
    public async Task State_RoundTripsThroughTheRoomSerializer()
    {
        var room = await Brewing(3, pictures: 1);
        var json = JsonSerializer.SerializeToElement(room.GameData, RoomStateSerializer.GameOptions);
        json.GetProperty("phase").GetString().Should().Be("Brewing");
        var copy = (CauldronChaosState)_service.DeserializeState(json);
        copy.Seats.Should().HaveCount(3);
        copy.Seats[0].Order!.ControlId.Should().Be(State(room).Seats[0].Order!.ControlId);
    }

    private static (ServiceProvider Provider, GameStateManager Manager) TickerDependencies(Room room) =>
        TickerDependencies(room, new Mock<IRoomService>());

    private static (ServiceProvider Provider, GameStateManager Manager) TickerDependencies(Room room, Mock<IRoomService> rooms)
    {
        rooms.Setup(r => r.GetRoom(room.Code)).Returns(room);
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(Mock.Of<IClientProxy>());
        var hub = new Mock<IHubContext<GameHub>>();
        hub.Setup(h => h.Clients).Returns(clients.Object);
        var manager = new GameStateManager(hub.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(rooms.Object);
        services.AddSingleton(manager);
        return (services.BuildServiceProvider(), manager);
    }

    [Fact]
    public async Task TickRoom_ExpiresOrdersUnderTheLockAndStopsWhenTheGameEnds()
    {
        var room = await Brewing(2, preset: "Readers");
        var (provider, manager) = TickerDependencies(room);
        using (provider)
        using (manager)
        {
            var ticker = new CauldronChaosGameService(provider, new Random(3));
            manager.TrackRoom(room);
            await manager.ProcessRoomUpdateAsync(room.Code);
            var state = State(room);
            foreach (var seat in state.Seats) seat.Order!.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);

            (await ticker.TickRoomAsync(room.Code)).Should().BeTrue();
            state.Missed.Should().Be(2);
            room.DirtyMembers.Should().NotBeEmpty();

            room.IsPaused = true;
            (await ticker.TickRoomAsync(room.Code)).Should().BeTrue();
            room.IsPaused = false;

            state.Stability = 1;
            foreach (var seat in state.Seats) seat.Order!.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            (await ticker.TickRoomAsync(room.Code)).Should().BeFalse();
            room.State.Should().Be(GameState.Finished);
            (await ticker.TickRoomAsync(room.Code)).Should().BeFalse();
            (await ticker.TickRoomAsync("GONE")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task TickRoom_BoilOverRecordsHistoryOnce()
    {
        var room = await Brewing(2, preset: "Readers");
        room.CurrentGameId = Guid.NewGuid().ToString("N");
        room.GameStartedAt = DateTime.UtcNow.AddMinutes(-1);
        var rooms = new Mock<IRoomService>();
        var (provider, manager) = TickerDependencies(room, rooms);
        using (provider)
        using (manager)
        {
            var ticker = new CauldronChaosGameService(provider, new Random(3));
            manager.TrackRoom(room);
            var state = State(room);
            state.Stability = 1;
            foreach (var seat in state.Seats) seat.Order!.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);

            (await ticker.TickRoomAsync(room.Code)).Should().BeFalse();
            (await ticker.TickRoomAsync(room.Code)).Should().BeFalse();
            await manager.ProcessRoomUpdateAsync(room.Code);

            room.ResultPhase.Should().Be(ResultPhase.GameOver);
            room.PendingGameCompletions.Should().ContainSingle();
            room.PendingGameCompletions.Single().RoomCode.Should().Be(room.Code);
            room.PendingGameCompletions.Single().GameType.Should().Be(nameof(GameType.CauldronChaos));
        }
    }

    [Fact]
    public async Task Ticker_RunsInTheBackgroundOnceBrewingStarts()
    {
        var room = await Start(2);
        var (provider, manager) = TickerDependencies(room);
        using (provider)
        using (manager)
        {
            var ticker = new CauldronChaosGameService(provider, new Random(3)) { TickInterval = TimeSpan.FromMilliseconds(10) };
            await ticker.StartRound(room, room.Settings);
            await ticker.HandleAction(room, new GameAction("SET_PRESET", JsonSerializer.SerializeToElement(new { preset = "Readers" })), "screen");
            await ticker.HandleAction(room, new GameAction("BEGIN", null), "screen");
            var state = State(room);
            await room.StateLock.WaitAsync();
            state.Stability = 1;
            foreach (var seat in state.Seats) seat.Order!.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            room.StateLock.Release();

            for (var i = 0; i < 200 && room.State == GameState.Playing; i++) await Task.Delay(10);
            room.State.Should().Be(GameState.Finished);
            state.BoiledOver.Should().BeTrue();
        }
    }

    [Fact]
    public async Task TickRoom_WithoutServicesDoesNothing()
    {
        (await _service.TickRoomAsync("CAUL")).Should().BeFalse();
        await _service.EndRound(new Room());
        _service.GameType.Should().Be(GameType.CauldronChaos);
    }
}
