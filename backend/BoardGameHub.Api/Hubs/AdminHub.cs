using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;

namespace BoardGameHub.Api.Hubs;

[Authorize(Roles = "Admin")]
public class AdminHub : Hub
{
    private readonly IRoomService _roomService;

    public AdminHub(IRoomService roomService)
    {
        _roomService = roomService;
    }

    public async Task<ServerStats> GetStats()
    {
        return await Task.FromResult(_roomService.GetServerStats());
    }

    public async Task KickPlayer(string roomCode, string connectionId)
    {
        roomCode = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
        // This should probably notify the kicked player and the room
        _roomService.RemovePlayer(connectionId);
        
        var room = _roomService.GetRoom(roomCode);
        if (room != null)
        {
             await Clients.Group(roomCode).SendAsync("PlayerJoined", room.Players);
        }
        await Clients.Client(connectionId).SendAsync("Kicked");
    }

    public async Task SetHostPlayer(string roomCode, string connectionId)
    {
        roomCode = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
        var room = _roomService.SetHostPlayer(roomCode, connectionId);
        if (room != null)
        {
             await RoomClientState.BroadcastAsync(Clients, room, "RoomUpdated");
             await Clients.Group(roomCode).SendAsync("HostPromoted", connectionId);
        }
    }

    public async Task ForceAddPlayer(string roomCode, string playerName)
    {
        roomCode = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
         // Debug method to add a fake player
         var room = _roomService.JoinRoom(roomCode, Guid.NewGuid().ToString(), playerName, null, null);
         if (room != null)
         {
             await Clients.Group(roomCode).SendAsync("PlayerJoined", room.Players);
         }
    }
}
