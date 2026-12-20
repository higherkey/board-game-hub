using Xunit;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;

namespace BoardGameHub.Tests.Services.Games;

public class SymbologyGameServiceTests
{
    private readonly SymbologyGameService _service;

    public SymbologyGameServiceTests()
    {
        _service = new SymbologyGameService(new Mock<ILogger<SymbologyGameService>>().Object);
    }

    private Room CreateMockRoom(int playerCount)
    {
        var room = new Room { Code = "TEST", RoundNumber = 1 };
        for (int i = 0; i < playerCount; i++)
        {
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", Score = 0 });
        }
        return room;
    }

    [Fact]
    public async Task StartRound_ShouldInitializeStateCorrectly()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());

        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();
        state!.CurrentWord.Should().NotBeNullOrEmpty();
        state.ActivePlayerId.Should().Be("p1"); // 1 % 3 = 1
        state.IsRoundActive.Should().BeTrue();
        state.Markers.Should().BeEmpty();
    }

    [Fact]
    public async Task PlaceMarker_ShouldAddMarker_WhenActivePlayer()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();

        var success = await _service.PlaceMarker(room, "p1", "🔥", "Main", "green");

        success.Should().BeTrue();
        state.Markers.Should().HaveCount(1);
        state.Markers[0].Icon.Should().Be("🔥");
    }

    [Fact]
    public async Task PlaceMarker_ShouldFail_WhenNotActivePlayer()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());

        var success = await _service.PlaceMarker(room, "p0", "🔥", "Main", "green");

        success.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveMarker_ShouldWork()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();

        await _service.PlaceMarker(room, "p1", "🔥", "Main", "green");
        var markerId = state.Markers[0].Id;

        var success = await _service.RemoveMarker(room, "p1", markerId);

        success.Should().BeTrue();
        state.Markers.Should().BeEmpty();
    }

    [Fact]
    public async Task SubmitGuess_Correct_ShouldAwardPointsAndEndRound()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();
        var word = state!.CurrentWord;

        var success = await _service.SubmitGuess(room, "p0", word);

        success.Should().BeTrue();
        state.IsRoundActive.Should().BeFalse();
        state.Scores["p0"].Should().Be(10);
        state.Scores["p1"].Should().Be(10); // Active player also gets points
    }

    [Fact]
    public async Task SubmitGuess_Incorrect_ShouldLogGuess()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();

        var success = await _service.SubmitGuess(room, "p0", "Wrong Guess");

        // A wrong guess still changes the log, so it must be broadcast.
        success.Should().BeTrue();
        state!.IsRoundActive.Should().BeTrue();
        state.GuessLog.Should().Contain(g => g.Contains("Wrong Guess"));
    }

    [Fact]
    public async Task SubmitGuess_Blank_IsRejected_AndLongGuessIsTrimmed()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = (SymbologyState)room.GameData!;

        (await _service.SubmitGuess(room, "p0", "   ")).Should().BeFalse();
        state.GuessLog.Should().BeEmpty();

        await _service.SubmitGuess(room, "p0", new string('x', 500));
        state.GuessLog.Single().Should().Be("Player 0: " + new string('x', 60));
    }

    [Fact]
    public async Task SubmitGuess_IgnoresTheTable_AndKeepsTheLogShort()
    {
        var room = CreateMockRoom(3);
        room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });
        await _service.StartRound(room, new GameSettings());
        var state = (SymbologyState)room.GameData!;

        (await _service.SubmitGuess(room, "tv", "anything")).Should().BeFalse();

        for (var i = 0; i < 25; i++) await _service.SubmitGuess(room, "p0", $"wrong {i}");
        state.GuessLog.Should().HaveCount(20);
        state.GuessLog[^1].Should().Be("Player 0: wrong 24");
    }

    [Fact]
    public async Task StartRound_NeverMakesTheTableTheClueGiver()
    {
        var room = CreateMockRoom(2);
        room.Players.Insert(0, new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });

        for (var round = 1; round <= 4; round++)
        {
            room.RoundNumber = round;
            await _service.StartRound(room, new GameSettings());
            ((SymbologyState)room.GameData!).ActivePlayerId.Should().NotBe("tv");
        }
    }

    [Fact]
    public async Task CalculateScores_ShouldSyncToRoom()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();
        
        // Mock a win
        state!.Scores["p0"] = 10;
        state.Scores["p1"] = 10;

        await _service.CalculateScores(room);

        room.Players.First(p => p.ConnectionId == "p0").Score.Should().Be(10);
        room.Players.First(p => p.ConnectionId == "p1").Score.Should().Be(10);
        room.RoundScores["p0"].Should().Be(10);
    }

    [Fact]
    public async Task EndRound_ShouldSetStateToFinished()
    {
        var room = new Room { GameData = new SymbologyState() };
        await _service.EndRound(room);
        room.State.Should().Be(GameState.Finished);
    }

    [Fact]
    public async Task HandleAction_PlaceMarker_ShouldWork()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var payload = JsonSerializer.SerializeToElement(new { icon = "🔥", markerType = "Main", color = "green" });
        var action = new GameAction("PLACE_MARKER", payload);

        var result = await _service.HandleAction(room, action, "p1");

        result.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAction_RemoveMarker_ShouldWork()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();
        await _service.PlaceMarker(room, "p1", "🔥", "Main", "green");
        var markerId = state!.Markers[0].Id;
        var payload = JsonSerializer.SerializeToElement(new { markerId });
        var action = new GameAction("REMOVE_MARKER", payload);

        var result = await _service.HandleAction(room, action, "p1");

        result.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAction_SubmitGuess_ShouldWork()
    {
        var room = CreateMockRoom(3);
        await _service.StartRound(room, new GameSettings());
        var state = room.GameData as SymbologyState;
        state.Should().NotBeNull();
        var payload = JsonSerializer.SerializeToElement(new { guess = state!.CurrentWord! });
        var action = new GameAction("SUBMIT_GUESS", payload);

        var result = await _service.HandleAction(room, action, "p0");

        result.Should().BeTrue();
    }
}
