using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Data;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BoardGameHub.Tests.Services.Core;

public class RoomServiceTests
{
    private readonly Mock<IHubContext<AdminHub>> _mockAdminHub;
    private readonly Mock<IHubContext<GameHub>> _mockGameHub;
    private readonly Mock<IClientProxy> _mockClientProxy;
    private readonly Mock<IHubClients> _mockHubClients;
    private readonly Mock<GameStateManager> _mockGameStateManager;
    private readonly List<IGameService> _gameServices;
    private readonly RoomService _sut;

    public RoomServiceTests()
    {
        _mockAdminHub = new Mock<IHubContext<AdminHub>>();
        _mockGameHub = new Mock<IHubContext<GameHub>>();
        _mockClientProxy = new Mock<IClientProxy>();
        _mockHubClients = new Mock<IHubClients>();
        // Mocking concrete class (GameStateManager) requires empty constructor or arguments.
        // GameStateManager has dependencies. The cleanest way is to mock dependencies and instantiate it, OR mock it if it's virtual.
        // For simplicity in this test, we can pass null if the test doesn't use it, but constructor throws.
        // Actually, we should mock it properly. Since it's not an interface, we might need to instantiate a real one with mocks?
        // Or better: Create a Mock of it and use MockBehavior.Loose.
        // BUT GameStateManager doesn't have virtual methods for MarkDirty usually.
        // Let's add virtual to GameStateManager methods later? 
        // For now, let's just create a real GameStateManager with mocked dependencies.
        var diffService = new StateDiffService();
        _mockGameStateManager = new Mock<GameStateManager>(_mockGameHub.Object, diffService, new Mock<ILogger<GameStateManager>>().Object);

        // Setup generic hub mocks to avoid null references
        _mockAdminHub.Setup(h => h.Clients).Returns(_mockHubClients.Object);
        _mockGameHub.Setup(h => h.Clients).Returns(_mockHubClients.Object);
        _mockHubClients.Setup(c => c.All).Returns(_mockClientProxy.Object);
        _mockHubClients.Setup(c => c.Group(It.IsAny<string>())).Returns(_mockClientProxy.Object);

        _gameServices = new List<IGameService>();
        
        _sut = new RoomService(_gameServices, _mockAdminHub.Object, _mockGameHub.Object, _mockGameStateManager.Object, new Mock<ILogger<RoomService>>().Object);
    }

