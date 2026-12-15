using System.Collections.Immutable;

namespace BoardGameHub.Api.Models;

public sealed record GameCompletionPlayerSnapshot(
    string DisplayName,
    string? UserId,
    int Score,
    bool IsScreen);

public sealed record GameCompletionSnapshot(
    string Id,
    string RoomCode,
    string GameType,
    bool IsPublic,
    DateTime StartedAt,
    DateTime CompletedAt,
    ImmutableArray<GameCompletionPlayerSnapshot> Players);
