using BoardGameHub.Api.Models;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BoardGameHub.Api.Services.Games;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class FarkleServiceTests
{
    private readonly Mock<ILogger<FarkleService>> _loggerMock;
    private readonly Mock<IServiceProvider> _serviceProviderMock;
    private readonly FarkleService _service;

    public FarkleServiceTests()
    {
        _loggerMock = new Mock<ILogger<FarkleService>>();
        _serviceProviderMock = new Mock<IServiceProvider>();
        _service = new FarkleService(_loggerMock.Object, _serviceProviderMock.Object);
    }

    private static (ServiceProvider Provider, GameStateManager Manager) CallbackDependencies(Room room)
    {
        var rooms = new Mock<IRoomService>();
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

    private static FarkleState ScheduledFinalTurn() => new()
    {
        RoomCode = "FARK", Phase = FarklePhase.Farkled, ActivePlayerId = "p2",
        PlayerStates = new()
        {
            ["p1"] = new() { PlayerId = "p1", TotalScore = 10000, IsFinalTurn = true },
            ["p2"] = new() { PlayerId = "p2", TotalScore = 500 }
        }
    };

    [Theory]
    [InlineData("finished")]
    [InlineData("lobby")]
    [InlineData("replay")]
    [InlineData("undo")]
    [InlineData("phase")]
    public async Task DelayedCallback_RechecksCurrentRoomUnderLockAndRejectsStaleWork(string transition)
    {
        var scheduled = ScheduledFinalTurn();
        var room = new Room { Code = "FARK", GameType = GameType.Farkle, State = GameState.Playing, GameData = scheduled };
        var (provider, manager) = CallbackDependencies(room);
        using (provider)
        using (manager)
        {
            var plugin = new FarkleService(NullLogger<FarkleService>.Instance, provider);
            manager.TrackRoom(room);
            await manager.ProcessRoomUpdateAsync(room.Code);
            await room.StateLock.WaitAsync();
            Task callback;
            string expected;
            try
            {
                callback = plugin.ExecuteAutoAdvance(room.Code, scheduled);
                Assert.False(callback.IsCompleted);
                switch (transition)
                {
                    case "finished": room.State = GameState.Finished; room.ResultPhase = ResultPhase.GameOver; break;
                    case "lobby": room.State = GameState.Lobby; break;
                    case "replay": room.GameData = ScheduledFinalTurn(); break;
                    case "undo": room.GameData = JsonSerializer.Deserialize<FarkleState>(JsonSerializer.Serialize(scheduled)); break;
                    case "phase": scheduled.Phase = FarklePhase.Picking; break;
                }
                expected = JsonSerializer.Serialize(room);
            }
            finally { room.StateLock.Release(); }
            await callback;
            Assert.Equal(expected, JsonSerializer.Serialize(room));
            Assert.Empty(room.DirtyMembers);
        }
    }

    [Fact]
    public async Task DelayedCallback_CurrentFarkleCompletesAndBroadcastsGameOver()
    {
        var scheduled = ScheduledFinalTurn();
        var room = new Room
        {
            Code = "FARK", GameType = GameType.Farkle, State = GameState.Playing, GameData = scheduled,
            Players = new() { new() { ConnectionId = "p1" }, new() { ConnectionId = "p2" } }
        };
        var (provider, manager) = CallbackDependencies(room);
        using (provider)
        using (manager)
        {
            var plugin = new FarkleService(NullLogger<FarkleService>.Instance, provider);
            manager.TrackRoom(room);
            await manager.ProcessRoomUpdateAsync(room.Code);
            await plugin.ExecuteAutoAdvance(room.Code, scheduled);
            Assert.Equal(GameState.Finished, room.State);
            Assert.Equal(FarklePhase.GameOver, scheduled.Phase);
            Assert.Equal(10000, room.Players[0].Score);
            await manager.ProcessRoomUpdateAsync(room.Code);
            Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        }
    }

    [Fact]
    public async Task DelayedCallback_FinalFarkleRecordsHistoryOnce()
    {
        var scheduled = ScheduledFinalTurn();
        var room = new Room
        {
            Code = "FARK", GameType = GameType.Farkle, State = GameState.Playing, GameData = scheduled,
            Players = new() { new() { ConnectionId = "p1", Name = "One" }, new() { ConnectionId = "p2", Name = "Two" } }
        };
        var rooms = new Mock<IRoomService>();
        rooms.Setup(r => r.GetRoom(room.Code)).Returns(room);
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(Mock.Of<IClientProxy>());
        var hub = new Mock<IHubContext<GameHub>>();
        hub.Setup(h => h.Clients).Returns(clients.Object);
        using var manager = new GameStateManager(hub.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(rooms.Object);
        services.AddSingleton(manager);
        using var provider = services.BuildServiceProvider();
        var plugin = new FarkleService(NullLogger<FarkleService>.Instance, provider);

        await plugin.ExecuteAutoAdvance(room.Code, scheduled);
        await plugin.ExecuteAutoAdvance(room.Code, scheduled);

        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        rooms.Verify(r => r.RecordGameHistoryAsync(It.Is<Room>(h => h.Code == "FARK" && h.Players.Count == 2 && !ReferenceEquals(h, room))), Times.Once);
    }

    [Theory]
    [InlineData(new int[] { 1, 1, 1, 2, 3, 4 }, 300)]  // Three 1s = 300
    [InlineData(new int[] { 5, 5, 5, 2, 3, 4 }, 500)]  // Three 5s = 500
    [InlineData(new int[] { 2, 2, 2, 3, 4, 6 }, 200)]  // Three 2s = 200
    [InlineData(new int[] { 1, 5, 2, 3, 4, 2 }, 150)]  // A 1 and a 5 = 150
    [InlineData(new int[] { 2, 3, 4, 6, 2, 3 }, 0)]    // No score
    [InlineData(new int[] { 1, 2, 3, 4, 5, 6 }, 1500)] // Straight = 1500
    [InlineData(new int[] { 2, 2, 3, 3, 4, 4 }, 1500)] // Three pairs = 1500
    [InlineData(new int[] { 1, 1, 1, 1, 2, 3 }, 1000)] // Four of any number = 1000
    [InlineData(new int[] { 5, 5, 5, 5, 5, 2 }, 2000)] // Five of any number = 2000
    [InlineData(new int[] { 6, 6, 6, 6, 6, 6 }, 3000)] // Six of any number = 3000
    [InlineData(new int[] { 2, 2, 2, 4, 4, 4 }, 2500)] // Two triplets = 2500
    [InlineData(new int[] { 3, 3, 3, 3, 6, 6 }, 1500)] // Four of any number with a pair = 1500
    public void CalculateDiceScore_ReturnsCorrectScore(int[] dice, int expectedScore)
    {
        var result = FarkleService.CalculateDiceScore(dice.ToList());
        result.Should().Be(expectedScore);
    }

    [Fact]
    public async Task HandleAction_BankReachingTargetThenFinalTurnCompletes_SetsRoomFinished()
    {
        var room = new Room { Code = "FARK", State = GameState.Playing };
        room.Players.Add(new Player { ConnectionId = "p1", Name = "One" });
        room.Players.Add(new Player { ConnectionId = "p2", Name = "Two" });
        var state = new FarkleState { RoomCode = "FARK", Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1", TotalScore = 9950 };
        state.PlayerStates["p2"] = new FarklePlayerState { PlayerId = "p2", TotalScore = 600 };
        state.Dice = Enumerable.Range(0, 6).Select(_ => new FarkleDie { Value = 2 }).ToList();
        state.Dice[0].Value = 1;
        state.Dice[0].IsReserved = true;
        room.GameData = state;

        (await _service.HandleAction(room, new GameAction("BANK", null), "p1")).Should().BeTrue();

        // Target reached, but p2 still gets a final turn.
        state.PlayerStates["p1"].IsFinalTurn.Should().BeTrue();
        room.State.Should().Be(GameState.Playing);

        state.ActivePlayerId.Should().Be("p2");
        state.Phase = FarklePhase.Picking;
        state.CurrentTurnScore = 0;
        state.Dice = Enumerable.Range(0, 6).Select(_ => new FarkleDie { Value = 2 }).ToList();
        state.Dice[0].Value = 1;
        state.Dice[0].IsReserved = true;

        (await _service.HandleAction(room, new GameAction("BANK", null), "p2")).Should().BeTrue();

        state.Phase.Should().Be(FarklePhase.GameOver);
        state.WinningPlayerId.Should().Be("p1");
        room.State.Should().Be(GameState.Finished);
        room.Players.First(p => p.ConnectionId == "p1").Score.Should().Be(10050);
    }

    [Fact]
    public async Task StartRound_RollsWithANewRollId()
    {
        var room = new Room { Code = "FARK", State = GameState.Playing };
        room.Players.Add(new Player { ConnectionId = "p1", Name = "One" });
        room.Players.Add(new Player { ConnectionId = "p2", Name = "Two" });
        await _service.StartRound(room, room.Settings);
        ((FarkleState)room.GameData!).RollId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task EndRound_SetsRoomStateFinished()
    {
        var room = new Room { Code = "FARK", State = GameState.Playing };

        await _service.EndRound(room);

        room.State.Should().Be(GameState.Finished);
    }

    [Fact]
    public async Task StartRound_InitializesStateCorrectly()
    {
        // Arrange
        var room = new Room { Code = "TEST" };
        room.Players.Add(new Player { ConnectionId = "p1", Name = "Player 1", IsScreen = false });
        room.Players.Add(new Player { ConnectionId = "screen", IsScreen = true });

        // Act
        await _service.StartRound(room, new GameSettings());

        // Assert
        room.GameData.Should().BeOfType<FarkleState>();
        var state = (FarkleState)room.GameData!;
        state.PlayerStates.Should().HaveCount(1);
        state.PlayerStates.Should().ContainKey("p1");
        state.ActivePlayerId.Should().Be("p1");
        state.Dice.Should().HaveCount(6);
        state.Phase.Should().BeOneOf(FarklePhase.Picking, FarklePhase.Farkled);
    }

    [Fact]
    public async Task HandleAction_ToggleDie_Works()
    {
        // Arrange
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        state.Dice = Enumerable.Range(0, 6).Select(_ => new FarkleDie { Value = 1 }).ToList();
        room.GameData = state;

        var payload = JsonDocument.Parse("{\"index\": 2}").RootElement;
        var action = new GameAction("TOGGLE_DIE", payload);

        // Act
        var result = await _service.HandleAction(room, action, "p1");

        // Assert
        result.Should().BeTrue();
        state.Dice[2].IsReserved.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAction_RejectsATapForThePreviousRoll()
    {
        var state = new FarkleState
        {
            ActivePlayerId = "p1", Phase = FarklePhase.Picking, RollId = 8,
            Dice = [new FarkleDie { Value = 1 }]
        };
        var room = new Room { GameData = state };
        var stale = new GameAction("TOGGLE_DIE", JsonSerializer.SerializeToElement(new { index = 0, rollId = 7 }));
        var current = new GameAction("TOGGLE_DIE", JsonSerializer.SerializeToElement(new { index = 0, rollId = 8 }));

        Assert.False(await _service.HandleAction(room, stale, "p1"));
        Assert.False(state.Dice[0].IsReserved);
        Assert.True(await _service.HandleAction(room, current, "p1"));
        Assert.True(state.Dice[0].IsReserved);
    }

    [Fact]
    public async Task HandleAction_CanSkipAnOfflineSeatWithoutOvertakingAReconnectedSeat()
    {
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1", RollId = 2, CurrentTurnScore = 500 };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1" };
        state.PlayerStates["p2"] = new FarklePlayerState { PlayerId = "p2" };
        state.PlayerStates["p3"] = new FarklePlayerState { PlayerId = "p3" };
        var room = new Room
        {
            State = GameState.Playing, GameData = state,
            Players = [
                new Player { ConnectionId = "p1" },
                new Player { ConnectionId = "p2", IsConnected = false },
                new Player { ConnectionId = "p3" },
                new Player { ConnectionId = "table", IsScreen = true }
            ]
        };
        var skip = new GameAction("SKIP_DISCONNECTED", JsonSerializer.SerializeToElement(new { rollId = 2 }));

        Assert.False(await _service.HandleAction(room, skip, "table"));
        room.Players[0].IsConnected = false;
        Assert.True(await _service.HandleAction(room, skip, "table"));
        Assert.Equal("p3", state.ActivePlayerId);
        Assert.Equal(0, state.CurrentTurnScore);
        Assert.False(await _service.HandleAction(room, skip, "table"));
    }

    [Fact]
    public async Task HandleAction_Bank_WorksWhenMeetingOpeningThreshold()
    {
        // Arrange (Three 5s = 500 pts, meeting the 500-pt opening threshold)
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1", TotalScore = 0 };
        state.PlayerStates["p2"] = new FarklePlayerState { PlayerId = "p2", TotalScore = 0 };
        state.Dice = new List<FarkleDie> 
        { 
            new FarkleDie { Value = 5, IsReserved = true }, 
            new FarkleDie { Value = 5, IsReserved = true }, 
            new FarkleDie { Value = 5, IsReserved = true }, 
            new FarkleDie { Value = 2 }, 
            new FarkleDie { Value = 3 }, 
            new FarkleDie { Value = 4 } 
        };
        room.GameData = state;
        var action = new GameAction("BANK", null);

        // Act
        var result = await _service.HandleAction(room, action, "p1");

        // Assert
        result.Should().BeTrue();
        state.PlayerStates["p1"].TotalScore.Should().Be(500);
        state.ActivePlayerId.Should().NotBe("p1"); // Should have advanced
    }

    [Fact]
    public async Task HandleAction_Bank_RejectsFirstBankUnder500Points()
    {
        // Arrange (Single 1 = 100 pts, which is under the 500-pt opening threshold for a player with 0 total score)
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1", TotalScore = 0 };
        state.Dice = new List<FarkleDie> 
        { 
            new FarkleDie { Value = 1, IsReserved = true }, 
            new FarkleDie { Value = 2 }, 
            new FarkleDie { Value = 3 }, 
            new FarkleDie { Value = 4 }, 
            new FarkleDie { Value = 6 }, 
            new FarkleDie { Value = 6 } 
        };
        room.GameData = state;
        var action = new GameAction("BANK", null);

        // Act
        var result = await _service.HandleAction(room, action, "p1");

        // Assert
        result.Should().BeFalse("First bank must be at least 500 points to get on the score pad");
        state.PlayerStates["p1"].TotalScore.Should().Be(0);
    }

    [Theory]
    // Kept a lone 1 on a first turn: 100 is short of the opening 500.
    [InlineData(0, 0, new[] { 1 }, FarkleBankBlockedReason.OpeningThreshold, 100)]
    // Already on the board, so 100 banks.
    [InlineData(500, 0, new[] { 1 }, null, 100)]
    // A kept 2 does not score, so there is no total to bank.
    [InlineData(500, 0, new[] { 1, 2 }, FarkleBankBlockedReason.NonScoringDice, null)]
    // Nothing kept and nothing scored yet this turn.
    [InlineData(500, 0, new int[0], FarkleBankBlockedReason.NothingToBank, 0)]
    // Carried 400 plus a kept 1 reaches the opening 500 exactly.
    [InlineData(0, 400, new[] { 1 }, null, 500)]
    public void BankBlockedReason_ExplainsWhyBankIsUnavailable(int totalScore, int turnScore, int[] kept, string? reason, int? pending)
    {
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1", CurrentTurnScore = turnScore };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1", TotalScore = totalScore };
        state.Dice = kept.Select(v => new FarkleDie { Value = v, IsReserved = true })
            .Concat(Enumerable.Repeat(new FarkleDie { Value = 6 }, 6 - kept.Length).Select(d => new FarkleDie { Value = d.Value }))
            .ToList();

        state.BankBlockedReason.Should().Be(reason);
        state.PendingTurnScore.Should().Be(pending);
        state.BankableScore.Should().Be(reason == null ? pending : null);
        state.OpeningThreshold.Should().Be(500);
    }

    [Fact]
    public void BankBlockedReason_IsSerializedForTheHand()
    {
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        state.PlayerStates["p1"] = new FarklePlayerState { PlayerId = "p1", TotalScore = 0 };
        state.Dice = new List<FarkleDie> { new() { Value = 1, IsReserved = true } };

        var json = JsonSerializer.Serialize(state, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.Should().Contain("\"bankBlockedReason\":\"OpeningThreshold\"")
            .And.Contain("\"pendingTurnScore\":100")
            .And.Contain("\"openingThreshold\":500");
    }

    [Fact]
    public async Task HandleAction_Roll_RequiresScoringDie()
    {
        // Arrange
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        // Dice: all 2s (non-scoring if only one is picked)
        state.Dice = Enumerable.Range(0, 6).Select(_ => new FarkleDie { Value = 2 }).ToList();
        room.GameData = state;
        var action = new GameAction("ROLL", null);

        // Act 1: Try to roll with nothing picked
        var result1 = await _service.HandleAction(room, action, "p1");

        // Act 2: Try to roll with a non-scoring die picked
        state.Dice[0].IsReserved = true;
        var result2 = await _service.HandleAction(room, action, "p1");

        // Assert
        result1.Should().BeFalse("Should not be able to roll without picking a scoring die");
        result2.Should().BeFalse("Should not be able to roll with only a non-scoring die picked");
    }

    [Fact]
    public async Task HandleAction_Roll_HandlesHotDice()
    {
        // Arrange
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        // All 1s, 5 already held, 1 reserved.
        state.Dice = new List<FarkleDie>
        {
            new FarkleDie { Value = 1, IsHeld = true },
            new FarkleDie { Value = 1, IsHeld = true },
            new FarkleDie { Value = 1, IsHeld = true },
            new FarkleDie { Value = 1, IsHeld = true },
            new FarkleDie { Value = 1, IsHeld = true },
            new FarkleDie { Value = 1, IsReserved = true }
        };
        room.GameData = state;
        var action = new GameAction("ROLL", null);

        // Act
        var result = await _service.HandleAction(room, action, "p1");

        // Assert
        result.Should().BeTrue();
        state.Dice.All(d => !d.IsHeld).Should().BeTrue("All dice should be reset (Hot Dice)");
        state.Phase.Should().BeOneOf(FarklePhase.Rolling, FarklePhase.Picking, FarklePhase.Farkled);
    }

    [Fact]
    public async Task HandleAction_Roll_RejectsNonScoringSelection()
    {
        // Arrange
        var room = new Room();
        var state = new FarkleState { Phase = FarklePhase.Picking, ActivePlayerId = "p1" };
        // Dice: [1, 2, 2, 2, 3, 4]
        // Selection: [1, 2] -> 100 points, but 2 is non-scoring.
        state.Dice = new List<FarkleDie>
        {
            new FarkleDie { Value = 1 },
            new FarkleDie { Value = 2 },
            new FarkleDie { Value = 2 },
            new FarkleDie { Value = 2 },
            new FarkleDie { Value = 3 },
            new FarkleDie { Value = 4 }
        };
        room.GameData = state;
        var action = new GameAction("ROLL", null);

        // Act
        state.Dice[0].IsReserved = true; // The 1
        state.Dice[1].IsReserved = true; // The 2
        var result = await _service.HandleAction(room, action, "p1");

        // Assert
        result.Should().BeFalse("Should not be able to roll if the selection contains non-scoring dice");
    }
}
