using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;
using FluentAssertions;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class AnimalSoundsGameServiceTests
{
    private readonly AnimalSoundsGameService _sut = new(new Random(7));

    private static Room NewRoom(int hands, bool withScreen = false)
    {
        var players = Enumerable.Range(1, hands).Select(i => new Player { ConnectionId = $"p{i}", Name = $"P{i}" }).ToList();
        if (withScreen) players.Insert(0, new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });
        return new Room { Code = "ANML", State = GameState.Playing, GameType = GameType.AnimalSounds, Players = players, HostPlayerId = "p1" };
    }

    private async Task<(Room Room, AnimalSoundsState State)> Started(int hands = 3, bool withScreen = false)
    {
        var room = NewRoom(hands, withScreen);
        await _sut.StartRound(room, new GameSettings());
        return (room, (AnimalSoundsState)room.GameData!);
    }

    private Task<bool> Act(Room room, string who, string type, object? payload = null) =>
        _sut.HandleAction(room, new GameAction(type, payload == null ? null : JsonSerializer.SerializeToElement(payload)), who);

    private static AnimalSoundsData.Animal Answer(AnimalSoundsState state) => AnimalSoundsData.Find(state.Animal!.Id)!;

    [Fact]
    public async Task StartRound_DealsBigGridsToEveryGuesserButTheNoisemaker()
    {
        var settings = new GameSettings();
        var room = NewRoom(3, withScreen: true);
        await _sut.StartRound(room, settings);
        var state = (AnimalSoundsState)room.GameData!;

        state.Phase.Should().Be(AnimalSoundsPhase.Performing);
        state.NoisemakerId.Should().Be("p1");
        state.TurnOrder.Should().Equal("p1", "p2", "p3");
        state.Twist.Should().BeNull("the first turn never has a twist");
        state.Options.Keys.Should().BeEquivalentTo("p2", "p3");
        foreach (var grid in state.Options.Values)
        {
            grid.Should().HaveCount(AnimalSoundsGameService.BigGridSize);
            grid.Count(c => c.Id == state.Animal!.Id).Should().Be(1);
            grid.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        }
        settings.TimerDurationSeconds.Should().Be(0);
    }

    [Fact]
    public async Task StartRound_SmallTablesGoRoundTwiceAndSetTheBarnGoal()
    {
        var (_, small) = await Started(3);
        small.TotalTurns.Should().Be(6);
        small.BarnGoal.Should().Be((int)Math.Ceiling(0.6 * 2 * 6));

        var (_, big) = await Started(8);
        big.TotalTurns.Should().Be(8);
    }

    [Fact]
    public void BigGrid_PutsEveryLookAlikeBesideTheAnswer()
    {
        var grid = _sut.BuildOptions("lion", AnimalSoundsLevel.Big).Select(c => c.Id).ToList();
        grid.Should().HaveCount(AnimalSoundsGameService.BigGridSize);
        grid.Should().Contain(new[] { "lion", "cat", "tiger", "leopard" });
    }

    [Fact]
    public void LittleGrid_IsFourEasyAnimalsThatDontLookAlike()
    {
        for (var i = 0; i < 20; i++)
        {
            var grid = _sut.BuildOptions("lion", AnimalSoundsLevel.Little);
            grid.Should().HaveCount(AnimalSoundsGameService.LittleGridSize);
            grid.Count(c => c.Id == "lion").Should().Be(1);
            var others = grid.Where(c => c.Id != "lion").Select(c => AnimalSoundsData.Find(c.Id)!).ToList();
            others.Should().OnlyContain(a => a.Easy && a.Group != "cats");
        }
    }

    [Fact]
    public async Task SetLevel_GivesAWaitingGuesserAFreshLittleGrid()
    {
        var (room, state) = await Started();
        (await Act(room, "p2", "SET_LEVEL", new { level = "Little" })).Should().BeTrue();

        state.Levels["p2"].Should().Be(AnimalSoundsLevel.Little);
        state.Options["p2"].Should().HaveCount(AnimalSoundsGameService.LittleGridSize);
        state.Options["p2"].Should().Contain(c => c.Id == state.Animal!.Id);
        (await Act(room, "p2", "SET_LEVEL", new { level = "Huge" })).Should().BeFalse();
    }

    [Fact]
    public async Task LittleNoisemaker_OnlyGetsEasyAnimals()
    {
        var (room, state) = await Started(2);
        await Act(room, "p2", "SET_LEVEL", new { level = "Little" });
        for (var turn = 0; turn < 3; turn++)
        {
            await Act(room, "p1", "REVEAL");
            await Act(room, "p1", "NEXT");
            if (state.NoisemakerId == "p2") Answer(state).Easy.Should().BeTrue();
        }
        state.NoisemakerId.Should().Be("p2");
    }

    [Fact]
    public async Task Guess_RevealsOnceEveryoneHasTappedAndScoresTheTurn()
    {
        var (room, state) = await Started(3);
        var wrong = state.Options["p3"].First(c => c.Id != state.Animal!.Id).Id;

        (await Act(room, "p2", "GUESS", new { animalId = state.Animal!.Id })).Should().BeTrue();
        state.Phase.Should().Be(AnimalSoundsPhase.Performing);
        (await Act(room, "p3", "GUESS", new { animalId = wrong })).Should().BeTrue();

        state.Phase.Should().Be(AnimalSoundsPhase.Reveal);
        state.LastCorrect.Should().Equal("p2");
        room.Players.Single(p => p.ConnectionId == "p2").Score.Should().Be(1);
        room.Players.Single(p => p.ConnectionId == "p1").Score.Should().Be(1);
        room.Players.Single(p => p.ConnectionId == "p3").Score.Should().Be(0);
        state.BarnCount.Should().Be(1);
        state.Barn.Should().Equal(state.Animal.Emoji);
    }

    [Fact]
    public async Task Twist_DoublesTheNoisemakersPoints()
    {
        var (room, state) = await Started(3);
        state.Twist = AnimalSoundsData.Twists[0];
        await Act(room, "p2", "GUESS", new { animalId = state.Animal!.Id });
        await Act(room, "p3", "GUESS", new { animalId = state.Animal.Id });

        state.LastPoints["p1"].Should().Be(4);
        room.Players.Single(p => p.ConnectionId == "p1").Score.Should().Be(4);
    }

    [Fact]
    public async Task Guess_RejectsTheNoisemakerASecondTapAndPicturesNotOnTheirGrid()
    {
        var (room, state) = await Started(3);
        var notOnGrid = AnimalSoundsData.Animals.First(a => state.Options["p2"].All(c => c.Id != a.Id)).Id;

        (await Act(room, "p1", "GUESS", new { animalId = state.Animal!.Id })).Should().BeFalse();
        (await Act(room, "p2", "GUESS", new { animalId = notOnGrid })).Should().BeFalse();
        (await Act(room, "p2", "GUESS", new { animalId = state.Animal.Id })).Should().BeTrue();
        (await Act(room, "p2", "GUESS", new { animalId = state.Animal.Id })).Should().BeFalse();
    }

    [Fact]
    public async Task Swap_IsTheNoisemakersOnceBeforeAnyoneTaps()
    {
        var (room, state) = await Started(3);
        var first = state.Animal!.Id;

        (await Act(room, "p2", "SWAP")).Should().BeFalse();
        (await Act(room, "p1", "SWAP")).Should().BeTrue();
        state.Animal!.Id.Should().NotBe(first);
        state.Options["p2"].Should().Contain(c => c.Id == state.Animal.Id);
        (await Act(room, "p1", "SWAP")).Should().BeFalse();
    }

    [Fact]
    public async Task Swap_IsClosedOnceSomeoneHasTapped()
    {
        var (room, state) = await Started(3);
        await Act(room, "p2", "GUESS", new { animalId = state.Animal!.Id });
        (await Act(room, "p1", "SWAP")).Should().BeFalse();
    }

    [Fact]
    public async Task RevealAndNext_AreForTheNoisemakerTheHostOrTheTable()
    {
        var (room, state) = await Started(3, withScreen: true);
        room.HostPlayerId = null;

        (await Act(room, "p2", "REVEAL")).Should().BeFalse();
        (await Act(room, "tv", "REVEAL")).Should().BeTrue();
        (await Act(room, "p3", "NEXT")).Should().BeFalse();
        (await Act(room, "p1", "NEXT")).Should().BeTrue();
        state.NoisemakerId.Should().Be("p2");
    }

    [Fact]
    public async Task Next_EndsTheGameAfterTheLastTurn()
    {
        var (room, state) = await Started(2);
        for (var turn = 0; turn < state.TotalTurns; turn++)
        {
            (await Act(room, "p1", "REVEAL")).Should().BeTrue();
            (await Act(room, "p1", "NEXT")).Should().BeTrue();
        }

        state.Phase.Should().Be(AnimalSoundsPhase.GameOver);
        var (roomState, resultPhase) = RoomLifecyclePolicy.GetState(room);
        roomState.Should().Be(GameState.Finished);
        resultPhase.Should().Be(ResultPhase.GameOver);
    }

    [Fact]
    public async Task Twists_ShowUpButNeverTwiceInARow()
    {
        var seen = 0;
        for (var seed = 1; seed <= 5; seed++)
        {
            var sut = new AnimalSoundsGameService(new Random(seed));
            var room = NewRoom(5);
            await sut.StartRound(room, new GameSettings());
            var state = (AnimalSoundsState)room.GameData!;
            AnimalTwist? previous = null;
            while (state.Phase != AnimalSoundsPhase.GameOver)
            {
                if (previous != null) state.Twist.Should().BeNull();
                if (state.Twist != null) seen++;
                previous = state.Twist;
                (await sut.HandleAction(room, new GameAction("REVEAL", null), state.NoisemakerId)).Should().BeTrue();
                (await sut.HandleAction(room, new GameAction("NEXT", null), state.NoisemakerId)).Should().BeTrue();
            }
        }
        seen.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Noisemaker_SkipsAPlayerWhoDroppedOff()
    {
        var (room, state) = await Started(3);
        room.Players.Single(p => p.ConnectionId == "p2").IsConnected = false;
        await Act(room, "p1", "REVEAL");
        await Act(room, "p1", "NEXT");
        state.NoisemakerId.Should().Be("p3");
    }

    [Fact]
    public async Task HandleAction_IgnoresPausedRooms()
    {
        var (room, state) = await Started(3);
        room.IsPaused = true;
        (await Act(room, "p2", "GUESS", new { animalId = state.Animal!.Id })).Should().BeFalse();
    }

    [Fact]
    public async Task RebindPlayer_MovesEveryReferenceToTheNewConnection()
    {
        var (room, state) = await Started(3);
        await Act(room, "p2", "SET_LEVEL", new { level = "Little" });
        _sut.RebindPlayer(room, "p1", "p1b");
        _sut.RebindPlayer(room, "p2", "p2b");

        state.NoisemakerId.Should().Be("p1b");
        state.TurnOrder.Should().Equal("p1b", "p2b", "p3");
        state.Levels.Should().ContainKey("p2b");
        state.Options.Should().ContainKey("p2b");
    }

    [Fact]
    public async Task State_SurvivesASerializationRoundTrip()
    {
        var (room, state) = await Started(3);
        var json = JsonSerializer.SerializeToElement(state, RoomStateSerializer.GameOptions);
        var restored = (AnimalSoundsState)_sut.DeserializeState(json);

        restored.Animal!.Id.Should().Be(state.Animal!.Id);
        restored.Options["p2"].Select(c => c.Id).Should().Equal(state.Options["p2"].Select(c => c.Id));
        restored.BarnGoal.Should().Be(state.BarnGoal);
    }

    [Fact]
    public async Task EndRound_FinishesTheGame()
    {
        var (room, state) = await Started(3);
        await _sut.EndRound(room);
        state.Phase.Should().Be(AnimalSoundsPhase.GameOver);
        room.State.Should().Be(GameState.Finished);
    }
}
