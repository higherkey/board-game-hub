using BoardGameHub.Api.Services;
using BoardGameHub.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;

namespace BoardGameHub.Api.Hubs;
using System.Security.Claims;
using System.Text.Json;
using BoardGameHub.Api.Models; // Explicitly for GameSettings


public class GameHub : Hub
{
    private readonly IRoomService _roomService;
    private readonly IGameHistoryService _historyService;
    private readonly IConfiguration _configuration;

    /// <summary>The server's clock in Unix milliseconds, so clients can correct their countdowns (#272).</summary>
    public long GetServerTime() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public async Task<List<GameSessionPlayer>> GetGameHistory()
    {
        var userId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return new List<GameSessionPlayer>();

        return await _historyService.GetUserGameHistory(userId, 20);
    }

    public async Task SubmitAction(string roomCode, string actionType, JsonElement payload)
    {
        roomCode = NormalizeCode(roomCode);
        // State update broadcast via GameStateManager
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, actionType, payload);
    }

    private readonly ILogger<GameHub> _logger;

    public GameHub(IRoomService roomService, IGameHistoryService historyService, ILogger<GameHub> logger, IConfiguration configuration)
    {
        _roomService = roomService;
        _historyService = historyService;
        _logger = logger;
        _configuration = configuration;
    }

    public async Task JoinLobby()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "LobbyGroup");
    }

    public async Task LeaveLobby()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "LobbyGroup");
    }

    public Task<List<string>> ValidateRooms(List<string> codes)
    {
        return Task.FromResult(_roomService.ValidateRooms(codes));
    }

    public async Task<Room> CreateRoom(string playerName, bool isPublic, string gameType = "OneAndOnly", string? guestId = null, bool isScreen = false)
    {
        if (!Enum.TryParse<GameType>(gameType, true, out var type) || !Enum.IsDefined(type))
        {
            throw new HubException("Unknown game type.");
        }
        var userId = ResolveUserId(guestId);
        // If logged in, preferred username might come from claims, or they can override it. 
        // For now, let's prioritize the submitted name, but link the userId.
        var avatarUrl = Context.User?.FindFirst("AvatarUrl")?.Value;

        // A client that moves to a new room without reloading keeps the same connection, so leave the old room first.
        await LeaveCurrentRoomAsync();

        var room = _roomService.CreateRoom(Context.ConnectionId, playerName, isPublic, type, userId, avatarUrl, isScreen);
        
        // Log creation
        _logger.LogInformation("[GameHub] Room Created: {Code}, GameType: {GameType}, Host: {Host}", room.Code, room.GameType, playerName);

        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        // Send TURN credentials to the creator
        await SendTurnCredentialsToClient();

        // Broadcast to the creator (and anyone else in the group, though it's just them)
        await Clients.Group(room.Code.ToUpper()).SendAsync("PlayerJoined", room.Players);

        // Private Session Token for Reconnection
        var callerPlayer = room.Players.FirstOrDefault(p => p.ConnectionId == Context.ConnectionId);
        if (callerPlayer != null)
        {
            await Clients.Caller.SendAsync("SessionAssigned", callerPlayer.SessionId);
        }
        
        // Public Lobby Update
        if (room.IsPublic)
        {
            await Clients.Group("LobbyGroup").SendAsync("PublicRoomCreated", await RoomClientState.ForLobbyAsync(room));
        }

        return await RoomClientState.ForCallerAsync(room, Context.ConnectionId);
    }

    public async Task StartGame(string roomCode, GameSettings settings)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);
        EnsurePlayerCount(existingRoom);

        if (existingRoom.State == GameState.Lobby && !existingRoom.CanStartNewGame())
        {
            throw new HubException("Cannot start yet: every player must be ready, or the host must force room ready.");
        }

        var room = await _roomService.StartGame(roomCode, settings);
        if (room != null)
        {
            await RoomClientState.BroadcastAsync(Clients, room, "GameStarted");
            // If game starts, does it vanish from public lobby? Usually "Lobby" state rooms are shown.
            // When State becomes "Playing", it disappears from GetPublicRooms().
            // So we should broadcast this as a deletion (or update that implies removal).
            // Let's assume frontend filters by state, or we send a delete if state changes.
            // GetPublicRooms filters by `r.State == GameState.Lobby`.
            // So if state changes to Playing, we should send "PublicRoomDeleted" (from the list perspective) or "PublicRoomUpdated".
            // Sending "PublicRoomDeleted" is cleaner for the list.
            if (room.IsPublic)
            {
                 // Removing from public view
                 await Clients.Group("LobbyGroup").SendAsync("PublicRoomDeleted", roomCode);
            }
        }
    }

    public async Task PauseGame(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        await _roomService.PauseGame(roomCode);
    }

    public async Task ResumeGame(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        await _roomService.ResumeGame(roomCode);
    }

    public async Task EndGame(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        var room = await _roomService.EndGame(roomCode);
        if (room == null || room.State != GameState.Lobby) return;

        // Ending from the results screen returns everyone to game selection (#79).
        await Clients.Group(NormalizeCode(roomCode)).SendAsync("GameTypeChanged", room.GameType.ToString());
        if (room.IsPublic)
        {
            await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
        }
    }

    public async Task SetGameType(string roomCode, string gameType)
    {
        roomCode = NormalizeCode(roomCode);
        _logger.LogInformation("[GameHub] SetGameType Request: Room={Room}, Type={GameType}", roomCode, gameType);
        if (Enum.TryParse<GameType>(gameType, true, out var type) && Enum.IsDefined(type))
        {
            var existingRoom = _roomService.GetRoom(roomCode);
            if (existingRoom == null)
            {
                _logger.LogWarning("[GameHub] SetGameType Failed: Room {Room} not found in RoomService.", roomCode);
                return;
            }
            EnsureHost(existingRoom);

            var room = await _roomService.SetGameType(roomCode, type);
            if (room != null)
            {
                _logger.LogInformation("[GameHub] SetGameType Success: Room={Room}, Enum={Enum}", roomCode, type);
                await Clients.Group(NormalizeCode(roomCode)).SendAsync("GameTypeChanged", type.ToString());
                // Redundant broadcast removed? Or kept for legacy? 
                // Clients.All is definitely bad. Removing it.
                // await Clients.All.SendAsync("RoomGameTypeChanged", roomCode.ToUpper(), type.ToString());
                
                if (room.IsPublic)
                {
                    // If switching back to Lobby state (SetGameType logic does this), it reappears!
                    if (room.State == GameState.Lobby)
                    {
                         await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
                         // Or "PublicRoomCreated" if it wasn't there? "Updated" is safer if upsert logic used.
                    }
                }
            }
            else
            {
                _logger.LogWarning("[GameHub] SetGameType Failed: Room {Room} not found in RoomService.", roomCode);
            }
        }
        else
        {
            _logger.LogWarning("[GameHub] SetGameType Failed: Could not parse {GameType} as GameType enum.", gameType);
        }
    }

    public async Task SetHostPlayer(string roomCode, string targetConnectionId)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        var room = _roomService.SetHostPlayer(roomCode, targetConnectionId);
        if (room != null && room.IsPublic && room.State == GameState.Lobby)
        {
            await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
        }
    }

    public async Task RemoveHostPlayer(string roomCode, string targetConnectionId)
    {
        roomCode = NormalizeCode(roomCode);
        var room = _roomService.RemoveHostPlayer(roomCode, Context.ConnectionId, targetConnectionId);
        if (room != null)
        {
            await RoomClientState.BroadcastAsync(Clients, room, "RoomUpdated");
        }
    }

    public Task VoteNextGame(string roomCode, string gameType)
    {
        roomCode = NormalizeCode(roomCode);
        if (Enum.TryParse<GameType>(gameType, true, out var type) && Enum.IsDefined(type))
        {
            _roomService.VoteNextGame(roomCode, Context.ConnectionId, type);
        }
        return Task.CompletedTask;
    }
    
    public async Task UpdateSettings(string roomCode, GameSettings settings)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        var room = _roomService.UpdateSettings(roomCode, settings);
        if (room != null)
        {
            await Clients.Group(NormalizeCode(roomCode)).SendAsync("SettingsUpdated", settings);
            if (room.IsPublic && room.State == GameState.Lobby)
            {
                 // Settings (like timer) don't show on card usually, but good to keep sync.
                 await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
            }
        }
    }



    public Task UpdateUndoSettings(string roomCode, UndoSettings settings)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return Task.CompletedTask;
        EnsureHost(existingRoom);

        _roomService.UpdateUndoSettings(roomCode, settings);
        return Task.CompletedTask;
    }

    public async Task RequestUndo(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        var room = await _roomService.RequestUndo(roomCode, Context.ConnectionId);
        if (room != null)
        {
            // If room returned, check if Vote started or Undo happened
            if (room.CurrentVote != null)
            {
                await Clients.Group(NormalizeCode(roomCode)).SendAsync("UndoVoteStarted", room.CurrentVote);
            }
            else
            {
                // Immediate undo happened
                // await Clients.Group(NormalizeCode(roomCode)).SendAsync("GameRestored", room); 
                // Let the GameStateManager handle the state update.
            }
        }
    }

    public async Task SubmitUndoVote(string roomCode, bool vote)
    {
        roomCode = NormalizeCode(roomCode);
        var submission = await _roomService.SubmitUndoVote(roomCode, Context.ConnectionId, vote);
        if (submission == null) return;

        if (submission.Result == UndoVoteResult.Pending)
        {
            await Clients.Group(NormalizeCode(roomCode)).SendAsync("UndoVoteUpdate", submission.Room.CurrentVote);
        }
        else
        {
            // Retain the event name and single string argument for older clients.
            await Clients.Group(NormalizeCode(roomCode)).SendAsync("UndoVoteFinished", submission.Result.ToString());
        }
    }

    public async Task<List<Room>> GetPublicRooms()
    {
        var rooms = await Task.WhenAll(_roomService.GetPublicRooms().Select(RoomClientState.ForLobbyAsync));
        return rooms.Where(room => room.State == GameState.Lobby).ToList();
    }

    public async Task<Room?> JoinRoom(string roomCode, string playerName, string? guestId = null, bool isScreen = false, string? sessionId = null)
    {
        roomCode = NormalizeCode(roomCode);
        var userId = ResolveUserId(guestId);
        var avatarUrl = Context.User?.FindFirst("AvatarUrl")?.Value;

        // Joining a different room on the same connection leaves the old one; rejoining the same room keeps the seat.
        await LeaveCurrentRoomAsync(roomCode);

        var room = _roomService.JoinRoom(roomCode, Context.ConnectionId, playerName, userId, avatarUrl, isScreen, sessionId);
        if (room == null) return null;

        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        
        // Send TURN credentials to the joining player
        await SendTurnCredentialsToClient();

        // Private Session Token for Reconnection
        var callerPlayer = room.Players.FirstOrDefault(p => p.ConnectionId == Context.ConnectionId);
        if (callerPlayer != null)
        {
            await Clients.Caller.SendAsync("SessionAssigned", callerPlayer.SessionId);
        }
        
        // Notify others in group
        await Clients.Group(room.Code).SendAsync("PlayerJoined", room.Players);
        
        // Public Lobby Update
        if (room.IsPublic && room.State == GameState.Lobby)
        {
            await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
        }

        return await RoomClientState.ForCallerAsync(room, Context.ConnectionId);
    }

    public async Task ToggleReady(string roomCode, bool? forcedState = null)
    {
        roomCode = NormalizeCode(roomCode);
        if (forcedState != null)
        {
            _logger.LogInformation("[Hub] Host override ToggleReady: {RoomCode}, ForcedState: {State}", roomCode, forcedState);
        }
        var room = _roomService.ToggleReady(roomCode, Context.ConnectionId, forcedState);
        if (room != null)
        {
            await RoomClientState.BroadcastAsync(Clients, room, "RoomUpdated");
        }
    }

    public async Task RenamePlayer(string newName)
    {
        var room = _roomService.RenamePlayer(Context.ConnectionId, newName);
        if (room != null)
        {
            // Broadcast generic PlayerJoined to update the list, or we could make a specific PlayerRenamed event
            // Re-using PlayerJoined is easiest for now as the frontend likely just refreshes the list.
            await Clients.Group(room.Code).SendAsync("PlayerJoined", room.Players);
            
            if (room.IsPublic && room.State == GameState.Lobby)
            {
                await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
            }
        }
    }

    public Task ChangeRole(bool isScreen)
    {
        _roomService.ChangeRole(Context.ConnectionId, isScreen);
        return Task.CompletedTask;
    }

    public async Task SubmitAnswers(string roomCode, List<string> answers)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { answers });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_ANSWERS", payload);
    }

    public async Task SubmitClue(string roomCode, string clue)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { clue });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_CLUE", payload);
    }

    public async Task SubmitGuess(string roomCode, string guess)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { guess });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_GUESS", payload);
    }

    public async Task SubmitBreakingNewsSlot(string roomCode, int slotId, string value)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { slotId, value });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_SLOT", payload);
    }

    // --- Deepfake Methods ---
    
    public async Task SubmitPictophonePage(string roomCode, string content)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { content });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_PAGE", payload);
    }

    public async Task SubmitPictophoneDraft(string roomCode, string content)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { content });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_DRAFT", payload);
    }

    public async Task ForcePictophoneNext(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "FORCE_NEXT_PHASE", null);
    }

    public async Task RevealPictophoneNext(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "REVEAL_NEXT", null);
    }

    public async Task StarPictophonePage(string roomCode, int bookIndex, int pageIndex)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { bookIndex, pageIndex });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "STAR_PAGE", payload);
    }

    public List<string> GetPictophoneSuggestions()
    {
        var service = _roomService.GetGameService<PictophoneService>(GameType.Pictophone);
        return service?.GetPromptSuggestions() ?? new List<string>();
    }

    public List<ScatterbrainData.ListMetadata> GetScatterbrainLists()
    {
        return ScatterbrainData.GetListsMetadata();
    }

    public async Task DeepfakeStroke(string roomCode, string pathData, string color)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { pathData, color });
        // The server picks each artist's ink, so the colour is ignored; it stays in the signature for older clients.
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_STROKE", payload);
    }

    public async Task DeepfakeVote(string roomCode, string accusedId)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { accusedId });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_VOTE", payload);
    }

    public async Task DeepfakeAiGuess(string roomCode, string guess)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { guess });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_AI_GUESS", payload);
    }

    // --- Wisecrack Methods ---

    public async Task SubmitWisecrackAnswer(string roomCode, string promptId, string answer)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { promptId, answer });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_ANSWER", payload);
    }

    public async Task SubmitWisecrackVote(string roomCode, int choice)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { choice });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_VOTE", payload);
    }

    public async Task NextWisecrackBattle(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "NEXT_BATTLE", null);
    }


    public async Task SubmitPoppycockDefinition(string roomCode, string definition)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { definition });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_DEFINITION", payload);
    }

    public async Task SubmitPoppycockVote(string roomCode, string votedId)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { votedId });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_VOTE", payload);
    }

    public async Task EndRound(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        try
        {
            if (string.IsNullOrEmpty(roomCode)) return;

            var existingRoom = _roomService.GetRoom(roomCode);
            if (existingRoom == null) return;
            // The host ends rounds. Once a round's time is up anyone seated may end it too,
            // so a dropped host can't leave the table stuck at 00:00.
            if (!IsTimedOutRoundMember(existingRoom)) EnsureHost(existingRoom);

            var room = await _roomService.CalculateRoundScores(roomCode.Trim().ToUpperInvariant());

            if (room != null)
            {
                // History is recorded once, when the game ends, by RoomService (#238).
                await RoomClientState.BroadcastAsync(Clients, room, "RoundEnded");
            }
        }
        catch (HubException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in EndRound for room {RoomCode}", roomCode);
            throw new HubException("An unexpected error occurred during score calculation.");
        }
    }

    public async Task NextRound(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        if (string.IsNullOrEmpty(roomCode)) return;

        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        // Start next round with same settings, but new letter/list
        var room = await _roomService.NextRound(roomCode);
        if (room != null)
        {
           await RoomClientState.BroadcastAsync(Clients, room, "GameStarted");
           
           if (room.IsPublic && room.State == GameState.Playing)
           {
                // Game started from Lobby -> Delete from public list
                await Clients.Group("LobbyGroup").SendAsync("PublicRoomDeleted", roomCode);
           }
        }
    }

    public async Task PlayAgain(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        if (string.IsNullOrEmpty(roomCode)) return;
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        var userId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!_roomService.CanPlayAgain(existingRoom, Context.ConnectionId, userId))
            throw new HubException("Unauthorized: Only an authorized host can perform this action.");
        EnsurePlayerCount(existingRoom);

        var room = await _roomService.PlayAgain(roomCode);
        if (room != null)
            await RoomClientState.BroadcastAsync(Clients, room, "GameStarted");
    }

    public async Task SendMessage(string roomCode, string message)
    {
        roomCode = NormalizeCode(roomCode);
        var room = _roomService.GetRoom(NormalizeCode(roomCode));
        if (room == null || !_roomService.IsRoomMember(room, Context.ConnectionId)) return;
        await Clients.Group(room.Code).SendAsync("ReceiveMessage", Context.ConnectionId, message);
    }

    // WebRTC Signaling Methods: relay only between connections in the same room.
    public async Task SendOffer(string targetConnectionId, string sdp)
    {
        if (!_roomService.AreInSameRoom(Context.ConnectionId, targetConnectionId)) return;
        await Clients.Client(targetConnectionId).SendAsync("ReceiveOffer", Context.ConnectionId, sdp);
    }

    public async Task SendAnswer(string targetConnectionId, string sdp)
    {
        if (!_roomService.AreInSameRoom(Context.ConnectionId, targetConnectionId)) return;
        await Clients.Client(targetConnectionId).SendAsync("ReceiveAnswer", Context.ConnectionId, sdp);
    }

    public async Task SendIceCandidate(string targetConnectionId, string candidate)
    {
        if (!_roomService.AreInSameRoom(Context.ConnectionId, targetConnectionId)) return;
        await Clients.Client(targetConnectionId).SendAsync("ReceiveIceCandidate", Context.ConnectionId, candidate);
    }
    
    public async Task LeaveRoom(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        // The connection map determines the room being left, even if the supplied code is wrong.
        await LeaveCurrentRoomAsync();
    }

    /// <summary>
    /// Soft-leave the room this connection belongs to (the same as LeaveRoom), unless it is <paramref name="keepRoomCode"/>.
    /// </summary>
    private async Task LeaveCurrentRoomAsync(string? keepRoomCode = null)
    {
        var currentCode = _roomService.GetRoomCodeForConnection(Context.ConnectionId);
        if (keepRoomCode != null && currentCode == keepRoomCode) return;

        var room = _roomService.RemovePlayer(Context.ConnectionId);
        if (room != null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, room.Code);
            await Clients.Group(room.Code).SendAsync("PlayerJoined", room.Players);
            
            if (room.IsPublic && room.State == GameState.Lobby)
            {
                 await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
            }
        }
    }

    // --- Symbology Methods ---

    public async Task SymbologyPlaceMarker(string roomCode, string icon, string markerType, string color)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { icon, markerType, color });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "PLACE_MARKER", payload);
    }

    public async Task SymbologyRemoveMarker(string roomCode, string markerId)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { markerId });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "REMOVE_MARKER", payload);
    }

    public async Task UniversalTranslatorToken(string roomCode, string token)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { token });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_TOKEN", payload);
    }

    public async Task UniversalTranslatorVote(string roomCode, string targetId)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { accusedId = targetId });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_VOTE", payload);
    }
    
    public async Task UniversalTranslatorForcePhase(string roomCode, string phaseName)
    {
        roomCode = NormalizeCode(roomCode);
        var existingRoom = _roomService.GetRoom(roomCode);
        if (existingRoom == null) return;
        EnsureHost(existingRoom);

        var payload = JsonSerializer.SerializeToElement(new { phase = phaseName });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "FORCE_PHASE", payload);
    }

    public async Task UniversalTranslatorPickWord(string roomCode, string word)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { word });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "PICK_WORD", payload);
    }

    public async Task SubmitSushiTrainSelection(string roomCode, string cardId)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { cardId });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "SUBMIT_SELECTION", payload);
    }

    public async Task ToggleSushiTrainChopsticks(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "TOGGLE_CHOPSTICKS", null);
    }

    public async Task SubmitGreatMindsCard(string roomCode, int cardValue)
    {
        roomCode = NormalizeCode(roomCode);
        var payload = JsonSerializer.SerializeToElement(new { cardValue });
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "PLAY_CARD", payload);
    }

    public async Task SubmitGreatMindsSync(string roomCode)
    {
        roomCode = NormalizeCode(roomCode);
        await _roomService.SubmitAction(roomCode, Context.ConnectionId, "PROPOSE_SYNC", null);
    }

    /// <summary>
    /// How far a Great Minds player has lifted their card, from 0 to 1. It is relayed straight to the room and
    /// never stored, so a slow lift costs no state broadcasts or undo snapshots.
    /// </summary>
    public async Task GreatMindsPresence(string roomCode, double value)
    {
        var room = _roomService.GetRoom(NormalizeCode(roomCode));
        if (room == null || room.GameType != GameType.GreatMinds || !_roomService.IsRoomMember(room, Context.ConnectionId)) return;
        if (double.IsNaN(value)) return;
        await Clients.OthersInGroup(room.Code).SendAsync("GameEvent", "GM_PRESENCE",
            new { connectionId = Context.ConnectionId, value = Math.Clamp(value, 0, 1) });
    }

    public async Task CloverDragMove(string roomCode, string cardId, double x, double y)
    {
        roomCode = NormalizeCode(roomCode);
        var room = _roomService.GetRoom(NormalizeCode(roomCode));
        if (room == null || !_roomService.IsRoomMember(room, Context.ConnectionId)) return;
        // Direct relay to others in the room to keep dragging smooth and bypass state persistence
        await Clients.OthersInGroup(room.Code).SendAsync("CloverCardMoved", Context.ConnectionId, cardId, x, y);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var room = _roomService.RemovePlayer(Context.ConnectionId);
        
        if (room != null)
        {
             // Notify the room group, because RemovePlayer only does internal logic
             // But wait, RemovePlayer returns the room object.
             // We need to notify the room that a player left.
             await Clients.Group(room.Code).SendAsync("PlayerJoined", room.Players);
             
             if (room.IsPublic && room.State == GameState.Lobby)
             {
                 await Clients.Group("LobbyGroup").SendAsync("PublicRoomUpdated", await RoomClientState.ForLobbyAsync(room));
             }
        }
        
        await base.OnDisconnectedAsync(exception);
    }
    
    private async Task SendTurnCredentialsToClient()
    {
        var turnConfig = _configuration.GetSection("TurnServer").Get<TurnCredentials>();
        if (turnConfig != null && !string.IsNullOrEmpty(turnConfig.Url))
        {
            await Clients.Caller.SendAsync("ReceiveTurnCredentials", turnConfig);
        }
    }

    private static string NormalizeCode(string roomCode) => (roomCode ?? string.Empty).Trim().ToUpperInvariant();

    // Authenticated callers use their account id; guests get a namespaced id that can never equal an account id.
    private string? ResolveUserId(string? guestId)
    {
        var claimId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrEmpty(claimId)) return claimId;
        return string.IsNullOrWhiteSpace(guestId) ? null : "guest:" + guestId.Trim();
    }

    /// <summary>Say why a start would be refused, rather than letting it fail silently.</summary>
    private static void EnsurePlayerCount(Room room)
    {
        if (room.GameType == GameType.FourInARow && room.Players.Count(p => !p.IsScreen) != 2)
            throw new HubException("Four in a Row needs exactly 2 players on phones.");
        if (room.GameType == GameType.GreatMinds && !GreatMindsGameService.HasSupportedTeam(room))
            throw new HubException("Great Minds needs 2 to 4 connected Hand players.");
    }

    private bool IsTimedOutRoundMember(Room room) =>
        room.State == GameState.Playing
        && !room.IsPaused
        && room.RoundEndTime is { } end
        && DateTime.UtcNow >= end
        && room.Players.Any(p => p.ConnectionId == Context.ConnectionId);

    private void EnsureHost(Room room)
    {
        var userId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!_roomService.IsAuthorizedHost(room, Context.ConnectionId, userId))
        {
            throw new HubException("Unauthorized: Only an authorized host can perform this action.");
        }
    }
}
