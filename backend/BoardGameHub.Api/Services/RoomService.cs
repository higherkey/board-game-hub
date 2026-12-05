using BoardGameHub.Api.Models;
using System.Collections.Concurrent;
using System.Text.Json;
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BoardGameHub.Api.Services;

public class RoomService : IRoomService, IDisposable
{
    // Concurrent dictionary for thread safety
    private readonly ConcurrentDictionary<string, Room> _rooms = new();
    // Map ConnectionId -> RoomCode for O(1) lookup
    private readonly ConcurrentDictionary<string, string> _connectionRoomMap = new();
    private readonly IEnumerable<IGameService> _gameServices;
    private readonly Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.AdminHub> _adminHubContext;
    private readonly Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.GameHub> _gameHubContext;
    private readonly GameStateManager _gameStateManager;
    private readonly ILogger<RoomService> _logger;
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory? _scopeFactory;
    private readonly IRoomPersistenceService? _persistenceService;
    private readonly IRoomStateSerializer? _serializer;

    private readonly Timer _statsTimer;
    private int _statsDirty = 0;
    private int _isBroadcasting = 0;

    public RoomService(
        IEnumerable<IGameService> gameServices,
        Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.AdminHub> adminHubContext,
        Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.GameHub> gameHubContext,
        GameStateManager gameStateManager,
        ILogger<RoomService> logger)
        : this(gameServices, adminHubContext, gameHubContext, gameStateManager, logger, null, null, null)
    {
    }

    public RoomService(
        IEnumerable<IGameService> gameServices,
        Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.AdminHub> adminHubContext,
        Microsoft.AspNetCore.SignalR.IHubContext<BoardGameHub.Api.Hubs.GameHub> gameHubContext,
        GameStateManager gameStateManager,
        ILogger<RoomService> logger,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory? scopeFactory,
        IRoomPersistenceService? persistenceService,
        IRoomStateSerializer? serializer)
    {
        _gameServices = gameServices;
        _adminHubContext = adminHubContext;
        _gameHubContext = gameHubContext;
        _gameStateManager = gameStateManager;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _persistenceService = persistenceService;
        _serializer = serializer;
        
        // Broadcast stats at most every 2 seconds
        _statsTimer = new Timer(static state =>
        {
            if (state is RoomService self)
            {
                _ = self.BroadcastStatsIfNeeded();
            }
        }, this, 2000, 2000);
    }

