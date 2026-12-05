using BoardGameHub.Api.Hubs;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace BoardGameHub.Tests.Integration;

public class GameHubIntegrationTests
{
    private readonly IRoomService _roomService;

    public GameHubIntegrationTests()
    {
        var gameServices = new List<IGameService>
        {
            new OneAndOnlyService(new Mock<ILogger<OneAndOnlyService>>().Object)
        };

        var mockAdminHub = new Mock<IHubContext<AdminHub>>();
        var adminClients = new Mock<IHubClients>();
        var adminClientProxy = new Mock<IClientProxy>();
        adminClients.Setup(c => c.All).Returns(adminClientProxy.Object);
        mockAdminHub.Setup(a => a.Clients).Returns(adminClients.Object);

        var mockGameHub = new Mock<IHubContext<GameHub>>();
        var gameClients = new Mock<IHubClients>();
        var gameClientProxy = new Mock<IClientProxy>();
        gameClients.Setup(c => c.Group(It.IsAny<string>())).Returns(gameClientProxy.Object);
        gameClients.Setup(c => c.All).Returns(gameClientProxy.Object);
        mockGameHub.Setup(g => g.Clients).Returns(gameClients.Object);

        var diffService = new StateDiffService();
        var gsmLogger = new Mock<ILogger<GameStateManager>>();
        var gameStateManager = new GameStateManager(mockGameHub.Object, diffService, gsmLogger.Object);
        var roomLogger = new Mock<ILogger<RoomService>>();

        _roomService = new RoomService(
            gameServices,
            mockAdminHub.Object,
            mockGameHub.Object,
            gameStateManager,
            roomLogger.Object);
    }

    [Fact]
    public void CreateRoom_ShouldResultInRealRoomInService()
    {
        var room = _roomService.CreateRoom("conn_host_1", "HostPlayer", true, GameType.OneAndOnly);

        room.Should().NotBeNull();
        var stats = _roomService.GetServerStats();
        stats.Rooms.Should().NotBeEmpty();
        stats.Rooms.Any(r => r.HostName == "HostPlayer").Should().BeTrue();
    }

    private GameHub HubOnConnection(string connectionId)
    {
        var clients = new Mock<IHubCallerClients>();
        var proxy = new Mock<IClientProxy>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);
        clients.Setup(c => c.Caller).Returns(new Mock<ISingleClientProxy>().Object);
        var context = new Mock<HubCallerContext>();
        context.Setup(c => c.ConnectionId).Returns(connectionId);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        return new GameHub(_roomService, new Mock<IGameHistoryService>().Object, new Mock<ILogger<GameHub>>().Object, config)
        {
            Clients = clients.Object,
            Groups = new Mock<IGroupManager>().Object,
            Context = context.Object
        };
    }

    [Fact]
    public async Task CreateRoom_TwiceOnOneConnection_LeavesTheFirstRoomInsteadOfThrowing()
    {
        // The browser keeps one SignalR connection while moving between rooms without a reload.
        var hub = HubOnConnection("conn_same");

        var first = await hub.CreateRoom("Host", false, "OneAndOnly", isScreen: true);
        var second = await hub.CreateRoom("Host", false, "OneAndOnly", isScreen: false);

        second.Code.Should().NotBe(first.Code);
        _roomService.GetRoomCodeForConnection("conn_same").Should().Be(second.Code);
        var firstRoom = _roomService.GetRoom(first.Code)!;
        firstRoom.Players.Single().IsConnected.Should().BeFalse("the old seat is soft-left so it can be reclaimed later");
        _roomService.IsRoomMember(firstRoom, "conn_same").Should().BeFalse();
    }

    [Fact]
    public async Task JoinRoom_FromAnotherRoomOnOneConnection_MovesToTheNewRoom()
    {
        var other = _roomService.CreateRoom("conn_other_host", "Other", false, GameType.OneAndOnly);
        var hub = HubOnConnection("conn_mover");
        var mine = await hub.CreateRoom("Mover", false, "OneAndOnly");

        var joined = await hub.JoinRoom(other.Code, "Mover");

        joined.Should().NotBeNull();
        joined!.Code.Should().Be(other.Code);
        _roomService.GetRoomCodeForConnection("conn_mover").Should().Be(other.Code);
        _roomService.GetRoom(mine.Code)!.Players.Single().IsConnected.Should().BeFalse();
    }

    [Fact]
    public async Task JoinRoom_RetryingTheSameRoom_KeepsTheSeat()
    {
        var hub = HubOnConnection("conn_retry");
        var mine = await hub.CreateRoom("Retry", false, "OneAndOnly");

        var again = await hub.JoinRoom(mine.Code, "Retry");

        again.Should().NotBeNull();
        var room = _roomService.GetRoom(mine.Code)!;
        room.Players.Should().ContainSingle(p => p.ConnectionId == "conn_retry" && p.IsConnected && p.IsHost);
    }
}
