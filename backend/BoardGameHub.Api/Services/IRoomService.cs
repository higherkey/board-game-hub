using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

public interface IRoomService
{
    // Host & Room Management
    Room CreateRoom(string hostConnectionId, string hostName, bool isPublic, GameType gameType = GameType.Scatterbrain, string? userId = null, string? avatarUrl = null, bool isScreen = false);
    Room? JoinRoom(string code, string connectionId, string playerName, string? userId = null, string? avatarUrl = null, bool isScreen = false, string? sessionId = null);
    void RebindPlayerConnection(Room room, string oldConnectionId, string newConnectionId);
    Room? ToggleReady(string code, string connectionId, bool? forcedState = null);
    Room? RemovePlayer(string connectionId);
    /// <summary>The code of the room this connection currently belongs to, or null.</summary>
    string? GetRoomCodeForConnection(string connectionId);
    Room? GetRoom(string code);
    List<Room> GetPublicRooms();
    bool IsAuthorizedHost(Room room, string connectionId, string? userId = null);
    bool CanPlayAgain(Room room, string connectionId, string? userId = null);
    bool IsRoomMember(Room room, string connectionId);
    bool AreInSameRoom(string connectionIdA, string connectionIdB);
    Room? SetHostPlayer(string code, string connectionId);
    Room? RemoveHostPlayer(string code, string requesterConnectionId, string targetConnectionId);
    Room? RenamePlayer(string connectionId, string newName);
    Room? ChangeRole(string connectionId, bool isScreen);
    void TerminateRoom(string code);
    void RehydrateRoom(Room room);
    void EvictRoom(string code);

    // Game Flow
    Task<Room?> StartGame(string code, GameSettings? settings = null);
    Task<Room?> NextRound(string code);
    Task<Room?> PlayAgain(string code);
    Task<Room?> PauseGame(string code);
    Task<Room?> ResumeGame(string code);
    Task<Room?> EndGame(string code);
    Task<Room?> SubmitAction(string code, string connectionId, string actionType, System.Text.Json.JsonElement? payload);
    Task<Room?> CalculateRoundScores(string code);
    /// <summary>Saves one finished game to history. Pass a snapshot taken under the room lock; failures are logged, never thrown.</summary>
    Task RecordGameHistoryAsync(Room finishedGame);
    
    // Settings & Configuration
    Task<Room?> SetGameType(string code, GameType gameType);
    Room? UpdateSettings(string code, GameSettings settings);
    Room? UpdateUndoSettings(string code, UndoSettings settings);
    Room? VoteNextGame(string code, string playerId, GameType vote);
    
    // Undo System
    Task<Room?> RequestUndo(string code, string connectionId);
    Task<UndoVoteSubmission?> SubmitUndoVote(string code, string connectionId, bool vote);

    // Stats & Helpers
    List<string> ValidateRooms(List<string> codes);
    ServerStats GetServerStats();
    void NotifyStatsChanged();
    T? GetGameService<T>(GameType type) where T : class;
}