    private async Task BroadcastStatsIfNeeded()
    {
        try
        {
            if (Interlocked.CompareExchange(ref _statsDirty, 0, 1) == 1)
            {
                if (Interlocked.CompareExchange(ref _isBroadcasting, 1, 0) != 0)
                {
                    Interlocked.Exchange(ref _statsDirty, 1);
                    return;
                }

                try
                {
                    if (_adminHubContext?.Clients?.All != null)
                    {
                        await _adminHubContext.Clients.All.SendAsync("StatsUpdated", GetServerStats());
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _isBroadcasting, 0);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to broadcast server stats to AdminHub");
        }
    }

    public void Dispose()
    {
        _statsTimer?.Dispose();
        GC.SuppressFinalize(this);
    }

    public T? GetGameService<T>(GameType type) where T : class
    {
        return _gameServices.FirstOrDefault(s => s.GameType == type) as T;
    }

    /// <summary>The game service for a type, checking the room's StateLock on each state-changing call (#115).</summary>
    private IGameService? GuardedGameService(GameType type) =>
        _gameServices.FirstOrDefault(s => s.GameType == type) is { } service ? new LockGuardedGameService(service, _logger) : null;



    public bool IsAuthorizedHost(Room room, string connectionId, string? userId = null)
    {
        if (!IsRoomMember(room, connectionId)) return false;
        var player = room.Players.First(p => p.ConnectionId == connectionId);
        return player.IsHost
            || room.CreatorConnectionId == connectionId
            || room.HostPlayerId == connectionId
            || room.HostScreenId == connectionId
            || (!string.IsNullOrEmpty(userId) && player.UserId == userId
                && room.Players.Any(p => p.IsConnected && p.IsHost && p.UserId == userId));
    }

    /// <summary>
    /// Play Again is the host's, with two exceptions so a finished table is never stuck: in Four in a Row
    /// either seated player may ask for the rematch, and when no host is connected any connected member may.
    /// </summary>
    public bool CanPlayAgain(Room room, string connectionId, string? userId = null)
    {
        if (IsAuthorizedHost(room, connectionId, userId)) return true;
        if (!IsRoomMember(room, connectionId)) return false;
        if (room.GameType == GameType.FourInARow &&
            room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen)) return true;
        return !room.Players.Any(p => p.IsConnected && (p.IsHost || p.ConnectionId == room.CreatorConnectionId ||
            p.ConnectionId == room.HostPlayerId || p.ConnectionId == room.HostScreenId));
    }

    public bool IsRoomMember(Room room, string connectionId)
    {
        return room != null && !string.IsNullOrEmpty(connectionId)
            && _rooms.TryGetValue(room.Code, out var current) && ReferenceEquals(current, room)
            && _connectionRoomMap.TryGetValue(connectionId, out var code) && code == room.Code
            && room.Players.Any(p => p.ConnectionId == connectionId && p.IsConnected);
    }

    public bool AreInSameRoom(string connectionIdA, string connectionIdB)
    {
        return !string.IsNullOrEmpty(connectionIdA) && !string.IsNullOrEmpty(connectionIdB)
            && _connectionRoomMap.TryGetValue(connectionIdA, out var code)
            && _rooms.TryGetValue(code, out var room)
            && IsRoomMember(room, connectionIdA) && IsRoomMember(room, connectionIdB);
    }

    private static string NormalizeCode(string code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public Room? SetHostPlayer(string code, string connectionId)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;

        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in SetHostPlayer for room {Code}", code);
            return null;
        }
        try
        {
            if (!IsRoomMember(room, connectionId)) return null;
            var newHost = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
            if (newHost == null) return null;

            // Logic Change: Allow multiple hosts / Co-hosts. 
            // We do NOT clear existing hosts. We just promote the new one.
            // Also ensure Creator is always host.
            newHost.IsHost = true;

            if (!string.IsNullOrEmpty(room.CreatorConnectionId))
            {
                var creator = room.Players.FirstOrDefault(p => p.ConnectionId == room.CreatorConnectionId);
                if (creator != null) creator.IsHost = true;
            }
            
            // Update the "Primary" host pointer (for backwards compatibility or single-owner logic)
            room.HostPlayerId = connectionId;
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public Room? RemoveHostPlayer(string code, string requesterConnectionId, string targetConnectionId)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;

        // Only the room creator can remove host status
        if (room.CreatorConnectionId != requesterConnectionId) return null;

        // Cannot demote the creator
        if (room.CreatorConnectionId == targetConnectionId) return null;

        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in RemoveHostPlayer for room {Code}", code);
            return null;
        }
        try
        {
            if (!IsRoomMember(room, requesterConnectionId) || !IsRoomMember(room, targetConnectionId)) return null;
            var target = room.Players.FirstOrDefault(p => p.ConnectionId == targetConnectionId);
            if (target == null) return null;

            target.IsHost = false;

            // If the primary host pointer was this player, clear it
            if (room.HostPlayerId == targetConnectionId)
            {
                room.HostPlayerId = room.CreatorConnectionId;
            }
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public Room CreateRoom(string hostConnectionId, string hostName, bool isPublic, GameType gameType = GameType.Scatterbrain, string? userId = null, string? avatarUrl = null, bool isScreen = false)
    {
        if (!Enum.IsDefined(gameType)) throw new ArgumentOutOfRangeException(nameof(gameType));
        if (_connectionRoomMap.ContainsKey(hostConnectionId))
            throw new InvalidOperationException("Connection already belongs to a room.");
        string code = string.Empty;
        Room? room = null;
        for (int i = 0; i < 10; i++)
        {
            var candidateCode = GenerateRoomCode();
            var candidateRoom = new Room
            {
                Code = candidateCode,
                GameType = gameType,
                Revision = 1,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddHours(4),
                Players = new List<Player>
                {
                    new Player { 
                        ConnectionId = hostConnectionId, 
                        Name = hostName, 
                        IsHost = true,
                        UserId = userId,
                        AvatarUrl = avatarUrl,
                        IsScreen = isScreen
                    }
                },
                IsPublic = isPublic,
                HostScreenId = hostConnectionId,
                HostPlayerId = hostConnectionId,
                CreatorConnectionId = hostConnectionId // Set the creator
            };

            if (!_connectionRoomMap.TryAdd(hostConnectionId, candidateCode))
                throw new InvalidOperationException("Connection already belongs to a room.");
            if (_rooms.TryAdd(candidateCode, candidateRoom))
            {
                code = candidateCode;
                room = candidateRoom;
                break;
            }
            _connectionRoomMap.TryRemove(new KeyValuePair<string, string>(hostConnectionId, candidateCode));
        }

        if (room == null)
        {
            throw new InvalidOperationException("Failed to generate a unique room code after 10 attempts.");
        }

        var sanitizedHostName = System.Text.RegularExpressions.Regex.Replace(hostName ?? string.Empty, @"[\r\n\x00-\x1F\x7F]", " ", System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));
        _logger.LogInformation("Room created: {Code} by {Host} (Type: {GameType})", code, sanitizedHostName, gameType);
        
        // Start State Tracking
        _gameStateManager.TrackRoom(room);
        
        NotifyStatsChanged();
        return room;
    }

    public List<Room> GetPublicRooms()
    {
        return _rooms.Values
            .Where(r => r.IsPublic && r.State == GameState.Lobby)
            .ToList();
    }

    public void RebindPlayerConnection(Room room, string oldConnectionId, string newConnectionId)
    {
        if (room == null || string.IsNullOrWhiteSpace(oldConnectionId) || string.IsNullOrWhiteSpace(newConnectionId) || oldConnectionId == newConnectionId)
            return;

        if (room.HostPlayerId == oldConnectionId) room.HostPlayerId = newConnectionId;
        if (room.HostScreenId == oldConnectionId) room.HostScreenId = newConnectionId;
        if (room.CreatorConnectionId == oldConnectionId) room.CreatorConnectionId = newConnectionId;

        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
        room.PlayerAnswers.RebindKey(oldConnectionId, newConnectionId);
        room.NextGameVotes.RebindKey(oldConnectionId, newConnectionId);

        // Rebind game-specific service state
        var gameService = _gameServices.FirstOrDefault(s => s.GameType == room.GameType);
        gameService?.RebindPlayer(room, oldConnectionId, newConnectionId);

        // Undo snapshots must follow reconnects too, without restoring obsolete socket IDs.
        if (room.StateHistory.Count > 0)
        {
            var options = new JsonSerializerOptions { IncludeFields = true };
            var reboundHistory = room.StateHistory.Reverse().Select(json =>
            {
                var previous = JsonSerializer.Deserialize<Room>(json, options)
                    ?? throw new JsonException("Invalid undo snapshot.");
                foreach (var player in previous.Players.Where(p => p.ConnectionId == oldConnectionId))
                    player.ConnectionId = newConnectionId;
                // StateHistory is JsonIgnore: restored snapshots have no nested history.
                RebindPlayerConnection(previous, oldConnectionId, newConnectionId);
                return JsonSerializer.Serialize(previous, options);
            }).ToArray();
            room.StateHistory.Clear();
            foreach (var snapshot in reboundHistory) room.StateHistory.Push(snapshot);
        }
    }

    public Room? JoinRoom(string code, string connectionId, string playerName, string? userId = null, string? avatarUrl = null, bool isScreen = false, string? sessionId = null)
    {
        code = NormalizeCode(code);
        if (_connectionRoomMap.TryGetValue(connectionId, out var mappedCode) && mappedCode != code) return null;
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room))
        {
            HydrateRoomFromDatabase(NormalizeCode(code));
            _rooms.TryGetValue(NormalizeCode(code), out room);
        }

