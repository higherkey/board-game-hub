using BoardGameHub.Api.Data;
using BoardGameHub.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace BoardGameHub.Api.Services;

public class GameHistoryService : IGameHistoryService
{
    private readonly AppDbContext _context;

    public GameHistoryService(AppDbContext context)
    {
        _context = context;
    }

    public async Task RecordGameSession(GameCompletionSnapshot completion)
    {
        if (completion.Players.IsDefaultOrEmpty || await _context.GameSessions.AnyAsync(s => s.Id == completion.Id)) return;

        // Find all User IDs in the room and check which ones actually exist in the DB
        var potentialUserIds = completion.Players
            .Select(p => p.UserId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct()
            .ToList();

        var validUserIds = new HashSet<string>();
        if (potentialUserIds.Any())
        {
            validUserIds = (await _context.Users
                .Where(u => potentialUserIds.Contains(u.Id))
                .Select(u => u.Id)
                .ToListAsync())
                .ToHashSet();
        }

        var session = new GameSession
        {
            Id = completion.Id,
            RoomCode = completion.RoomCode,
            GameType = completion.GameType,
            IsPublic = completion.IsPublic,
            StartTime = completion.StartedAt,
            EndTime = completion.CompletedAt
        };

        var sessionPlayers = new List<GameSessionPlayer>();
        
        // Sorting players by score to determine rank
        var sortedPlayers = completion.Players.OrderByDescending(p => p.Score).ToList();
        
        for (int i = 0; i < sortedPlayers.Count; i++)
        {
            var p = sortedPlayers[i];
            var userId = p.UserId;
            
            // If UserId is empty string or not found in DB (Guest UUID), set to null
            if (string.IsNullOrEmpty(userId) || !validUserIds.Contains(userId))
            {
                userId = null;
            }

            sessionPlayers.Add(new GameSessionPlayer
            {
                GameSessionId = session.Id,
                UserId = userId,
                DisplayName = p.DisplayName,
                Score = p.Score,
                Rank = i + 1
            });
        }
        
        session.Players = sessionPlayers;
        
        _context.GameSessions.Add(session);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsDuplicateSessionId(ex))
        {
            // Concurrent notifications for the same immutable completion are success.
        }
    }

    private static bool IsDuplicateSessionId(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException!)
            if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_GameSessions" }) return true;
        return false;
    }

    public async Task<List<GameSessionPlayer>> GetUserGameHistory(string userId, int count = 20)
    {
        return await _context.GameSessionPlayers
            .Where(p => p.UserId == userId)
            .Include(p => p.GameSession!)
                .ThenInclude(gs => gs.Players)
            .OrderByDescending(p => p.GameSession != null ? p.GameSession.EndTime : DateTime.MinValue)
            .Take(count)
            .ToListAsync();
    }
}
