using System.Text.Json;
using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BoardGameHub.Tests.Services.Core;

/// <summary>Game calls that change state must run with the room's StateLock held (#115).</summary>
public class LockGuardedGameServiceTests
{
    private readonly Mock<IGameService> _inner = new();
    private readonly Mock<ILogger> _logger = new();
    private readonly LockGuardedGameService _guard;
    private readonly Room _room = new() { Code = "LOCK" };

    public LockGuardedGameServiceTests()
    {
        _inner.Setup(s => s.GameType).Returns(GameType.Scatterbrain);
        _inner.Setup(s => s.StartRound(It.IsAny<Room>(), It.IsAny<GameSettings>())).Returns(Task.CompletedTask);
        _inner.Setup(s => s.CalculateScores(It.IsAny<Room>())).Returns(Task.CompletedTask);
        _inner.Setup(s => s.EndRound(It.IsAny<Room>())).Returns(Task.CompletedTask);
        _inner.Setup(s => s.HandleAction(It.IsAny<Room>(), It.IsAny<GameAction>(), It.IsAny<string>())).ReturnsAsync(true);
        _guard = new LockGuardedGameService(_inner.Object, _logger.Object);
    }

    public static TheoryData<string> GuardedCalls => new() { "StartRound", "CalculateScores", "EndRound", "HandleAction" };

    private Task Call(string name) => name switch
    {
        "StartRound" => _guard.StartRound(_room, _room.Settings),
        "CalculateScores" => _guard.CalculateScores(_room),
        "EndRound" => _guard.EndRound(_room),
        "HandleAction" => _guard.HandleAction(_room, new GameAction("PING", null), "p1"),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Fact]
    public void TestsRunInStrictMode() => LockGuardedGameService.Strict.Should().BeTrue();

    [Theory]
    [MemberData(nameof(GuardedCalls))]
    public async Task Call_WithoutTheLock_ThrowsAndLogs(string name)
    {
        var act = () => Call(name);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{name}*LOCK*StateLock*");
        _logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        _inner.Invocations.Where(i => i.Method.Name == name).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(GuardedCalls))]
    public async Task Call_WithTheLock_PassesThrough(string name)
    {
        await _room.StateLock.WaitAsync();
        try
        {
            await Call(name);
        }
        finally
        {
            _room.StateLock.Release();
        }

        _inner.Invocations.Where(i => i.Method.Name == name).Should().ContainSingle();
        _logger.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAction_ReturnsTheInnerResult()
    {
        _inner.Setup(s => s.HandleAction(_room, It.IsAny<GameAction>(), "p1")).ReturnsAsync(false);
        await _room.StateLock.WaitAsync();
        try
        {
            (await _guard.HandleAction(_room, new GameAction("PING", null), "p1")).Should().BeFalse();
        }
        finally
        {
            _room.StateLock.Release();
        }
    }

    [Fact]
    public void UnguardedMembers_PassThroughWithoutTheLock()
    {
        _inner.Setup(s => s.RoundLeadInSeconds).Returns(3);
        var state = new object();
        _inner.Setup(s => s.DeserializeState(It.IsAny<JsonElement>())).Returns(state);

        _guard.GameType.Should().Be(GameType.Scatterbrain);
        _guard.RoundLeadInSeconds.Should().Be(3);
        _guard.Inner.Should().BeSameAs(_inner.Object);
        _guard.DeserializeState(JsonSerializer.SerializeToElement(new { })).Should().BeSameAs(state);
        _guard.RebindPlayer(_room, "old", "new");

        _inner.Verify(s => s.RebindPlayer(_room, "old", "new"), Times.Once);
        _logger.Invocations.Should().BeEmpty();
    }

    /// <summary>A game that records whether RoomService held the lock for each call.</summary>
    private sealed class LockProbeGame : IGameService
    {
        public List<string> Calls { get; } = new();
        public GameType GameType => GameType.Scatterbrain;
        public Task StartRound(Room room, GameSettings settings) => Probe(room, nameof(StartRound));
        public Task CalculateScores(Room room) => Probe(room, nameof(CalculateScores));
        public Task EndRound(Room room) => Probe(room, nameof(EndRound));
        public async Task<bool> HandleAction(Room room, GameAction action, string connectionId)
        {
            await Probe(room, nameof(HandleAction));
            return true;
        }
        public object DeserializeState(JsonElement json) => new object();
        public void RebindPlayer(Room room, string oldConnectionId, string newConnectionId) { }

        private Task Probe(Room room, string call)
        {
            Calls.Add($"{call}:{(room.StateLock.CurrentCount == 0 ? "locked" : "unlocked")}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RoomService_HoldsTheLockForEveryGameCall()
    {
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.All).Returns(Mock.Of<IClientProxy>());
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(Mock.Of<IClientProxy>());
        var admin = new Mock<IHubContext<AdminHub>>();
        var game = new Mock<IHubContext<GameHub>>();
        admin.Setup(h => h.Clients).Returns(clients.Object);
        game.Setup(h => h.Clients).Returns(clients.Object);
        using var manager = new GameStateManager(game.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);
        var probe = new LockProbeGame();
        var rooms = new RoomService(new IGameService[] { probe }, admin.Object, game.Object, manager, NullLogger<RoomService>.Instance);

        var room = rooms.CreateRoom("host", "Host", false, GameType.Scatterbrain);
        room.IsHostOverride = true;
        (await rooms.StartGame(room.Code, new GameSettings())).Should().NotBeNull();
        await rooms.SubmitAction(room.Code, "host", "PING", null);
        await rooms.CalculateRoundScores(room.Code);

        probe.Calls.Should().Equal("StartRound:locked", "HandleAction:locked", "EndRound:locked");
    }
}