        if (room == null)
        {
            var sanitizedCode = System.Text.RegularExpressions.Regex.Replace(code, @"[\r\n\x00-\x1F\x7F]", " ", System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));
            _logger.LogWarning("Player attempted to join room {Code}: Room not found", sanitizedCode);
            return null;
        }

        var cleanUserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        // Validate sessionId is a well-formed GUID to prevent arbitrary string injection as a bearer token
        var cleanSessionId = Guid.TryParse(sessionId, out var parsedSessionId) ? parsedSessionId.ToString("N") : null;

        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in JoinRoom for room {Code}", code);
            return null;
        }
        bool reserved = false;
        try
        {
            if (!_rooms.TryGetValue(code, out var current) || !ReferenceEquals(current, room)) return null;
            // Retrying a join must not change the existing seat, identity or bearer token.
            if (IsRoomMember(room, connectionId)) return room;
            if (!_connectionRoomMap.TryAdd(connectionId, room.Code)) return null;
            reserved = true;
            // 1. RECONNECTION LOGIC: Check if player exists by ID (UserId or SessionId) AND matching role (Table vs Hand)
            var existingPlayer = room.Players.FirstOrDefault(p => 
                p.IsScreen == isScreen && (
                    (cleanUserId != null && p.UserId == cleanUserId) || 
                    (cleanSessionId != null && p.SessionId == cleanSessionId)));

            if (existingPlayer != null)
            {
                var oldConnectionId = existingPlayer.ConnectionId;
                if (oldConnectionId != connectionId)
                {
                    RebindPlayerConnection(room, oldConnectionId, connectionId);
                    _connectionRoomMap.TryRemove(new KeyValuePair<string, string>(oldConnectionId, room.Code));
                }
                
                existingPlayer.ConnectionId = connectionId;
                existingPlayer.IsConnected = true; // Mark as connected
                existingPlayer.DisconnectedAt = null;
                existingPlayer.Name = playerName; // Update name in case it changed
                
                if (cleanUserId != null) existingPlayer.UserId = cleanUserId;
                if (avatarUrl != null) existingPlayer.AvatarUrl = avatarUrl;
                // existingPlayer.IsScreen = isScreen; // KEEP EXISTING ROLE ON RECONNECT

                // Rotate the session token on reconnect to limit exposure window if a prior token was leaked.
                // GameHub will re-emit the new token via the existing SessionAssigned flow.
                existingPlayer.SessionId = Guid.NewGuid().ToString("N");

                _gameStateManager.MarkDirty(room.Code);
                NotifyStatsChanged();
                return room;
            }

            // 2. NEW PLAYER LOGIC
            bool assignHost = !room.Players.Any(p => p.IsHost);
            
            if (assignHost && string.IsNullOrEmpty(room.HostPlayerId))
            {
                room.HostPlayerId = connectionId;
            }

            var newPlayer = new Player
            {
                ConnectionId = connectionId,
                Name = playerName,
                IsHost = assignHost,
                IsConnected = true,
                UserId = cleanUserId,
                AvatarUrl = avatarUrl,
                IsScreen = isScreen
            };

            room.Players.Add(newPlayer);
            _logger.LogInformation("New player {Player} joined room {Code} (Host: {IsHost})", playerName, code, assignHost);
        }
        catch
        {
            if (reserved) _connectionRoomMap.TryRemove(new KeyValuePair<string, string>(connectionId, room.Code));
            throw;
        }
        finally
        {
            room.StateLock.Release();
        }

        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public Room? ChangeRole(string connectionId, bool isScreen)
    {
        if (_connectionRoomMap.TryGetValue(connectionId, out var roomCode))
        {
            if (_rooms.TryGetValue(roomCode, out var room))
            {
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
                if (player != null)
                {
                    if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
                    {
                        _logger.LogWarning("Timeout waiting for StateLock in ChangeRole for room {Code}", roomCode);
                        return null;
                    }
                    try
                    {
                        if (!IsRoomMember(room, connectionId)) return null;
                        player.IsScreen = isScreen;
                    }
                    finally
                    {
                        room.StateLock.Release();
                    }
                    _gameStateManager.MarkDirty(room.Code);
                    NotifyStatsChanged();
                    return room;
                }
            }
        }
        return null;
    }

    public Room? GetRoom(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var upperCode = NormalizeCode(code);
        if (_rooms.TryGetValue(upperCode, out var room))
        {
            return room;
        }

        return HydrateRoomFromDatabase(upperCode);
    }

    public void RehydrateRoom(Room room)
    {
        if (room == null || string.IsNullOrWhiteSpace(room.Code)) return;
        room.Code = NormalizeCode(room.Code);
        _rooms.AddOrUpdate(room.Code, room, (_, _) => room);
        NotifyStatsChanged();
    }

    public void EvictRoom(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        var upperCode = NormalizeCode(code);
        _rooms.TryRemove(upperCode, out _);
        _gameStateManager.UntrackRoom(upperCode);
        NotifyStatsChanged();
    }

    private Room? HydrateRoomFromDatabase(string code)
    {
        if (_scopeFactory == null) return null;

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BoardGameHub.Api.Data.AppDbContext>();
            var now = DateTime.UtcNow;
            var entity = db.ActiveRooms.AsNoTracking().FirstOrDefault(r => r.RoomCode == code && r.ExpiresAt > now);
            if (entity == null) return null;

            var serializer = _serializer ?? new RoomStateSerializer(_gameServices);
            var room = serializer.Deserialize(entity.RoomEnvelopeJson, _gameServices);
            room.Code = NormalizeCode(room.Code);
            room.Revision = entity.Revision;
            room.CreatedAt = entity.CreatedAt;
            room.UpdatedAt = entity.UpdatedAt;
            room.ExpiresAt = entity.ExpiresAt;

            foreach (var player in room.Players)
            {
                player.IsConnected = false;
                player.DisconnectedAt ??= DateTime.UtcNow;
            }

            if (_rooms.TryAdd(NormalizeCode(room.Code), room))
            {
                _gameStateManager.TrackRoom(room);
                NotifyStatsChanged();
                return room;
            }

            return _rooms.GetValueOrDefault(NormalizeCode(room.Code));
        }
        catch (Exception ex)
        {
            var sanitizedCode = System.Text.RegularExpressions.Regex.Replace(code ?? string.Empty, @"[\r\n\x00-\x1F\x7F]", " ", System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));
            _logger.LogError(ex, "Failed on-demand rehydration for room {RoomCode} from database.", sanitizedCode);
            return null;
        }
    }

    public Room? RenamePlayer(string connectionId, string newName)
    {
        if (_connectionRoomMap.TryGetValue(connectionId, out var roomCode))
        {
            if (_rooms.TryGetValue(roomCode, out var room))
            {
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
                if (player != null)
                {
                    if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
                    {
                        _logger.LogWarning("Timeout waiting for StateLock in RenamePlayer for room {Code}", roomCode);
                        return null;
                    }
                    try
                    {
                        if (!IsRoomMember(room, connectionId)) return null;
                        player.Name = newName;
                    }
                    finally
                    {
                        room.StateLock.Release();
                    }
                    _gameStateManager.MarkDirty(room.Code);
                    NotifyStatsChanged();
                    return room;
                }
            }
        }
        return null;
    }

    public string? GetRoomCodeForConnection(string connectionId)
    {
        return !string.IsNullOrEmpty(connectionId) && _connectionRoomMap.TryGetValue(connectionId, out var code) ? code : null;
    }

    public Room? RemovePlayer(string connectionId)
    {
        if (_connectionRoomMap.TryRemove(connectionId, out var roomCode))
        {
            if (_rooms.TryGetValue(roomCode, out var room))
            {
                if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    _logger.LogWarning("Timeout waiting for StateLock in RemovePlayer for room {Code}", roomCode);
                    return null;
                }
                try
                {
                    var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
                    if (player != null)
                    {
                        // SOFT DELETE: Just mark as disconnected
                        player.IsConnected = false;
                        player.DisconnectedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        return null;
                    }
                }
                finally
                {
                    room.StateLock.Release();
                }
                
                // Trigger cleanup check
                CheckRoomLifecycle(room);
                _gameStateManager.MarkDirty(room.Code);
                NotifyStatsChanged();
                return room;
            }
        }
        return null;
    }

    private void CheckRoomLifecycle(Room room)
    {
        bool isEmpty = false;
        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in CheckRoomLifecycle for room {Code}", room.Code);
            return;
        }
        try
        {
            isEmpty = room.Players.All(p => !p.IsConnected);
        }
        finally
        {
            room.StateLock.Release();
        }

        // If everyone is disconnected, schedule destruction
        if (isEmpty)
        {
            Task.Run(() => ScheduleRoomDestruction(room.Code));
        }
    }

    private async Task ScheduleRoomDestruction(string code)
    {
        // Wait 60 seconds
        await Task.Delay(TimeSpan.FromSeconds(60));

        if (_rooms.TryGetValue(code, out var room))
        {
            // If still everyone disconnected, kill it
            bool isEmpty = false;
            await room.StateLock.WaitAsync();
            try
            {
                 isEmpty = room.Players.All(p => !p.IsConnected);
            }
            finally
            {
                room.StateLock.Release();
            }

            if (isEmpty)
            {
                 // Terminate
                 _rooms.TryRemove(code, out _);
                 
                 // Notify anyone who might still be listening (though unlikely if all disconnected)
                 await _gameHubContext.Clients.Group(code).SendAsync("RoomTerminated", "Room closed due to inactivity");
                 
                 // Notify all clients that this room is gone (for Active Tables list)
                 await _gameHubContext.Clients.All.SendAsync("RoomDeleted", code);

                 _gameStateManager.UntrackRoom(code);
                 _persistenceService?.QueueDelete(code);
                 NotifyStatsChanged();
            }
        }
    }

    public void TerminateRoom(string code)
    {
        _rooms.TryRemove(NormalizeCode(code), out _);
        _ = _gameHubContext.Clients.Group(NormalizeCode(code)).SendAsync("RoomTerminated", "Room terminated by administrator");
        _ = _gameHubContext.Clients.All.SendAsync("RoomDeleted", NormalizeCode(code));
        _gameStateManager.UntrackRoom(NormalizeCode(code));
        _persistenceService?.QueueDelete(NormalizeCode(code));
        NotifyStatsChanged();
    }

    public Room? ToggleReady(string code, string connectionId, bool? forcedState = null)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;

        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (player == null) return null;

        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in ToggleReady for room {Code}", code);
            return null;
        }
        try
        {
            if (!IsRoomMember(room, connectionId)) return null;
            // If forcedState is set and requester is HOST, set the room-level override
            if (forcedState != null && player.IsHost)
            {
                room.IsHostOverride = forcedState.Value;
            }
            else
            {
                // Personal toggle: flip the individual player's ready state
                player.IsReady = forcedState ?? !player.IsReady;

                // Auto-compute: if all non-screen players are now ready, no action needed on IsHostOverride
                // The frontend/start logic will check both IsHostOverride and individual states
            }
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code, "Players");
        return room;
    }

    public Task<Room?> StartGame(string code, GameSettings? settings = null) => StartRound(code, settings, false);

    public Task<Room?> NextRound(string code) => StartRound(code, null, true);

    public Task<Room?> PlayAgain(string code) => StartRound(code, null, false, true);

    private async Task<Room?> StartRound(string code, GameSettings? settings, bool nextRound, bool playAgain = false)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        
        await room.StateLock.WaitAsync();
        try
        {
            if (RoomLifecyclePolicy.Normalize(room)) _gameStateManager.MarkDirty(room.Code);
            if (nextRound)
            {
                if (room.State != GameState.Finished || room.ResultPhase != ResultPhase.RoundResults) return null;
            }
            else if ((room.State != GameState.Lobby && !(room.State == GameState.Finished && room.ResultPhase == ResultPhase.GameOver))
                || (playAgain && room.State != GameState.Finished))
            {
                return null;
            }

            // Validate before changing room state, scores or round data, including host overrides.
            if (room.GameType == GameType.FourInARow && room.Players.Count(p => !p.IsScreen) != 2)
                return null;

            if (room.GameType == GameType.GreatMinds && !GreatMindsGameService.HasSupportedTeam(room))
                return null;

            // A brand-new game from the lobby requires readiness or the host override (#66).
            if (room.State == GameState.Lobby && !room.CanStartNewGame())
            {
                _logger.LogInformation("StartGame rejected for room {Code}: players not ready and no host override.", room.Code);
                return null;
            }

            // Validate before mutating the room: a failed Yacht start must remain in the lobby.
            if (room.GameType == GameType.Yacht && room.Players.Count(p => !p.IsScreen) is < 1 or > 8)
                throw new InvalidOperationException("Yacht requires 1–8 Hand players.");

            if (!nextRound)
            {
                // A Four in a Row rematch keeps the finished match so the game can alternate the opener
                // and carry the running wins; the game resets them itself when the seats change.
                var rematch = playAgain && room.GameType == GameType.FourInARow;
                room.Settings = settings ?? room.Settings;
                room.RoundNumber = 0;
                if (!rematch) room.GameData = null;
                room.StateHistory.Clear();
                room.CurrentVote = null;
                room.NextGameVotes.Clear();
                if (!rematch) foreach (var p in room.Players) p.Score = 0;
            }

            room.Settings.Clamp();
            room.RoundNumber++;
            room.State = GameState.Playing;
            room.ResultPhase = null;
            room.IsPaused = false;
            room.TimeRemainingWhenPaused = null;
            
            // Reset Round Data
            room.PlayerAnswers.Clear();
            room.RoundScores.Clear();

            var service = GuardedGameService(room.GameType);
            if (service != null)
            {
                await service.StartRound(room, room.Settings);
            }

            RoomLifecyclePolicy.Normalize(room);
            // Set Timer: play starts after the game's lead-in, and the lead-in does not use up play time.
            var playStarts = DateTime.UtcNow.AddSeconds(room.State == GameState.Playing ? service?.RoundLeadInSeconds ?? 0 : 0);
            room.RoundStartTime = room.State == GameState.Playing ? playStarts : null;
            room.RoundEndTime = room.State == GameState.Playing && room.Settings.TimerDurationSeconds > 0
                ? playStarts.AddSeconds(room.Settings.TimerDurationSeconds)
                : null;
        }
        finally
        {
            room.StateLock.Release();
        }
        
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public async Task<Room?> PauseGame(string code)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        if (!await room.StateLock.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in PauseGame for room {Code}", code);
            return null;
        }
        try
        {
             if (!room.IsPaused && room.RoundEndTime.HasValue)
             {
                 room.IsPaused = true;
                 room.TimeRemainingWhenPaused = room.RoundEndTime.Value - DateTime.UtcNow;
             }
             else
             {
                 return null;
             }
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public async Task<Room?> ResumeGame(string code)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        if (!await room.StateLock.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in ResumeGame for room {Code}", code);
            return null;
        }
        try
        {
            if (room.IsPaused && room.TimeRemainingWhenPaused.HasValue)
            {
                room.IsPaused = false;
                var newEnd = DateTime.UtcNow.Add(room.TimeRemainingWhenPaused.Value);
                // Paused during the lead-in: the start moves by the same amount so the countdown resumes where it stopped.
                if (room.RoundEndTime.HasValue && room.RoundStartTime.HasValue
                    && room.RoundStartTime.Value > room.RoundEndTime.Value - room.TimeRemainingWhenPaused.Value)
                {
                    room.RoundStartTime = room.RoundStartTime.Value + (newEnd - room.RoundEndTime.Value);
                }
                room.RoundEndTime = newEnd;
                room.TimeRemainingWhenPaused = null;
            }
            else
            {
                return null;
            }
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    /// <summary>
    /// Ends the current game. From Playing, the room moves to Finished (results/intermission).
    /// From Finished, the session ends and the room returns to the game-selection lobby (#79).
    /// </summary>
    public async Task<Room?> EndGame(string code)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;

        if (!await room.StateLock.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in EndGame for room {Code}", code);
            return null;
        }
        Room? historySnapshot = null;
        try
        {
            // Guard is evaluated under the lock to avoid a check-then-act race (#112).
            switch (room.State)
            {
                case GameState.Playing:
                    room.State = GameState.Finished;
                    room.ResultPhase = ResultPhase.GameOver;
                    room.IsPaused = false;
                    room.TimeRemainingWhenPaused = null;
                    room.RoundStartTime = null;
                    room.RoundEndTime = null; // Clear timer
                    historySnapshot = GameHistorySnapshot.Capture(room);
                    break;
                case GameState.Finished:
                    if (GameHistorySnapshot.IsBetweenRounds(room))
                        historySnapshot = GameHistorySnapshot.Capture(room);
                    room.GameType = GameType.None;
                    ResetToLobby(room);
                    break;
                default:
                    return room; // Already in the lobby: nothing to end.
            }
        }
        finally
        {
            room.StateLock.Release();
        }

        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        if (historySnapshot != null) await RecordGameHistoryAsync(historySnapshot);
        return room;
    }

    /// <summary>
    /// Saves one finished game to history (#238). Called after the room lock is released and the
    /// update is queued, so the database never delays a finishing move. Failures are logged, never thrown.
    /// </summary>
    public async Task RecordGameHistoryAsync(Room finishedGame)
    {
        if (_scopeFactory == null || finishedGame.Players.Count == 0) return;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var history = scope.ServiceProvider.GetService<IGameHistoryService>();
            if (history != null) await history.RecordGameSession(finishedGame);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recording game history for room {RoomCode}", finishedGame.Code);
        }
    }

    /// <summary>
    /// Clears all per-game runtime state so the next game starts clean. Caller must hold StateLock.
    /// Readiness and the host override are reset because they applied to the game that just ended (#66, #79).
    /// </summary>
    private static void ResetToLobby(Room room)
    {
        room.State = GameState.Lobby;
        room.ResultPhase = null;
        room.GameData = null;
        room.RoundNumber = 0;
        room.RoundStartTime = null;
        room.RoundEndTime = null;
        room.IsPaused = false;
        room.TimeRemainingWhenPaused = null;
        room.PlayerAnswers.Clear();
        room.RoundScores.Clear();
        room.StateHistory.Clear();
        room.CurrentVote = null;
        room.NextGameVotes.Clear();
        room.IsHostOverride = false;
        foreach (var player in room.Players)
        {
            player.IsReady = false;
        }
    }

    public async Task<Room?> SubmitAction(string code, string connectionId, string actionType, System.Text.Json.JsonElement? payload)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        if (!IsRoomMember(room, connectionId)) return null;

        var action = new GameAction(actionType, payload);
        bool success;
        Room? historySnapshot = null;
        await room.StateLock.WaitAsync();
        try
        {
            if (!IsRoomMember(room, connectionId)) return null;
            var service = GuardedGameService(room.GameType);
            if (service == null) return null;
            if (RoomLifecyclePolicy.Normalize(room)) _gameStateManager.MarkDirty(room.Code);
            var resultReview = room.GameType == GameType.Babble && actionType == "VALIDATE_WORD"
                || room.GameType == GameType.Pictophone && actionType is "REVEAL_NEXT" or "STAR_PAGE";
            if (room.State != GameState.Playing && !(room.State == GameState.Finished && resultReview)) return null;

            // Real-time games skip undo: a snapshot per stroke or control press is noise nobody can vote back.
            var snapshot = actionType is not ("SUBMIT_STROKE" or "SUBMIT_DRAFT" or "TICK" or "LAUGH" or "EDIT_WORD") && room.GameType != GameType.CauldronChaos ? CaptureUndoStateLocked(room) : null;
            var wasGameOver = GameHistorySnapshot.IsGameOver(room);
            success = await service.HandleAction(room, action, connectionId);
            if (success && snapshot != null) room.StateHistory.Push(snapshot);
            success |= RoomLifecyclePolicy.Normalize(room);
            if (success && !wasGameOver && GameHistorySnapshot.IsGameOver(room)) historySnapshot = GameHistorySnapshot.Capture(room);
        }
        finally
        {
            room.StateLock.Release();
        }

        if (!success) return null;
        // Game actions may change any Room field, so use a full diff.
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        if (historySnapshot != null) await RecordGameHistoryAsync(historySnapshot);
        return room;
    }

    public async Task<Room?> CalculateRoundScores(string code)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;

        var service = GuardedGameService(room.GameType);
        if (service == null) return null;
        Room? historySnapshot = null;
        await room.StateLock.WaitAsync();
        try
        {
            if (RoomLifecyclePolicy.Normalize(room)) _gameStateManager.MarkDirty(room.Code);
            if (room.State != GameState.Playing) return null;
            await service.EndRound(room);
            RoomLifecyclePolicy.Normalize(room);
            if (GameHistorySnapshot.IsGameOver(room)) historySnapshot = GameHistorySnapshot.Capture(room);
        }
        finally
        {
            room.StateLock.Release();
        }

        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        if (historySnapshot != null) await RecordGameHistoryAsync(historySnapshot);
        return room;
    }

    public async Task<Room?> SetGameType(string code, GameType gameType)
    {
        if (!Enum.IsDefined(gameType)) return null;
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        // Only allow changing game type in Lobby or Finished state?
        // if (room.State != GameState.Lobby && room.State != GameState.Finished) return null;

        if (!await room.StateLock.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in SetGameType for room {Code}", code);
            return null;
        }
        Room? historySnapshot = null;
        try
        {
            if (GameHistorySnapshot.IsBetweenRounds(room))
                historySnapshot = GameHistorySnapshot.Capture(room);
            if (room.GameType != gameType && GameSettings.DefaultTotalRoundsFor(gameType) is int defaultRounds)
            {
                room.Settings.TotalRounds = defaultRounds;
            }
            room.GameType = gameType;
            if (room.State == GameState.Lobby)
            {
                // Choosing a game in the lobby keeps readiness intact.
                room.NextGameVotes.Clear();
            }
            else
            {
                // Leaving an active or finished game: return to a clean lobby so clients switch view (#79).
                ResetToLobby(room);
            }
        }
        finally
        {
            room.StateLock.Release();
        }
        
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        if (historySnapshot != null) await RecordGameHistoryAsync(historySnapshot);
        return room;
    }

    public Room? UpdateSettings(string code, GameSettings settings)
    {
        if (settings == null) return null;
        if (!_rooms.TryGetValue((code ?? string.Empty).Trim().ToUpperInvariant(), out var room)) return null;
        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in UpdateSettings for room {Code}", code);
            return null;
        }
        try
        {
            settings.Clamp();
            room.Settings = settings;
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public Room? UpdateUndoSettings(string code, UndoSettings settings)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in UpdateUndoSettings for room {Code}", code);
            return null;
        }
        try
        {
            room.UndoSettings = settings;
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public Room? VoteNextGame(string code, string playerId, GameType vote)
    {
        if (!Enum.IsDefined(vote)) return null;
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        if (!IsRoomMember(room, playerId)) return null;
        
        if (!room.StateLock.Wait(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("Timeout waiting for StateLock in VoteNextGame for room {Code}", code);
            return null;
        }
        try
        {
            if (!IsRoomMember(room, playerId)) return null;
            room.NextGameVotes[playerId] = vote;
        }
        finally
        {
            room.StateLock.Release();
        }
        _gameStateManager.MarkDirty(room.Code);
        NotifyStatsChanged();
        return room;
    }

    public List<string> ValidateRooms(List<string> codes)
    {
        return codes
            .Where(c => _rooms.ContainsKey(NormalizeCode(c)))
            .Select(c => NormalizeCode(c))
            .ToList();
    }

    public ServerStats GetServerStats()
    {
        var activeRooms = _rooms.Values.ToList();
        var stats = new ServerStats
        {
            ActiveRooms = activeRooms.Count,
            TotalOnlinePlayers = activeRooms.Sum(r => r.Players.Count),
            Uptime = DateTime.UtcNow - System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            Rooms = activeRooms.Select(r => 
            {
                // We must lock to read Players list safely
                if (!r.StateLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    return new RoomSummary
                    {
                        Code = r.Code,
                        GlobalState = r.State.ToString(),
                        GameType = r.GameType.ToString(),
                        PlayerCount = r.Players.Count,
                        IsPublic = r.IsPublic,
                        HostName = "Unknown",
                        RoundNumber = r.RoundNumber,
                        SettingsTimer = r.Settings?.TimerDurationSeconds ?? 0,
                        Settings = r.Settings ?? new GameSettings(),
                        Players = new List<PlayerSummary>()
                    };
                }
                try 
                {
                    return new RoomSummary
                    {
                        Code = r.Code,
                        GlobalState = r.State.ToString(),
                        GameType = r.GameType.ToString(),
                        PlayerCount = r.Players.Count,
                        IsPublic = r.IsPublic,
                        HostName = r.Players.FirstOrDefault(p => p.IsHost)?.Name ?? "Unknown",
                        RoundNumber = r.RoundNumber,
                        SettingsTimer = r.Settings?.TimerDurationSeconds ?? 0,
                        Settings = r.Settings ?? new GameSettings(),
                        Players = r.Players.Select(p => new PlayerSummary 
                        {
                            Name = p.Name,
                            IsHost = p.IsHost,
                            Score = p.Score,
                            UserId = p.UserId,
                            ConnectionId = p.ConnectionId
                        }).ToList()
                    };
                }
                finally
                {
                    r.StateLock.Release();
                }
            }).ToList()
        };

        return stats;
    }

    public void NotifyStatsChanged()
    {
        // Mark dirty, handled by timer
        Interlocked.Exchange(ref _statsDirty, 1);
    }

    private string GenerateRoomCode()
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        return new string(Enumerable.Repeat(chars, 4)
            .Select(s => s[Random.Shared.Next(s.Length)]).ToArray());
    }

    // --- UNDO SYSTEM ---
    // Note: All Save/Undo methods MUST be called within a room.StateLock context.

    private string? CaptureUndoStateLocked(Room room)
    {
        // Snapshot the State, RoundNumber, and GameData
        // We serialize the specific properties relevant to gameplay restore
        // For simplicity, we can serialize the whole Room but exclude transient things like Connections if possible.
        // But Connections (Players) might change too? 
        // Let's stick to GameData + State + RoundNumber + Scores? 
        // Actually, easiest to serialize the whole object, but keep `Players` connectivity out of it?
        // Players list needs to stay current (connectivity), but their Scores/Attributes are part of state.
        // Let's rely on JSON serialization of the Room, but when restoring, we MUST preserve the *current* ConnectionIds 
        // if we want to avoid breaking active sockets. 
        // However, mapping old state to current connections is hard if players left/joined.
        // BETTER APPROACH for MVP: Serialize the whole Room. When restoring, logic handles connection mapping if needed.
        // But wait, if I restore an old Room object, the `Players` list inside it has old Connection IDs.
        // This is fine. The client will just see the old state. 
        // The Service `_rooms` Dictionary holds the reference. We will update the reference's properties.
        try 
        {
            var options = new JsonSerializerOptions { IncludeFields = true };
            return JsonSerializer.Serialize(room, options);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving state for room {RoomCode}", room.Code);
            return null;
        }
    }

    public async Task<Room?> RequestUndo(string code, string connectionId)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        
        await room.StateLock.WaitAsync();
        try
        {
            if (!IsRoomMember(room, connectionId)) return null;
            // If no history, can't undo
            if (room.StateHistory.Count == 0) return null;

            var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
            if (player == null) return null;

            // 1. Host Only Mode (or Host is requesting)
            if (room.UndoSettings.HostOnly || player.IsHost)
            {
                 // Host can bypass vote? Or if HostOnly is TRUE.
                 // If HostOnly=True and Player isn't Host -> Deny.
                 if (room.UndoSettings.HostOnly && !player.IsHost) return null;

                 return PerformUndoLocked(room); 
            }

            // 2. Default Voting Mode (and player is not host, or Voting is ON)
            if (room.UndoSettings.AllowVoting)
            {
                // Start a Vote
                room.CurrentVote = new UndoVote
                {
                    InitiatorId = connectionId,
                    InitiatorName = player.Name,
                    CreatedAt = DateTime.UtcNow
                };
                // Implicit "Yes" from initiator
                room.CurrentVote.Votes[connectionId] = true;
                
                _gameStateManager.MarkDirty(room.Code);
                NotifyStatsChanged();
                return room; // Caller will broadcast "UndoVoteStarted"
            }
        }
        finally
        {
            room.StateLock.Release();
        }

        return null;
    }

    public async Task<UndoVoteSubmission?> SubmitUndoVote(string code, string connectionId, bool vote)
    {
        if (!_rooms.TryGetValue(NormalizeCode(code), out var room)) return null;
        
        await room.StateLock.WaitAsync();
        try
        {
            if (room.CurrentVote == null || !IsRoomMember(room, connectionId)) return null;

            // Eligible voters are connected Hands; Tables and disconnected players do not count.
            var eligibleIds = room.Players
                .Where(p => p.IsConnected && !p.IsScreen)
                .Select(p => p.ConnectionId)
                .ToHashSet();

            if (eligibleIds.Count == 0)
            {
                room.CurrentVote = null;
                _gameStateManager.MarkDirty(room.Code);
                NotifyStatsChanged();
                return new UndoVoteSubmission(room, UndoVoteResult.Failed);
            }

            if (!eligibleIds.Contains(connectionId)) return null;

            room.CurrentVote.Votes[connectionId] = vote;

            var totalPlayers = eligibleIds.Count;
            var eligibleVotes = room.CurrentVote.Votes.Where(kv => eligibleIds.Contains(kv.Key)).ToList();
            var castVotes = eligibleVotes.Count;
            var yesVotes = eligibleVotes.Count(kv => kv.Value);

            // Simple majority of eligible voters
            if (yesVotes > totalPlayers / 2.0)
            {
                room.CurrentVote = null;
                var restored = PerformUndoLocked(room);
                if (restored == null)
                {
                    _gameStateManager.MarkDirty(room.Code);
                    NotifyStatsChanged();
                }
                return new UndoVoteSubmission(room,
                    restored != null ? UndoVoteResult.Passed : UndoVoteResult.Failed);
            }
            
            // If impossible to win (No votes >= 50%)
            // or everyone voted
            if (castVotes == totalPlayers)
            {
                // Vote Finished, failed
                room.CurrentVote = null;
            }

            _gameStateManager.MarkDirty(room.Code);
            NotifyStatsChanged();
            return new UndoVoteSubmission(room,
                room.CurrentVote == null ? UndoVoteResult.Failed : UndoVoteResult.Pending);
        }
        finally
        {
            room.StateLock.Release();
        }
    }

    private Room? PerformUndoLocked(Room currentRoom)
    {
        if (currentRoom.StateHistory.Count == 0) return null;

        var snapshot = currentRoom.StateHistory.Pop();
        try 
        {
            var options = new JsonSerializerOptions { IncludeFields = true };
            var oldState = JsonSerializer.Deserialize<Room>(snapshot, options);
            
            if (oldState == null) return null;
            
            // Overwrite properties
            currentRoom.GameType = oldState.GameType;
            currentRoom.State = oldState.State;
            currentRoom.ResultPhase = oldState.ResultPhase;
            currentRoom.RoundNumber = oldState.RoundNumber;
            currentRoom.GameData = oldState.GameData; // This is the big one (JsonElement or Object)
            currentRoom.RoundScores = oldState.RoundScores;
            currentRoom.PlayerAnswers = oldState.PlayerAnswers;
            foreach (var player in currentRoom.Players)
            {
                var previousPlayer = oldState.Players.FirstOrDefault(p => p.ConnectionId == player.ConnectionId);
                if (previousPlayer != null) player.Score = previousPlayer.Score;
            }
            
            // Re-assign generic GameData requires careful deserialization if it became JsonElement
            if (currentRoom.GameData is JsonElement jsonElement)
            {
                 var service = _gameServices.FirstOrDefault(s => s.GameType == currentRoom.GameType);
                 if (service != null)
                 {
                     currentRoom.GameData = service.DeserializeState(jsonElement);
                 }
            }

            RoomLifecyclePolicy.Normalize(currentRoom);
            _gameStateManager.MarkDirty(currentRoom.Code);
            NotifyStatsChanged();
            return currentRoom;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Undo Failed for room {RoomCode}", currentRoom.Code);
            return null;
        }
    }





}