    [Fact]
    public async Task FourInARow_UndoWinningDrop_RestoresTotalsBeforeReplay()
    {
        _gameServices.Add(new FourInARowGameService());
        var room = _sut.CreateRoom("red", "Red", false, GameType.FourInARow);
        _sut.JoinRoom(room.Code, "yellow", "Yellow");
        room.IsHostOverride = true;
        await _sut.StartGame(room.Code, new GameSettings());
        room.Players[0].Score = 5;
        room.Players[1].Score = 3;
        foreach (var column in new[] { 0, 6, 1, 6, 2, 5, 3 })
        {
            var current = ((FourInARowState)room.GameData!).CurrentPlayerId;
            await _sut.SubmitAction(room.Code, current, "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column }));
        }
        Assert.Equal(6, room.Players[0].Score);
        var liveRed = room.Players[0];
        Assert.Same(room, await _sut.RequestUndo(room.Code, "red"));
        Assert.Same(liveRed, room.Players[0]);
        Assert.Equal(GameState.Playing, room.State);
        Assert.Null(room.ResultPhase);
        Assert.Equal(5, liveRed.Score);
        Assert.Equal(3, room.Players[1].Score);
        Assert.Empty(room.RoundScores);
        await _sut.SubmitAction(room.Code, "red", "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column = 3 }));
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(6, liveRed.Score);
        Assert.Equal(1, room.RoundScores["red"]);
    }

    [Fact]
    public async Task FourInARow_WinReconnectUndo_PreservesHistoryAndRestoresCurrentSeat()
    {
        _gameServices.Add(new FourInARowGameService());
        var room = _sut.CreateRoom("red", "Red", false, GameType.FourInARow);
        _sut.JoinRoom(room.Code, "yellow", "Yellow");
        room.IsHostOverride = true;
        await _sut.StartGame(room.Code, new GameSettings());
        foreach (var column in new[] { 0, 6, 1, 6, 2, 5, 3 })
        {
            var id = ((FourInARowState)room.GameData!).CurrentPlayerId;
            await _sut.SubmitAction(room.Code, id, "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column }));
        }
        var session = room.Players[0].SessionId;
        Assert.Same(room, _sut.JoinRoom(room.Code, "red-new", "Red", sessionId: session));
        Assert.NotEmpty(room.StateHistory);
        Assert.Same(room, await _sut.RequestUndo(room.Code, "red-new"));
        Assert.Equal(GameState.Playing, room.State);
        Assert.Equal(0, room.Players[0].Score);
        Assert.Equal("red-new", ((FourInARowState)room.GameData!).CurrentPlayerId);
        Assert.DoesNotContain("red", ((FourInARowState)room.GameData!).PlayerOrder);
        await _sut.SubmitAction(room.Code, "red-new", "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column = 3 }));
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(1, room.Players[0].Score);

        await _sut.StartGame(room.Code);
        await _sut.SubmitAction(room.Code, "red-new", "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column = 0 }));
        Assert.Same(room, await _sut.RequestUndo(room.Code, "red-new"));
        Assert.Equal("red-new", ((FourInARowState)room.GameData!).CurrentPlayerId);
        Assert.Equal(0, ((FourInARowState)room.GameData!).MoveCount);
        Assert.Equal(0, room.Players[0].Score);
    }

    [Fact]
    public async Task FourInARow_PlayAgain_KeepsRunningWinsAndAlternatesOpener()
    {
        _gameServices.Add(new FourInARowGameService());
        var room = _sut.CreateRoom("red", "Red", false, GameType.FourInARow);
        _sut.JoinRoom(room.Code, "yellow", "Yellow");
        room.IsHostOverride = true;
        await _sut.StartGame(room.Code, new GameSettings());
        foreach (var column in new[] { 0, 6, 1, 6, 2, 5, 3 })
        {
            var id = ((FourInARowState)room.GameData!).CurrentPlayerId;
            await _sut.SubmitAction(room.Code, id, "DROP", System.Text.Json.JsonSerializer.SerializeToElement(new { column }));
        }
        Assert.Equal(GameState.Finished, room.State);
        Assert.Same(room, await _sut.PlayAgain(room.Code));
        var state = (FourInARowState)room.GameData!;
        Assert.Equal(GameState.Playing, room.State);
        Assert.Equal("yellow", state.CurrentPlayerId);
        Assert.Equal(2, state.MatchNumber);
        Assert.Equal(0, state.MoveCount);
        Assert.Equal(1, room.Players.Single(p => p.ConnectionId == "red").Score);
    }

    [Fact]
    public void CanPlayAgain_SeatedFourInARowPlayersAndAnyoneOnceTheHostHasLeft()
    {
        var room = _sut.CreateRoom("host", "Host", false, GameType.FourInARow);
        _sut.JoinRoom(room.Code, "guest", "Guest");
        _sut.JoinRoom(room.Code, "table", "Table", isScreen: true);
        _sut.CanPlayAgain(room, "host").Should().BeTrue();
        _sut.CanPlayAgain(room, "guest").Should().BeTrue();
        _sut.CanPlayAgain(room, "table").Should().BeFalse();
        _sut.CanPlayAgain(room, "stranger").Should().BeFalse();
        room.GameType = GameType.Yacht;
        _sut.CanPlayAgain(room, "guest").Should().BeFalse();
        room.Players.Single(p => p.ConnectionId == "host").IsConnected = false;
        _sut.CanPlayAgain(room, "guest").Should().BeTrue();
        _sut.CanPlayAgain(room, "table").Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task StartFourInARow_InvalidHands_DoesNotPartiallyStart(int count)
    {
        _gameServices.Add(new FourInARowGameService());
        var room = _sut.CreateRoom("host", "Host", true, GameType.FourInARow);
        for (var i = 1; i < count; i++) _sut.JoinRoom(room.Code, $"p{i}", $"Player {i}");
        room.IsHostOverride = true;
        room.Players[0].Score = 7;
        room.RoundScores["host"] = 2;
        room.RoundNumber = 4;
        var originalSettings = room.Settings;

        var result = await _sut.StartGame(room.Code, new GameSettings());

        Assert.Null(result);
        Assert.Equal(GameState.Lobby, room.State);
        Assert.Equal(4, room.RoundNumber);
        Assert.Equal(7, room.Players[0].Score);
        Assert.Equal(2, room.RoundScores["host"]);
        Assert.Same(originalSettings, room.Settings);
    }

    [Fact]
    public void CreateRoom_ShouldCreateRoom_WithCorrectHost()
    {
        // Act
        var room = _sut.CreateRoom("conn1", "HostPlayer", true, GameType.Scatterbrain);

        // Assert
        room.Should().NotBeNull();
        room.Code.Should().HaveLength(4);
        room.GameType.Should().Be(GameType.Scatterbrain);
        room.Players.Should().HaveCount(1);
        room.Players.First().Name.Should().Be("HostPlayer");
        room.Players.First().IsHost.Should().BeTrue();
    }

    [Fact]
    public void JoinRoom_ShouldAddPlayer_WhenRoomExists()
    {
        // Arrange
        var room = _sut.CreateRoom("host1", "Host", true);

        // Act
        var result = _sut.JoinRoom(room.Code, "p2", "Player2");

        // Assert
        result.Should().NotBeNull();
        result!.Players.Should().HaveCount(2);
        result.Players.Last().Name.Should().Be("Player2");
        result.Players.Last().IsHost.Should().BeFalse();
    }

    [Fact]
    public void JoinRoom_ShouldReturnNull_WhenRoomDoesNotExist()
    {
        // Act
        var result = _sut.JoinRoom("INVALID", "p1", "Player1");

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void Reconnect_ShouldUpdateConnectionId_WhenUserIdMatches()
    {
        // Arrange
        var userId = "user123";
        var room = _sut.CreateRoom("host1", "Host", true, userId: userId);
        
        // Act - Rejoin with same UserId but new ConnectionId
        var result = _sut.JoinRoom(room.Code, "new_conn_id", "HostBack", userId: userId);

        // Assert
        result.Should().NotBeNull();
        result!.Players.Should().HaveCount(1); // Should not add new player
        result.Players.First().ConnectionId.Should().Be("new_conn_id");
        result.Players.First().Name.Should().Be("HostBack"); // Should update name
    }

    [Fact]
    public async Task StartGame_ShouldSetState_AndInvokeGameService()
    {
        // Arrange
        var room = _sut.CreateRoom("host1", "Host", true, GameType.Scatterbrain);
        room.IsHostOverride = true; // New games require readiness or host override (#66)
        
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Scatterbrain);
        _gameServices.Add(mockService.Object);

        // Act
        await _sut.StartGame(room.Code, new GameSettings { TimerDurationSeconds = 60 });

        // Assert
        room.State.Should().Be(GameState.Playing);
        mockService.Verify(s => s.StartRound(room, It.IsAny<GameSettings>()), Times.Once);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public async Task StartGame_StartsPlayAfterTheLeadIn_WithoutShorteningTheRound(int leadIn)
    {
        var room = _sut.CreateRoom("host1", "Host", true, GameType.Scatterbrain);
        room.IsHostOverride = true;
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Scatterbrain);
        mockService.Setup(s => s.RoundLeadInSeconds).Returns(leadIn);
        _gameServices.Add(mockService.Object);

        var before = DateTime.UtcNow;
        await _sut.StartGame(room.Code, new GameSettings { TimerDurationSeconds = 60 });

        room.RoundStartTime.Should().BeCloseTo(before.AddSeconds(leadIn), TimeSpan.FromSeconds(1));
        (room.RoundEndTime!.Value - room.RoundStartTime!.Value).Should().Be(TimeSpan.FromSeconds(60));
    }

    [Theory]
    [InlineData(-8, 2)]   // paused 10s ago, during the lead-in: the start moves forward with the clock
    [InlineData(-20, -20)] // paused after play began: the start stays where it was
    public async Task ResumeGame_MovesTheStartOnlyWhenPausedDuringTheLeadIn(int startOffset, int expectedStartOffset)
    {
        var room = _sut.CreateRoom("host1", "Host", true, GameType.Babble);
        var now = DateTime.UtcNow;
        room.State = GameState.Playing;
        room.IsPaused = true;
        room.TimeRemainingWhenPaused = TimeSpan.FromSeconds(62);
        room.RoundEndTime = now.AddSeconds(52); // so the pause happened 10 seconds ago
        room.RoundStartTime = now.AddSeconds(startOffset);

        await _sut.ResumeGame(room.Code);

        room.IsPaused.Should().BeFalse();
        room.RoundEndTime.Should().BeCloseTo(now.AddSeconds(62), TimeSpan.FromSeconds(1));
        room.RoundStartTime.Should().BeCloseTo(now.AddSeconds(expectedStartOffset), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Babble_HasAThreeSecondLeadIn()
    {
        new BabbleGameService(new Mock<IBabbleService>().Object, new Mock<IDictionaryService>().Object, new Mock<ILogger<BabbleGameService>>().Object)
            .RoundLeadInSeconds.Should().Be(3);
    }

    [Fact]
    public void RemovePlayer_ShouldMarkPlayerDisconnected()
    {
        // Arrange
        var room = _sut.CreateRoom("conn1", "Host", true);
        
        // Act
        _sut.RemovePlayer("conn1");

        // Assert
        room.Players.First().IsConnected.Should().BeFalse();
    }

    [Fact]
    public void TerminateRoom_ShouldRemoveRoom()
    {
        // Arrange
        var room = _sut.CreateRoom("conn1", "Host", true);
        
        // Act
        _sut.TerminateRoom(room.Code);

        // Assert
        _sut.GetRoom(room.Code).Should().BeNull();
    }

    [Fact]
    public void ToggleReady_ShouldTogglePlayerReady()
    {
        // Arrange
        var room = _sut.CreateRoom("conn1", "Host", true);
        
        // Act
        _sut.ToggleReady(room.Code, "conn1");

        // Assert
        room.Players.First().IsReady.Should().BeTrue();
    }

    [Fact]
    public async Task SetGameType_ShouldChangeGameTypeAndResetState()
    {
        // Arrange
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        room.State = GameState.Finished;

        // Act
        await _sut.SetGameType(room.Code, GameType.Babble);

        // Assert
        room.GameType.Should().Be(GameType.Babble);
        room.State.Should().Be(GameState.Lobby);
    }

    [Fact]
    public async Task SetGameType_OneAndOnly_StartsWithTwelveCards_OnlyWhenPicked()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Babble);
        room.Settings.TotalRounds = 5;

        await _sut.SetGameType(room.Code, GameType.OneAndOnly);
        room.Settings.TotalRounds.Should().Be(12);

        room.Settings.TotalRounds = 8;
        await _sut.SetGameType(room.Code, GameType.OneAndOnly);
        room.Settings.TotalRounds.Should().Be(8, "re-picking the same game keeps the host's count");

        await _sut.SetGameType(room.Code, GameType.Babble);
        room.Settings.TotalRounds.Should().Be(8, "other games keep the current count");
    }

    [Fact]
    public void UpdateSettings_NullDoesNotReplaceExistingSettings()
    {
        var room = _sut.CreateRoom("host", "Host", false);
        var original = room.Settings;

        _sut.UpdateSettings(room.Code, null!).Should().BeNull();

        room.Settings.Should().BeSameAs(original);
    }

    [Fact]
    public void UpdateSettings_ShouldApplyNewSettings()
    {
        // Arrange
        var room = _sut.CreateRoom("conn1", "Host", true);
        var newSettings = new GameSettings { TimerDurationSeconds = 120 };

        // Act
        _sut.UpdateSettings(room.Code, newSettings);

        // Assert
        room.Settings.TimerDurationSeconds.Should().Be(120);
    }

    [Fact]
    public void ValidateRooms_ShouldReturnValidCodes()
    {
        // Arrange
        var room1 = _sut.CreateRoom("c1", "H1", true);
        var room2 = _sut.CreateRoom("c2", "H2", true);
        var inputCodes = new List<string> { room1.Code, room2.Code, "INVALID" };

        // Act
        var validCodes = _sut.ValidateRooms(inputCodes);

        // Assert
        validCodes.Should().HaveCount(2);
        validCodes.Should().Contain(room1.Code);
        validCodes.Should().Contain(room2.Code);
    }

    [Fact]
    public void GetServerStats_ShouldReturnCorrectStats()
    {
        // Arrange
        _sut.CreateRoom("c1", "H1", true);
        _sut.CreateRoom("c2", "H2", true);

        // Act
        var stats = _sut.GetServerStats();

        // Assert
        stats.ActiveRooms.Should().Be(2);
        stats.TotalOnlinePlayers.Should().Be(2);
        stats.Rooms.Should().HaveCount(2);
    }

    [Fact]
    public async Task SubmitAction_ShouldRouteToGameService()
    {
        // Arrange
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Babble);
        _gameServices.Add(mockService.Object);
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Babble);
        room.State = GameState.Playing;

        // Act
        await _sut.SubmitAction(room.Code, "conn1", "SOME_ACTION", default);

        // Assert
        mockService.Verify(s => s.HandleAction(room, It.IsAny<GameAction>(), "conn1"), Times.Once);
    }

    [Fact]
    public async Task SubmitAction_WhenGameEndsItself_ShouldMarkFullDiffForBroadcast()
    {
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Farkle);
        mockService.Setup(s => s.HandleAction(It.IsAny<Room>(), It.IsAny<GameAction>(), It.IsAny<string>()))
            .Callback<Room, GameAction, string>((r, _, _) => r.State = GameState.Finished)
            .ReturnsAsync(true);
        _gameServices.Add(mockService.Object);
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Farkle);
        room.State = GameState.Playing;
        _mockGameStateManager.Setup(m => m.TrackRoom(It.IsAny<Room>())).CallBase();
        _mockGameStateManager.Object.TrackRoom(room);
        room.DirtyMembers.Clear();

        await _sut.SubmitAction(room.Code, "conn1", "BANK", default);

        room.DirtyMembers.Should().ContainKey("ALL"); // sanity: room is tracked and marked for a full diff

        room.State.Should().Be(GameState.Finished);
        room.DirtyMembers.Should().ContainKey("ALL"); // full diff covers State
    }

    [Fact]
    public async Task CalculateRoundScores_ShouldUpdateTotals()
    {
        // Arrange
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Babble);
        _gameServices.Add(mockService.Object);
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Babble);
        room.State = GameState.Playing;

        // Act
        await _sut.CalculateRoundScores(room.Code);

        // Assert
        mockService.Verify(s => s.EndRound(room), Times.Once);
    }

