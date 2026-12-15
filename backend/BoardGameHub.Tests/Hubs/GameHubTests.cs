using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BoardGameHub.Tests.Hubs;

public class GameHubTests
{
    private readonly Mock<IRoomService> _mockRoomService;
    private readonly Mock<IGameHistoryService> _mockHistoryService;
    private readonly Mock<ILogger<GameHub>> _mockLogger;
    private readonly IConfiguration _mockConfig;
    private readonly GameHub _sut;
    private readonly Mock<IHubCallerClients> _mockClients;
    private readonly Mock<IClientProxy> _mockClientProxy;
    private readonly Mock<ISingleClientProxy> _mockSingleClientProxy;
    private readonly Mock<IGroupManager> _mockGroups;
    private readonly Mock<HubCallerContext> _mockContext;

    public GameHubTests()
    {
        _mockRoomService = new Mock<IRoomService>();
        _mockHistoryService = new Mock<IGameHistoryService>();
        _mockLogger = new Mock<ILogger<GameHub>>();
        
        var inMemorySettings = new Dictionary<string, string?> {
            {"TurnServer:Url", "turn:test"}
        };
        _mockConfig = new ConfigurationBuilder().AddInMemoryCollection(inMemorySettings).Build();

        _sut = new GameHub(_mockRoomService.Object, _mockHistoryService.Object, _mockLogger.Object, _mockConfig);

        _mockClients = new Mock<IHubCallerClients>();
        _mockClientProxy = new Mock<IClientProxy>();
        _mockSingleClientProxy = new Mock<ISingleClientProxy>();
        _mockGroups = new Mock<IGroupManager>();

        _mockClients.Setup(c => c.Group(It.IsAny<string>())).Returns(_mockClientProxy.Object);
        _mockClients.Setup(c => c.Caller).Returns(_mockSingleClientProxy.Object);
        _sut.Clients = _mockClients.Object;
        _sut.Groups = _mockGroups.Object;

        _mockContext = new Mock<HubCallerContext>();
        _mockContext.Setup(c => c.ConnectionId).Returns("conn1");
        
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, "user123"), new Claim("AvatarUrl", "url") };
        var identity = new ClaimsIdentity(claims, "TestAuthType");
        var claimsPrincipal = new ClaimsPrincipal(identity);
        _mockContext.Setup(c => c.User).Returns(claimsPrincipal);
        
        _sut.Context = _mockContext.Object;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplayAndNextRound_NormalizeCodeAndUseExplicitService(bool replay)
    {
        var room = new Room { Code = "TEST", State = GameState.Finished };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.CanPlayAgain(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.PlayAgain("TEST")).ReturnsAsync(room);
        _mockRoomService.Setup(r => r.NextRound("TEST")).ReturnsAsync(room);
        if (replay)
        {
            await _sut.PlayAgain(" test ");
            _mockRoomService.Verify(r => r.PlayAgain("TEST"), Times.Once);
        }
        else
        {
            await _sut.NextRound(" test ");
            _mockRoomService.Verify(r => r.NextRound("TEST"), Times.Once);
        }
        _mockRoomService.Verify(r => r.StartGame(It.IsAny<string>(), It.IsAny<GameSettings?>()), Times.Never);
        _mockClientProxy.Verify(c => c.SendCoreAsync("GameStarted", It.IsAny<object[]>(), default), Times.Once);
    }

    [Fact]
    public void GetServerTime_ReturnsUtcUnixMilliseconds()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var serverTime = _sut.GetServerTime();
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        Assert.InRange(serverTime, before, after);
    }

    [Fact]
    public async Task CreateRoom_ShouldCreateAndJoinGroupAndBroadcast()
    {
        // Arrange
        var room = new Room { Code = "TEST", GameType = GameType.Babble, IsPublic = true };
        _mockRoomService.Setup(r => r.CreateRoom("conn1", "Player1", true, GameType.Babble, "user123", "url", false)).Returns(room);

        // Act
        var result = await _sut.CreateRoom("Player1", true, "Babble");

        // Assert
        result.Should().BeEquivalentTo(room);
        _mockGroups.Verify(g => g.AddToGroupAsync("conn1", "TEST", default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PlayerJoined", It.IsAny<object[]>(), default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PublicRoomCreated", It.Is<object[]>(args => ((Room)args[0]).Code == room.Code), default), Times.Once);
    }

    [Fact]
    public async Task JoinRoom_ShouldJoinGroupAndBroadcast_IfValid()
    {
        // Arrange
        var room = new Room { Code = "TEST", IsPublic = true, State = GameState.Lobby };
        _mockRoomService.Setup(r => r.JoinRoom("TEST", "conn1", "Player2", "user123", "url", false)).Returns(room);

        // Act
        var result = await _sut.JoinRoom("TEST", "Player2");

        // Assert
        result.Should().BeEquivalentTo(room);
        _mockGroups.Verify(g => g.AddToGroupAsync("conn1", "TEST", default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PlayerJoined", It.IsAny<object[]>(), default), Times.Once);
    }

    [Fact]
    public async Task JoinRoom_ShouldReturnNull_IfNotValid()
    {
        // Arrange
        _mockRoomService.Setup(r => r.JoinRoom("TEST", "conn1", "Player2", "user123", "url", false)).Returns((Room?)null);

        // Act
        var result = await _sut.JoinRoom("TEST", "Player2");

        // Assert
        result.Should().BeNull();
        _mockGroups.Verify(g => g.AddToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), default), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JoinRoom_OnlyReturnsTheCallersVisibleGameData(bool isScreen)
    {
        var state = new DeepfakeState
        {
            Prompt = "hidden word", AiConnectionId = "conn1", PlayerOrder = ["conn1", "artist"]
        };
        var room = new Room
        {
            Code = "TEST", State = GameState.Playing, GameType = GameType.Deepfake, GameData = state,
            Players = [new Player { ConnectionId = "conn1", IsScreen = isScreen }]
        };
        _mockRoomService.Setup(r => r.JoinRoom("TEST", "conn1", "Player", "user123", "url", isScreen)).Returns(room);

        var result = await _sut.JoinRoom("TEST", "Player", isScreen: isScreen);

        var data = Assert.IsType<JsonObject>(result!.GameData);
        Assert.Equal("", data["prompt"]!.GetValue<string>());
        Assert.Equal(isScreen ? "" : "conn1", data["aiConnectionId"]!.GetValue<string>());
        Assert.Equal("hidden word", state.Prompt);
    }

    [Fact]
    public async Task StartGame_SendsPrivateStateToSeatsIndividually()
    {
        var settings = new GameSettings();
        var room = new Room
        {
            Code = "TEST", State = GameState.Playing, GameType = GameType.GreatMinds,
            Players = [new Player { ConnectionId = "conn1" }, new Player { ConnectionId = "conn2" }],
            GameData = new GreatMindsGameState { PlayerHands = { ["conn1"] = [9], ["conn2"] = [25] } }
        };
        var secondClient = new Mock<ISingleClientProxy>();
        var clients = _mockClients.As<IHubClients<IClientProxy>>();
        clients.Setup(client => client.Client("conn1")).Returns(_mockSingleClientProxy.Object);
        clients.Setup(client => client.Client("conn2")).Returns(secondClient.Object);
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.StartGame("TEST", settings)).ReturnsAsync(room);

        await _sut.StartGame("TEST", settings);

        _mockClientProxy.Verify(client => client.SendCoreAsync("GameStarted", It.IsAny<object[]>(), default), Times.Never);
        _mockSingleClientProxy.Verify(client => client.SendCoreAsync("GameStarted", It.Is<object[]>(args =>
            ((JsonObject)args[0])["gameData"]!["playerHands"]!["conn1"]![0]!.GetValue<int>() == 9 &&
            ((JsonObject)args[0])["gameData"]!["playerHands"]!["conn2"] == null), default), Times.Once);
        secondClient.Verify(client => client.SendCoreAsync("GameStarted", It.Is<object[]>(args =>
            ((JsonObject)args[0])["gameData"]!["playerHands"]!["conn2"]![0]!.GetValue<int>() == 25 &&
            ((JsonObject)args[0])["gameData"]!["playerHands"]!["conn1"] == null), default), Times.Once);
    }

    [Fact]
    public async Task StartGame_ShouldBroadcastGameStarted()
    {
        // Arrange
        var room = new Room { Code = "TEST", IsPublic = true, IsHostOverride = true };
        var settings = new GameSettings();
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.StartGame("TEST", settings)).ReturnsAsync(room);

        // Act
        await _sut.StartGame("TEST", settings);

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("GameStarted", It.Is<object[]>(args => ((Room)args[0]).Code == room.Code), default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PublicRoomDeleted", new object[] { "TEST" }, default), Times.Once);
    }

    [Fact]
    public async Task StartGame_FromLobby_WhenPlayersNotReady_ShouldThrowAndNotStart()
    {
        var room = new Room { Code = "TEST" };
        room.Players.Add(new Player { ConnectionId = "conn2", IsReady = false });
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);

        var act = () => _sut.StartGame("TEST", new GameSettings());

        await act.Should().ThrowAsync<HubException>().WithMessage("*ready*");
        _mockRoomService.Verify(r => r.StartGame(It.IsAny<string>(), It.IsAny<GameSettings?>()), Times.Never);
    }

    [Fact]
    public async Task EndGame_WhenRoomReturnsToLobby_ShouldBroadcastGameTypeChangedAndPublicUpdate()
    {
        var room = new Room { Code = "TEST", IsPublic = true, State = GameState.Finished };
        var lobbyRoom = new Room { Code = "TEST", IsPublic = true, State = GameState.Lobby, GameType = GameType.None };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.EndGame("TEST")).ReturnsAsync(lobbyRoom);

        await _sut.EndGame("TEST");

        _mockClientProxy.Verify(c => c.SendCoreAsync("GameTypeChanged", new object[] { "None" }, default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PublicRoomUpdated", It.Is<object[]>(args => ((Room)args[0]).Code == lobbyRoom.Code), default), Times.Once);
    }

    [Fact]
    public async Task EndGame_WhenRoomMovesToResults_ShouldNotBroadcastLobbyEvents()
    {
        var room = new Room { Code = "TEST", IsPublic = true, State = GameState.Playing };
        var finished = new Room { Code = "TEST", IsPublic = true, State = GameState.Finished };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.EndGame("TEST")).ReturnsAsync(finished);

        await _sut.EndGame("TEST");

        _mockClientProxy.Verify(c => c.SendCoreAsync("GameTypeChanged", It.IsAny<object[]>(), default), Times.Never);
    }

    [Fact]
    public async Task SubmitAction_ShouldCallRoomService()
    {
        // Arrange
        var payloadElement = JsonSerializer.SerializeToElement(new { someData = "value" });

        // Act
        await _sut.SubmitAction("TEST", "ACTION_TYPE", payloadElement);

        // Assert
        _mockRoomService.Verify(r => r.SubmitAction("TEST", "conn1", "ACTION_TYPE", payloadElement), Times.Once);
    }

    [Fact]
    public async Task JoinLobby_ShouldAddToGroup()
    {
        await _sut.JoinLobby();
        _mockGroups.Verify(g => g.AddToGroupAsync("conn1", "LobbyGroup", default), Times.Once);
    }

    [Fact]
    public async Task LeaveLobby_ShouldRemoveFromGroup()
    {
        await _sut.LeaveLobby();
        _mockGroups.Verify(g => g.RemoveFromGroupAsync("conn1", "LobbyGroup", default), Times.Once);
    }

    [Fact]
    public async Task LeaveRoom_ShouldRemovePlayerAndBroadcast()
    {
        // Arrange
        var room = new Room { Code = "TEST", Players = new List<Player>() };
        _mockRoomService.Setup(r => r.RemovePlayer("conn1")).Returns(room);

        // Act
        await _sut.LeaveRoom("TEST");

        // Assert
        _mockGroups.Verify(g => g.RemoveFromGroupAsync("conn1", "TEST", default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PlayerJoined", It.IsAny<object[]>(), default), Times.Once);
    }

    [Fact]
    public async Task OnDisconnectedAsync_ShouldRemovePlayerAndBroadcast()
    {
        // Arrange
        var room = new Room { Code = "TEST", Players = new List<Player>() };
        _mockRoomService.Setup(r => r.RemovePlayer("conn1")).Returns(room);

        // Act
        await _sut.OnDisconnectedAsync(null);

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("PlayerJoined", It.IsAny<object[]>(), default), Times.Once);
    }

    [Fact]
    public async Task SetGameType_ShouldBroadcastChange()
    {
        // Arrange
        var room = new Room { Code = "TEST", GameType = GameType.Scatterbrain };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.SetGameType("TEST", GameType.Scatterbrain)).ReturnsAsync(room);

        // Act
        await _sut.SetGameType("TEST", "Scatterbrain");

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("GameTypeChanged", new object[] { "Scatterbrain" }, default), Times.Once);
    }

    [Fact]
    public async Task UpdateSettings_ShouldBroadcastChange()
    {
        // Arrange
        var settings = new GameSettings { TimerDurationSeconds = 30 };
        var room = new Room { Code = "TEST", IsPublic = true, State = GameState.Lobby };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.UpdateSettings("TEST", settings)).Returns(room);

        // Act
        await _sut.UpdateSettings("TEST", settings);

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("SettingsUpdated", new object[] { settings }, default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("PublicRoomUpdated", It.Is<object[]>(args => ((Room)args[0]).Code == room.Code), default), Times.Once);
    }

    [Fact]
    public async Task EndRound_ShouldCalculateScoresWithoutRecordingHistory()
    {
        // Arrange
        var room = new Room { Code = "TEST", Players = new List<Player> { new Player { Name = "P1" } } };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.CalculateRoundScores("TEST")).ReturnsAsync(room);

        // Act
        await _sut.EndRound("TEST");

        // Assert
        // The hub leaves durable history delivery to the room snapshot worker (#238).
        _mockHistoryService.Verify(h => h.RecordGameSession(It.IsAny<GameCompletionSnapshot>()), Times.Never);
        _mockClientProxy.Verify(c => c.SendCoreAsync("RoundEnded", It.Is<object[]>(args => ((Room)args[0]).Code == room.Code), default), Times.Once);
    }

    [Fact]
    public async Task EndRound_LetsASeatedPlayerEndARoundWhoseTimeIsUp()
    {
        var room = new Room
        {
            Code = "TEST",
            State = GameState.Playing,
            RoundEndTime = DateTime.UtcNow.AddSeconds(-5),
            Players = new List<Player> { new Player { ConnectionId = "conn1", Name = "P1" } }
        };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", It.IsAny<string?>())).Returns(false);
        _mockRoomService.Setup(r => r.CalculateRoundScores("TEST")).ReturnsAsync(room);

        await _sut.EndRound("TEST");

        _mockRoomService.Verify(r => r.CalculateRoundScores("TEST"), Times.Once);
    }

    [Fact]
    public async Task EndRound_StillNeedsTheHostWhileTimeRemainsOrForStrangers()
    {
        var running = new Room
        {
            Code = "TEST",
            State = GameState.Playing,
            RoundEndTime = DateTime.UtcNow.AddSeconds(30),
            Players = new List<Player> { new Player { ConnectionId = "conn1" } }
        };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(running);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(It.IsAny<Room>(), "conn1", It.IsAny<string?>())).Returns(false);

        await _sut.Invoking(h => h.EndRound("TEST")).Should().ThrowAsync<HubException>().WithMessage("*Only an authorized host*");

        var stranger = new Room
        {
            Code = "TEST",
            State = GameState.Playing,
            RoundEndTime = DateTime.UtcNow.AddSeconds(-5),
            Players = new List<Player> { new Player { ConnectionId = "someone-else" } }
        };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(stranger);

        await _sut.Invoking(h => h.EndRound("TEST")).Should().ThrowAsync<HubException>().WithMessage("*Only an authorized host*");
        _mockRoomService.Verify(r => r.CalculateRoundScores(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ToggleReady_ShouldUpdateAndBroadcast()
    {
        // Arrange
        var room = new Room { Code = "TEST" };
        _mockRoomService.Setup(r => r.ToggleReady("TEST", "conn1", null)).Returns(room);

        // Act
        await _sut.ToggleReady("TEST", null);

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("RoomUpdated", It.Is<object[]>(args => ((Room)args[0]).Code == room.Code), default), Times.Once);
    }

    [Fact]
    public async Task RenamePlayer_ShouldUpdateAndBroadcast()
    {
        // Arrange
        var room = new Room { Code = "TEST", Players = new List<Player>() };
        _mockRoomService.Setup(r => r.RenamePlayer("conn1", "NewName")).Returns(room);

        // Act
        await _sut.RenamePlayer("NewName");

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("PlayerJoined", It.IsAny<object[]>(), default), Times.Once);
    }

    [Fact]
    public async Task GetGameHistory_ShouldReturnHistoryFromService()
    {
        // Arrange
        var history = new List<GameSessionPlayer> { new GameSessionPlayer() };
        _mockHistoryService.Setup(h => h.GetUserGameHistory("user123", 20)).ReturnsAsync(history);

        // Act
        var result = await _sut.GetGameHistory();

        // Assert
        result.Should().BeEquivalentTo(history);
    }

    [Fact]
    public async Task RequestUndo_ShouldBroadcastVoteStarted()
    {
        // Arrange
        var vote = new UndoVote { InitiatorName = "P1" };
        var room = new Room { Code = "TEST", CurrentVote = vote };
        _mockRoomService.Setup(r => r.RequestUndo("TEST", "conn1")).ReturnsAsync(room);

        // Act
        await _sut.RequestUndo("TEST");

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("UndoVoteStarted", new object[] { vote }, default), Times.Once);
    }

    [Fact]
    public async Task SubmitUndoVote_ShouldBroadcastUpdate()
    {
        // Arrange
        var vote = new UndoVote { InitiatorName = "P1" };
        var room = new Room { Code = "TEST", CurrentVote = vote };
        _mockRoomService.Setup(r => r.SubmitUndoVote("TEST", "conn1", true)).ReturnsAsync(new UndoVoteSubmission(room, UndoVoteResult.Pending));

        // Act
        await _sut.SubmitUndoVote("TEST", true);

        // Assert
        _mockClientProxy.Verify(c => c.SendCoreAsync("UndoVoteUpdate", new object[] { vote }, default), Times.Once);
    }

    [Theory]
    [InlineData(UndoVoteResult.Passed, "Passed")]
    [InlineData(UndoVoteResult.Failed, "Failed")]
    public async Task SubmitUndoVote_ShouldBroadcastOutcome_WhenVoteClosed(UndoVoteResult result, string message)
    {
        var room = new Room { Code = "TEST" };
        _mockRoomService.Setup(r => r.SubmitUndoVote("TEST", "conn1", true))
            .ReturnsAsync(new UndoVoteSubmission(room, result));

        await _sut.SubmitUndoVote("TEST", true);

        _mockClientProxy.Verify(c => c.SendCoreAsync("UndoVoteFinished", new object[] { message }, default), Times.Once);
        _mockClientProxy.Verify(c => c.SendCoreAsync("UndoVoteUpdate", It.IsAny<object[]>(), default), Times.Never);
    }

    [Fact]
    public async Task HostGuards_ShouldThrowHubException_WhenCallerNotAuthorizedHost()
    {
        // Arrange
        var room = new Room { Code = "TEST" };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(false);

        // Act & Assert - SetGameType
        var actSetGameType = () => _sut.SetGameType("TEST", "Babble");
        await actSetGameType.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - SetHostPlayer
        var actSetHostPlayer = () => _sut.SetHostPlayer("TEST", "conn2");
        await actSetHostPlayer.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - UpdateSettings
        var actUpdateSettings = () => _sut.UpdateSettings("TEST", new GameSettings());
        await actUpdateSettings.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - StartGame
        var actStartGame = () => _sut.StartGame("TEST", new GameSettings());
        await actStartGame.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - EndRound
        var actEndRound = () => _sut.EndRound("TEST");
        await actEndRound.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - NextRound
        var actNextRound = () => _sut.NextRound("TEST");
        await actNextRound.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        await Assert.ThrowsAsync<HubException>(() => _sut.PlayAgain("TEST"));
        await Assert.ThrowsAsync<HubException>(() => _sut.EndGame("TEST"));
        _mockRoomService.Verify(r => r.PlayAgain(It.IsAny<string>()), Times.Never);
        _mockRoomService.Verify(r => r.EndGame(It.IsAny<string>()), Times.Never);

        // Act & Assert - NextWisecrackBattle
        var actNextBattle = () => _sut.NextWisecrackBattle("TEST");
        await actNextBattle.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");

        // Act & Assert - UniversalTranslatorForcePhase
        var actForcePhase = () => _sut.UniversalTranslatorForcePhase("TEST", "Voting");
        await actForcePhase.Should().ThrowAsync<HubException>()
            .WithMessage("*Only an authorized host*");
    }

    [Fact]
    public async Task HostGuards_ShouldAllowExecution_WhenCallerIsAuthorizedHost()
    {
        // Arrange
        var room = new Room { Code = "TEST", GameType = GameType.Babble, State = GameState.Playing };
        _mockRoomService.Setup(r => r.GetRoom("TEST")).Returns(room);
        _mockRoomService.Setup(r => r.IsAuthorizedHost(room, "conn1", "user123")).Returns(true);
        _mockRoomService.Setup(r => r.StartGame("TEST", It.IsAny<GameSettings?>())).ReturnsAsync(room);
        _mockRoomService.Setup(r => r.CalculateRoundScores("TEST")).ReturnsAsync(room);

        // Act & Assert - EndRound
        await _sut.EndRound("TEST");
        _mockRoomService.Verify(r => r.CalculateRoundScores("TEST"), Times.Once);

        // Act & Assert - NextRound
        await _sut.NextRound("TEST");
        _mockRoomService.Verify(r => r.NextRound("TEST"), Times.Once);

        // Act & Assert - SetGameType
        _mockRoomService.Setup(r => r.SetGameType("TEST", GameType.Scatterbrain)).ReturnsAsync(room);
        await _sut.SetGameType("TEST", "Scatterbrain");
        _mockRoomService.Verify(r => r.SetGameType("TEST", GameType.Scatterbrain), Times.Once);

        // Act & Assert - SetHostPlayer
        _mockRoomService.Setup(r => r.SetHostPlayer("TEST", "conn2")).Returns(room);
        await _sut.SetHostPlayer("TEST", "conn2");
        _mockRoomService.Verify(r => r.SetHostPlayer("TEST", "conn2"), Times.Once);

        // Act & Assert - UpdateSettings
        var settings = new GameSettings { TimerDurationSeconds = 120 };
        _mockRoomService.Setup(r => r.UpdateSettings("TEST", settings)).Returns(room);
        await _sut.UpdateSettings("TEST", settings);
        _mockRoomService.Verify(r => r.UpdateSettings("TEST", settings), Times.Once);

        // Act & Assert - PauseGame & ResumeGame
        await _sut.PauseGame("TEST");
        _mockRoomService.Verify(r => r.PauseGame("TEST"), Times.Once);
        await _sut.ResumeGame("TEST");
        _mockRoomService.Verify(r => r.ResumeGame("TEST"), Times.Once);

        // Act & Assert - EndGame
        await _sut.EndGame("TEST");
        _mockRoomService.Verify(r => r.EndGame("TEST"), Times.Once);

        // Act & Assert - RemoveHostPlayer
        _mockRoomService.Setup(r => r.RemoveHostPlayer("TEST", "conn1", "conn2")).Returns(room);
        await _sut.RemoveHostPlayer("TEST", "conn2");
        _mockRoomService.Verify(r => r.RemoveHostPlayer("TEST", "conn1", "conn2"), Times.Once);

        // Act & Assert - VoteNextGame
        await _sut.VoteNextGame("TEST", "Babble");
        _mockRoomService.Verify(r => r.VoteNextGame("TEST", "conn1", GameType.Babble), Times.Once);

        // Act & Assert - UpdateUndoSettings
        var undoSettings = new UndoSettings { AllowVoting = true, HostOnly = false };
        await _sut.UpdateUndoSettings("TEST", undoSettings);
        _mockRoomService.Verify(r => r.UpdateUndoSettings("TEST", undoSettings), Times.Once);

        // Act & Assert - RequestUndo
        _mockRoomService.Setup(r => r.RequestUndo("TEST", "conn1")).ReturnsAsync(new Room { Code = "TEST", CurrentVote = new UndoVote { InitiatorId = "conn1" } });
        await _sut.RequestUndo("TEST");
        _mockRoomService.Verify(r => r.RequestUndo("TEST", "conn1"), Times.Once);

        // Act & Assert - SubmitUndoVote
        _mockRoomService.Setup(r => r.SubmitUndoVote("TEST", "conn1", true)).ReturnsAsync(new UndoVoteSubmission(new Room { Code = "TEST" }, UndoVoteResult.Failed));
        await _sut.SubmitUndoVote("TEST", true);
        _mockRoomService.Verify(r => r.SubmitUndoVote("TEST", "conn1", true), Times.Once);
    }
}
