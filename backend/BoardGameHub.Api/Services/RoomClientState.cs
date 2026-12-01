using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BoardGameHub.Api.Models;
using Microsoft.AspNetCore.SignalR;

namespace BoardGameHub.Api.Services;

internal static class RoomClientState
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static async Task<Room> ForCallerAsync(Room room, string connectionId)
    {
        await room.StateLock.WaitAsync();
        try
        {
            if (!RoomGameDataVisibility.RequiresProjection(room.GameType))
                return room.CopyForClient(room.GameData);

            var hand = room.Players.Any(player =>
                player.ConnectionId == connectionId && player.IsConnected && !player.IsScreen);
            var data = JsonSerializer.SerializeToNode(room.GameData, JsonOptions);
            return room.CopyForClient(RoomGameDataVisibility.Project(room.GameType, data, hand ? connectionId : null));
        }
        finally
        {
            room.StateLock.Release();
        }
    }

    internal static async Task<Room> ForLobbyAsync(Room room)
    {
        await room.StateLock.WaitAsync();
        try
        {
            return room.CopyForClient(null);
        }
        finally
        {
            room.StateLock.Release();
        }
    }

    internal static async Task BroadcastAsync(IHubClients<IClientProxy> clients, Room room, string eventName)
    {
        Room? common = null;
        List<(string ConnectionId, JsonObject State)>? views = null;
        await room.StateLock.WaitAsync();
        try
        {
            if (RoomGameDataVisibility.RequiresProjection(room.GameType))
            {
                var state = JsonSerializer.SerializeToNode(room, JsonOptions)!.AsObject();
                views = ProjectForConnectedPlayers(room, state);
            }
            else
            {
                common = room.CopyForClient(room.GameData);
            }
        }
        finally
        {
            room.StateLock.Release();
        }

        if (views != null)
            await SendViewsAsync(clients, eventName, views);
        else
            await clients.Group(room.Code.ToUpperInvariant()).SendAsync(eventName, common);
    }

    // The caller holds the room lock so recipient roles and game data come from the same state.
    internal static List<(string ConnectionId, JsonObject State)> ProjectForConnectedPlayers(Room room, JsonObject state)
    {
        var views = new List<(string, JsonObject)>();
        var data = state["gameData"];
        foreach (var player in room.Players.Where(player => player.IsConnected))
        {
            var view = new JsonObject(state.Where(property => property.Key != "gameData")
                .Select(property => KeyValuePair.Create(property.Key, property.Value?.DeepClone())));
            view["gameData"] = RoomGameDataVisibility.Project(room.GameType, data,
                player.IsScreen ? null : player.ConnectionId);
            views.Add((player.ConnectionId, view));
        }
        return views;
    }

    internal static Task SendViewsAsync(IHubClients<IClientProxy> clients, string eventName,
        List<(string ConnectionId, JsonObject State)> views, CancellationToken cancellationToken = default) =>
        Task.WhenAll(views.Select(view =>
            clients.Client(view.ConnectionId).SendAsync(eventName, view.State, cancellationToken)));
}