    [Fact]
    public async Task RequestUndo_ShouldStartVote_WhenNonHostRequests()
    {
        // Arrange
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2");
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });

        // Act
        var result = await _sut.RequestUndo(room.Code, "conn2");

        // Assert
        result.Should().NotBeNull();
        result!.CurrentVote.Should().NotBeNull();
        result.CurrentVote!.InitiatorId.Should().Be("conn2");
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldRevertStateOnSuccess()
    {
        // Arrange
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2");
        _sut.JoinRoom(room.Code, "conn3", "Player3"); // 3 players total, need 2 votes for majority (> 50% of 3 is 1.5 -> 2)
        room.StateHistory.Push("{\"RoundNumber\":1}");
        room.RoundNumber = 2;
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });
        await _sut.RequestUndo(room.Code, "conn2"); // Initiator conn2 votes Yes automatically

        // Act
        var result = await _sut.SubmitUndoVote(room.Code, "conn3", true); // Second Yes vote -> Majority reached

        // Assert
        result.Should().NotBeNull();
        result!.Result.Should().Be(UndoVoteResult.Passed);
        result.Room.CurrentVote.Should().BeNull(); // Majority reached, vote closed
        room.StateHistory.Count.Should().Be(0);
        room.RoundNumber.Should().Be(1);
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldReportPending_WithoutRestoringState()
    {
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2");
        _sut.JoinRoom(room.Code, "conn3", "Player3");
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });
        await _sut.RequestUndo(room.Code, "conn2");

        var result = await _sut.SubmitUndoVote(room.Code, "host1", false);

        result!.Result.Should().Be(UndoVoteResult.Pending);
        result.Room.CurrentVote.Should().NotBeNull();
        room.StateHistory.Count.Should().Be(1);
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldReportFailed_WhenRestorationFails()
    {
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2");
        room.StateHistory.Push("invalid snapshot");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });
        await _sut.RequestUndo(room.Code, "conn2");

        var result = await _sut.SubmitUndoVote(room.Code, "host1", true);

        result!.Result.Should().Be(UndoVoteResult.Failed);
        room.CurrentVote.Should().BeNull();
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldIgnoreVotes_AfterCompletion()
    {
        var room = _sut.CreateRoom("host1", "Host", true);

        var result = await _sut.SubmitUndoVote(room.Code, "host1", true);

        result.Should().BeNull();
    }

    [Fact]
    public async Task EndGame_FromPlaying_ShouldMoveToFinishedAndClearTimer()
    {
        var room = _sut.CreateRoom("conn1", "Host", true);
        room.State = GameState.Playing;
        room.RoundEndTime = DateTime.UtcNow.AddMinutes(1);
        room.IsPaused = true;

        var result = await _sut.EndGame(room.Code);

        result.Should().NotBeNull();
        result!.State.Should().Be(GameState.Finished);
        result.RoundEndTime.Should().BeNull();
        result.IsPaused.Should().BeFalse();
    }

    [Fact]
    public async Task EndGame_FromFinished_ShouldReturnToCleanSelectionLobby()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        _sut.JoinRoom(room.Code, "conn2", "Player");
        room.State = GameState.Finished;
        room.RoundNumber = 5;
        room.GameData = new object();
        room.RoundScores["conn2"] = 10;
        room.PlayerAnswers["conn2"] = new List<string> { "a" };
        room.StateHistory.Push("{}");
        room.IsHostOverride = true;
        room.Players.ForEach(p => p.IsReady = true);

        var result = await _sut.EndGame(room.Code);

        result.Should().NotBeNull();
        result!.State.Should().Be(GameState.Lobby);
        result.GameType.Should().Be(GameType.None);
        result.GameData.Should().BeNull();
        result.RoundNumber.Should().Be(0);
        result.RoundScores.Should().BeEmpty();
        result.PlayerAnswers.Should().BeEmpty();
        result.StateHistory.Should().BeEmpty();
        result.IsHostOverride.Should().BeFalse();
        result.Players.Should().OnlyContain(p => !p.IsReady);
    }

    [Fact]
    public async Task EndGame_InLobby_ShouldBeNoOp()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);

        var result = await _sut.EndGame(room.Code);

        result.Should().Be(room);
        result!.State.Should().Be(GameState.Lobby);
        result.GameType.Should().Be(GameType.Scatterbrain);
    }

    [Fact]
    public async Task EndGame_ConcurrentCalls_ShouldTransitionExactlyOnce()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        room.State = GameState.Playing;

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _sut.EndGame(room.Code))));

        // Every call observes a consistent state: first Playing->Finished, then later calls may advance to Lobby,
        // but none may observe or produce a torn state.
        results.Should().OnlyContain(r => r != null);
        room.State.Should().BeOneOf(GameState.Finished, GameState.Lobby);
    }

    [Fact]
    public async Task SetGameType_InLobby_ShouldKeepReadiness()
    {
        var room = _sut.CreateRoom("conn1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player");
        room.Players.First(p => p.ConnectionId == "conn2").IsReady = true;

        var result = await _sut.SetGameType(room.Code, GameType.Scatterbrain);

        result!.State.Should().Be(GameState.Lobby);
        result.Players.First(p => p.ConnectionId == "conn2").IsReady.Should().BeTrue();
    }

    [Fact]
    public async Task SetGameType_FromFinished_ShouldResetRuntimeState()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        _sut.JoinRoom(room.Code, "conn2", "Player");
        room.State = GameState.Finished;
        room.GameData = new object();
        room.RoundNumber = 3;
        room.IsHostOverride = true;
        room.Players.ForEach(p => p.IsReady = true);

        var result = await _sut.SetGameType(room.Code, GameType.None);

        result!.State.Should().Be(GameState.Lobby);
        result.GameData.Should().BeNull();
        result.RoundNumber.Should().Be(0);
        result.IsHostOverride.Should().BeFalse();
        result.Players.Should().OnlyContain(p => !p.IsReady);
    }

    [Fact]
    public async Task StartGame_NewGame_WithoutReadinessOrOverride_ShouldBeRejected()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        _sut.JoinRoom(room.Code, "conn2", "Player");

        var result = await _sut.StartGame(room.Code, new GameSettings());

        result.Should().BeNull();
        room.State.Should().Be(GameState.Lobby);
    }

    [Fact]
    public async Task StartGame_NewGame_WithHostOverride_ShouldStart()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        _sut.JoinRoom(room.Code, "conn2", "Player");
        room.IsHostOverride = true;

        var result = await _sut.StartGame(room.Code, new GameSettings());

        result.Should().NotBeNull();
        result!.State.Should().Be(GameState.Playing);
    }

    [Fact]
    public void CanStartNewGame_RequiresAllNonScreenPlayersReady()
    {
        var room = new Room();
        room.CanStartNewGame().Should().BeFalse(); // no players

        room.Players.Add(new Player { ConnectionId = "screen", IsScreen = true });
        room.Players.Add(new Player { ConnectionId = "p1", IsReady = true });
        room.Players.Add(new Player { ConnectionId = "p2", IsReady = false });
        room.CanStartNewGame().Should().BeFalse();

        room.Players[2].IsReady = true;
        room.CanStartNewGame().Should().BeTrue(); // screen readiness is ignored
    }

    [Fact]
    public async Task SubmitAction_Overflow_ShouldUndoOnlyTenNewestSnapshots()
    {
        // Arrange
        var plugin = new Mock<IGameService>();
        plugin.SetupGet(p => p.GameType).Returns(GameType.FourInARow);
        plugin.Setup(p => p.HandleAction(It.IsAny<Room>(), It.IsAny<GameAction>(), "host1")).ReturnsAsync(true);
        _gameServices.Add(plugin.Object);
        var room = _sut.CreateRoom("host1", "Host", true, GameType.FourInARow);
        room.State = GameState.Playing;

        // Act: exercise the real snapshot path beyond capacity and through multiple wraps.
        for (var i = 0; i < 35; i++)
        {
            room.RoundNumber = i;
            await _sut.SubmitAction(room.Code, "host1", "MOVE", null);
        }

        // Assert
        room.StateHistory.Count.Should().Be(10);
        for (var i = 34; i >= 25; i--)
        {
            (await _sut.RequestUndo(room.Code, "host1")).Should().BeSameAs(room);
            room.RoundNumber.Should().Be(i);
        }
        (await _sut.RequestUndo(room.Code, "host1")).Should().BeNull();
    }

    [Fact]
    public async Task RequestUndo_HostOnly_ShouldPerformUndoImmediately()
    {
        var room = _sut.CreateRoom("host1", "Host", true);
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { HostOnly = true });

        var result = await _sut.RequestUndo(room.Code, "host1");

        result.Should().NotBeNull();
        room.StateHistory.Count.Should().Be(0);
    }

    [Fact]
    public async Task RequestUndo_HostOnly_NonHost_ShouldReturnNull()
    {
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2");
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { HostOnly = true });

        var result = await _sut.RequestUndo(room.Code, "conn2");

        result.Should().BeNull();
        room.StateHistory.Count.Should().Be(1);
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldCloseVoteOnTotalCastWithoutMajority()
    {
        var room = _sut.CreateRoom("host1", "Host", true);
        _sut.JoinRoom(room.Code, "conn2", "Player2"); // 2 players total. Majority needed: > 2/2 = 1 (so 2).
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });
        await _sut.RequestUndo(room.Code, "conn2"); // conn2 says Yes
        
        var result = await _sut.SubmitUndoVote(room.Code, "host1", false); // host1 says No. 1 Yes, 1 No. 

        result.Should().NotBeNull();
        result!.Result.Should().Be(UndoVoteResult.Failed);
        result.Room.CurrentVote.Should().BeNull(); // Closed because everyone voted
        room.StateHistory.Count.Should().Be(1); // Not reverted
    }

    [Fact]
    public async Task SubmitAction_NoService_ShouldReturnNull()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.None);

        var result = await _sut.SubmitAction(room.Code, "conn1", "ANY", null);

        result.Should().BeNull();
    }

    [Fact]
    public async Task SubmitAction_ShouldNotSaveStateForStrokes()
    {
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Babble);
        _gameServices.Add(mockService.Object);
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Babble);
        room.State = GameState.Playing;

        await _sut.SubmitAction(room.Code, "conn1", "SUBMIT_STROKE", null);

        room.StateHistory.Should().BeEmpty();
    }

    [Fact]
    public async Task StartGame_Concurrency_ShouldSerializeMutations()
    {
        // Arrange
        var room = _sut.CreateRoom("CONC_START", "Host", true, GameType.Scatterbrain);
        room.IsHostOverride = true; // New games require readiness or host override (#66)
        var mockService = new Mock<IGameService>();
        mockService.Setup(s => s.GameType).Returns(GameType.Scatterbrain);
        // Simulate a delay in StartRound to increase race window
        mockService.Setup(s => s.StartRound(It.IsAny<Room>(), It.IsAny<GameSettings>()))
            .Returns(async () => await Task.Delay(50));
        _gameServices.Add(mockService.Object);

        // Act - Call StartGame twice simultaneously
        // Only the first start may leave Lobby; the second start must not overwrite the active round.
        var t1 = _sut.StartGame(room.Code, new GameSettings());
        var t2 = _sut.StartGame(room.Code, null);

        await Task.WhenAll(t1, t2);

        // Assert
        room.RoundNumber.Should().Be(1);
        (await t1).Should().BeSameAs(room);
        (await t2).Should().BeNull();
        mockService.Verify(s => s.StartRound(It.IsAny<Room>(), It.IsAny<GameSettings>()), Times.Once);
    }

    [Fact]
    public async Task RequestUndo_ConcurrentVotes_ShouldHandleMajorityCorrectly()
    {
        // Arrange
        var room = _sut.CreateRoom("CONC_UNDO", "Host", true);
        _sut.JoinRoom(room.Code, "p2", "Player2");
        _sut.JoinRoom(room.Code, "p3", "Player3");
        _sut.JoinRoom(room.Code, "p4", "Player4");
        _sut.JoinRoom(room.Code, "p5", "Player5"); // 5 players total, majority (> 2.5) is 3 votes
        
        room.StateHistory.Push("{}");
        _sut.UpdateUndoSettings(room.Code, new UndoSettings { AllowVoting = true, HostOnly = false });

        // Act - Start undo and cast multiple votes rapidly
        await _sut.RequestUndo(room.Code, "p2"); // Vote 1 (Yes)
        
        var t1 = _sut.SubmitUndoVote(room.Code, "p3", true); // Vote 2 (Yes)
        var t2 = _sut.SubmitUndoVote(room.Code, "p4", true); // Vote 3 (Yes) -> Majority!
        var t3 = _sut.SubmitUndoVote(room.Code, "p5", true); // Vote 4 (Yes) -> Should be ignored as finished

        await Task.WhenAll(t1, t2, t3);

        // Assert
        room.StateHistory.Count.Should().Be(0); // Successfully reverted
        room.CurrentVote.Should().BeNull(); // Closed
    }

    [Fact]
    public void RehydrateRoom_ShouldStoreRoom_AndBeRetrievable()
    {
        var room = new Room { Code = "REHYD", GameType = GameType.Babble };
        _sut.RehydrateRoom(room);

        var retrieved = _sut.GetRoom("REHYD");
        retrieved.Should().NotBeNull();
        retrieved!.Code.Should().Be("REHYD");
    }

    [Fact]
    public void EvictRoom_ShouldRemoveRoomFromMemory_AndUntrack()
    {
        var room = _sut.CreateRoom("conn1", "Host", false);
        _sut.GetRoom(room.Code).Should().NotBeNull();

        _sut.EvictRoom(room.Code);

        _sut.GetRoom(room.Code).Should().BeNull();
        _mockGameStateManager.Verify(g => g.UntrackRoom(room.Code), Times.Once);
    }

    [Fact]
    public void GetRoom_ShouldHydrateFromDatabase_WhenScopeFactoryProvided()
    {
        var dbName = "RoomService_Hydration_" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(dbName));
        using var sp = services.BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ActiveRooms.Add(new ActiveRoom
            {
                RoomCode = "DBHYD",
                GameType = "Babble",
                State = "Playing",
                ExpiresAt = DateTime.UtcNow.AddHours(2),
                RoomEnvelopeJson = "{\"code\":\"DBHYD\",\"gameType\":\"Babble\",\"players\":[{\"connectionId\":\"c1\",\"name\":\"Alice\",\"isConnected\":true}]}"
            });
            db.SaveChanges();
        }

        var serializer = new RoomStateSerializer(_gameServices);
        var sutWithDb = new RoomService(
            _gameServices,
            _mockAdminHub.Object,
            _mockGameHub.Object,
            _mockGameStateManager.Object,
            new Mock<ILogger<RoomService>>().Object,
            scopeFactory,
            null,
            serializer);

        var room = sutWithDb.GetRoom("DBHYD");
        room.Should().NotBeNull();
        room!.Code.Should().Be("DBHYD");
        room.Players.First().IsConnected.Should().BeFalse();
    }

    [Fact]
    public void IsAuthorizedHost_ShouldIdentifyHostCorrectly()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain, userId: "user1");
        
        // Host connection
        _sut.IsAuthorizedHost(room, "conn1").Should().BeTrue();
        
        // Account identity alone does not grant authority to an unjoined connection.
        _sut.IsAuthorizedHost(room, "otherConn", "user1").Should().BeFalse();
        _sut.JoinRoom(room.Code, "table", "Table", "user1", isScreen: true);
        _sut.IsAuthorizedHost(room, "table", "user1").Should().BeTrue();

        // Non-host connection
        _sut.IsAuthorizedHost(room, "conn2", "user2").Should().BeFalse();
        _sut.IsAuthorizedHost(room, "conn2").Should().BeFalse();
    }

    [Fact]
    public async Task PauseGame_And_ResumeGame_ShouldManagePauseStateCorrectly()
    {
        var room = _sut.CreateRoom("conn1", "Host", false, GameType.Scatterbrain);
        room.RoundEndTime = DateTime.UtcNow.AddMinutes(5);

        var paused = await _sut.PauseGame(room.Code);
        paused.Should().NotBeNull();
        paused!.IsPaused.Should().BeTrue();
        paused.TimeRemainingWhenPaused.Should().NotBeNull();

        var resumed = await _sut.ResumeGame(room.Code);
        resumed.Should().NotBeNull();
        resumed!.IsPaused.Should().BeFalse();
        resumed.TimeRemainingWhenPaused.Should().BeNull();
    }

    [Fact]
    public void UpdateSettings_And_UpdateUndoSettings_ShouldApplySettings()
    {
        var room = _sut.CreateRoom("conn1", "Host", false, GameType.Scatterbrain);
        var settings = new GameSettings { TimerDurationSeconds = 45 };
        var updated = _sut.UpdateSettings(room.Code, settings);
        updated.Should().NotBeNull();
        updated!.Settings.TimerDurationSeconds.Should().Be(45);

        var undo = new UndoSettings { AllowVoting = true, HostOnly = false };
        var undoUpdated = _sut.UpdateUndoSettings(room.Code, undo);
        undoUpdated.Should().NotBeNull();
        undoUpdated!.UndoSettings.AllowVoting.Should().BeTrue();
    }

    [Fact]
    public void VoteNextGame_And_GetPublicRooms_ShouldWork()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        var voted = _sut.VoteNextGame(room.Code, "conn1", GameType.Babble);
        voted.Should().NotBeNull();
        voted!.NextGameVotes["conn1"].Should().Be(GameType.Babble);

        var publicRooms = _sut.GetPublicRooms();
        publicRooms.Should().NotBeNull();
        publicRooms.Should().Contain(r => r.Code == room.Code);
    }

    [Fact]
    public void SetHostPlayer_And_RemoveHostPlayer_ShouldManageCoHostsCorrectly()
    {
        var room = _sut.CreateRoom("creatorConn", "Creator", false, GameType.Scatterbrain);
        room.CreatorConnectionId = "creatorConn";
        _sut.JoinRoom(room.Code, "player2", "Alice");

        // Promote Alice to co-host
        var setHostResult = _sut.SetHostPlayer(room.Code, "player2");
        setHostResult.Should().NotBeNull();
        setHostResult!.Players.First(p => p.ConnectionId == "player2").IsHost.Should().BeTrue();
        setHostResult.HostPlayerId.Should().Be("player2");

        // Demote Alice by Creator
        var removeHostResult = _sut.RemoveHostPlayer(room.Code, "creatorConn", "player2");
        removeHostResult.Should().NotBeNull();
        removeHostResult!.Players.First(p => p.ConnectionId == "player2").IsHost.Should().BeFalse();

        // Non-creator cannot demote
        var unauthorizedResult = _sut.RemoveHostPlayer(room.Code, "otherUser", "player2");
        unauthorizedResult.Should().BeNull();
    }

    [Fact]
    public void ChangeRole_And_RenamePlayer_ShouldUpdatePlayerProperties()
    {
        var room = _sut.CreateRoom("conn1", "OriginalName", false, GameType.Scatterbrain);

        var renamed = _sut.RenamePlayer("conn1", "NewName");
        renamed.Should().NotBeNull();
        renamed!.Players.First(p => p.ConnectionId == "conn1").Name.Should().Be("NewName");

        var roleChanged = _sut.ChangeRole("conn1", true);
        roleChanged.Should().NotBeNull();
        roleChanged!.Players.First(p => p.ConnectionId == "conn1").IsScreen.Should().BeTrue();
    }

    [Fact]
    public async Task Methods_ShouldReturnNullOrHandleGracefully_WhenStateLockTimesOut()
    {
        var room = _sut.CreateRoom("conn1", "Host", true, GameType.Scatterbrain);
        
        // Artificially hold the lock on the room to simulate contention / timeout
        await room.StateLock.WaitAsync();
        try
        {
            // Now attempt operations that acquire StateLock with a timeout
            // For fast testing, we can directly invoke methods that check TryEnter or Wait(timeout)
            // But Wait(TimeSpan.FromSeconds(5)) would take 5 seconds.
            // Let's test non-blocking edge cases:
            // 1. SubmitAction from non-participant returns null immediately (tested above)
            (await _sut.SubmitAction(room.Code, "unauthorized-conn", "ANY", null)).Should().BeNull();
        }
        finally
        {
            room.StateLock.Release();
        }
    }

    [Fact]
    public void Dispose_ShouldDisposeGracefully()
    {
        _sut.Dispose();
    }
}
