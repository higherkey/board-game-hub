using System.Text.Json;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BoardGameHub.Tests.Services.Core;

/// <summary>Each game is written to history once, when the whole game ends (#238).</summary>
public class RoomServiceHistoryTests
{
    private readonly Mock<IGameHistoryService> _history = new();
    private readonly List<IGameService> _plugins = new();
    private readonly RoomService _sut;

    public RoomServiceHistoryTests()
    {
        var clients = new Mock<IHubClients>();
        var proxy = Mock.Of<IClientProxy>();
        clients.Setup(c => c.All).Returns(proxy);
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy);
        var admin = new Mock<IHubContext<AdminHub>>();
        var game = new Mock<IHubContext<GameHub>>();
        admin.Setup(h => h.Clients).Returns(clients.Object);
        game.Setup(h => h.Clients).Returns(clients.Object);
        var manager = new GameStateManager(game.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);

        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(IGameHistoryService))).Returns(_history.Object);
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.Setup(f => f.CreateScope()).Returns(scope.Object);

        _sut = new RoomService(_plugins, admin.Object, game.Object, manager, NullLogger<RoomService>.Instance, factory.Object, null, null);
    }

    /// <summary>A round-based game whose EndRound adds a point and shows round results.</summary>
    private sealed class FakeRoundGame : IGameService
    {
        public GameType GameType => GameType.Scatterbrain;
        public Task StartRound(Room room, GameSettings settings) => Task.CompletedTask;
        public Task CalculateScores(Room room) => Task.CompletedTask;
        public Task EndRound(Room room)
        {
            room.RoundNumber++;
            room.Players[0].Score += 10;
            room.State = GameState.Finished;
            return Task.CompletedTask;
        }
        public Task<bool> HandleAction(Room room, GameAction action, string connectionId) => Task.FromResult(true);
        public object DeserializeState(JsonElement json) => new object();
        public void RebindPlayer(Room room, string oldConnectionId, string newConnectionId) { }
    }

    [Fact]
    public async Task CalculateRoundScores_RecordsOnceWhenTheLastRoundEnds()
    {
        _plugins.Add(new FakeRoundGame());
        var room = _sut.CreateRoom("a", "A", false, GameType.Scatterbrain);
        room.Settings.TotalRounds = 3;
        Room? recorded = null;
        _history.Setup(h => h.RecordGameSession(It.IsAny<Room>())).Callback<Room>(r => recorded = r).Returns(Task.CompletedTask);

        for (var round = 1; round <= 3; round++)
        {
            room.State = GameState.Playing;
            room.ResultPhase = null;
            await _sut.CalculateRoundScores(room.Code);
            var expected = round < 3 ? ResultPhase.RoundResults : ResultPhase.GameOver;
            Assert.Equal(expected, room.ResultPhase);
        }

        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Once);
        Assert.NotNull(recorded);
        Assert.NotSame(room, recorded);
        Assert.Equal(30, recorded!.Players.Single().Score);
    }

    [Fact]
    public async Task SubmitAction_FourInARowWin_RecordsOnce()
    {
        _plugins.Add(new FourInARowGameService());
        var room = _sut.CreateRoom("red", "Red", false, GameType.FourInARow);
        _sut.JoinRoom(room.Code, "yellow", "Yellow");
        room.IsHostOverride = true;
        await _sut.StartGame(room.Code, new GameSettings());

        foreach (var column in new[] { 0, 6, 1, 6, 2, 5, 3 })
        {
            var current = ((FourInARowState)room.GameData!).CurrentPlayerId;
            await _sut.SubmitAction(room.Code, current, "DROP", JsonSerializer.SerializeToElement(new { column }));
        }

        Assert.True(GameHistorySnapshot.IsGameOver(room));
        _history.Verify(h => h.RecordGameSession(It.Is<Room>(r => r.Code == room.Code && r.Players.Count == 2)), Times.Once);
    }

    [Fact]
    public async Task EndGame_RecordsWhenPlayingEndsButNotWhenReturningToLobby()
    {
        var room = _sut.CreateRoom("a", "A", false, GameType.Scatterbrain);
        room.State = GameState.Playing;

        await _sut.EndGame(room.Code);
        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Once);

        await _sut.EndGame(room.Code);
        Assert.Equal(GameState.Lobby, room.State);
        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingBetweenRounds_RecordsTheGameAndScoresBeforeReset(bool viaGameSelection)
    {
        _plugins.Add(new FakeRoundGame());
        var room = _sut.CreateRoom("a", "A", false, GameType.Scatterbrain);
        room.Settings.TotalRounds = 3;
        room.State = GameState.Playing;

        await _sut.CalculateRoundScores(room.Code);
        Assert.Equal(ResultPhase.RoundResults, room.ResultPhase);
        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Never);

        if (viaGameSelection)
            await _sut.SetGameType(room.Code, GameType.None);
        else
            await _sut.EndGame(room.Code);

        await _sut.SetGameType(room.Code, GameType.None);
        Assert.Equal(GameState.Lobby, room.State);
        Assert.Equal(GameType.None, room.GameType);
        _history.Verify(h => h.RecordGameSession(It.Is<Room>(s =>
            s.Code == room.Code && s.GameType == GameType.Scatterbrain && s.Players.Single().Score == 10)), Times.Once);
        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Once);
    }

    [Fact]
    public async Task LeavingFinalResults_DoesNotRecordGameAgain()
    {
        var room = _sut.CreateRoom("a", "A", false, GameType.Scatterbrain);
        room.State = GameState.Playing;
        await _sut.EndGame(room.Code);
        await _sut.SetGameType(room.Code, GameType.None);

        Assert.Equal(GameState.Lobby, room.State);
        _history.Verify(h => h.RecordGameSession(It.IsAny<Room>()), Times.Once);
    }

    [Fact]
    public async Task RecordFailure_IsLoggedNotThrown()
    {
        _history.Setup(h => h.RecordGameSession(It.IsAny<Room>())).ThrowsAsync(new InvalidOperationException("db"));
        var room = _sut.CreateRoom("a", "A", false, GameType.Scatterbrain);
        room.State = GameState.Playing;

        var result = await _sut.EndGame(room.Code);

        Assert.Same(room, result);
        Assert.True(GameHistorySnapshot.IsGameOver(room));
    }
}
