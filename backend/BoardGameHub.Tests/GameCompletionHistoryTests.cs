using BoardGameHub.Api.Data;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BoardGameHub.Tests;

/// <summary>Exercises the detached completion capture through persistence and history delivery.</summary>
public sealed class GameCompletionHistoryTests : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly string _databaseName = $"GameCompletion_{Guid.NewGuid():N}";

    public GameCompletionHistoryTests()
    {
        var registrations = new ServiceCollection();
        registrations.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(_databaseName));
        registrations.AddSingleton<HistoryFailureSwitch>();
        registrations.AddScoped<IGameHistoryService, ControllableGameHistoryService>();
        _services = registrations.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task CapturedCompletion_IsPersistedOnceFromSavedRoomSnapshot_AndAcknowledgedInLiveRoom()
    {
        // Arrange
        var hub = new Mock<IHubContext<BoardGameHub.Api.Hubs.GameHub>>();
        var manager = new GameStateManager(hub.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);
        var serializer = new RoomStateSerializer();
        var completionId = Guid.NewGuid().ToString("N");
        var startedAt = DateTime.UtcNow.AddMinutes(-12);
        var completedAt = DateTime.UtcNow;
        var room = new Room
        {
            Code = "HIST1",
            GameType = GameType.Scatterbrain,
            IsPublic = true,
            State = GameState.Playing,
            CurrentGameId = completionId,
            GameStartedAt = startedAt,
            Players =
            [
                new Player { Name = "Ada", Score = 35, UserId = null },
                new Player { Name = "Lin", Score = 20, UserId = "guest:lin" }
            ]
        };
        manager.TrackRoom(room);

        await room.StateLock.WaitAsync();
        try
        {
            room.State = GameState.Finished;
            room.ResultPhase = ResultPhase.GameOver;
            GameHistorySnapshot.Capture(room, completedAt).Should().NotBeNull();
        }
        finally
        {
            room.StateLock.Release();
        }

        var captured = room.PendingGameCompletions.Single();
        room.Players[0].Score = 999; // Later live mutations must not alter the captured history.
        var snapshot = new RoomSnapshot
        {
            RoomCode = room.Code,
            GameType = room.GameType.ToString(),
            State = room.State.ToString(),
            SchemaVersion = 3,
            Revision = 1,
            RoomEnvelopeJson = serializer.Serialize(room),
            CreatedAt = room.CreatedAt,
            UpdatedAt = room.UpdatedAt,
            ExpiresAt = room.ExpiresAt
        };
        var worker = new RoomPersistenceWorker(
            _services.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IRoomService>(),
            manager,
            serializer,
            Array.Empty<IGameService>(),
            NullLogger<RoomPersistenceWorker>.Instance);

        // Act
        worker.QueueSave(snapshot).Should().BeTrue();
        await worker.FlushAsync();

        // Repeated identical notifications must remain idempotent.
        worker.QueueSave(snapshot).Should().BeTrue();
        await worker.FlushAsync();

        // Assert
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await db.GameSessions.Include(item => item.Players).SingleAsync();
        session.Id.Should().Be(completionId);
        session.RoomCode.Should().Be("HIST1");
        session.GameType.Should().Be(nameof(GameType.Scatterbrain));
        session.IsPublic.Should().BeTrue();
        session.StartTime.Should().Be(startedAt);
        session.EndTime.Should().Be(completedAt);
        session.Players.Should().HaveCount(2);
        session.Players.OrderBy(player => player.Rank).Select(player => (player.DisplayName, player.Score, player.Rank))
            .Should().Equal(("Ada", 35, 1), ("Lin", 20, 2));
        session.Players.Should().OnlyContain(player => player.UserId == null);
        captured.Players[0].Score.Should().Be(35);
        room.PendingGameCompletions.Should().BeEmpty();
        (await db.GameSessions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task FailedHistoryWrite_RetainsCompletion_UntilMatchingPersistedSnapshotIsRetried()
    {
        // Arrange
        var failureSwitch = _services.GetRequiredService<HistoryFailureSwitch>();
        failureSwitch.FailuresRemaining = 3;
        var hub = new Mock<IHubContext<BoardGameHub.Api.Hubs.GameHub>>();
        var manager = new GameStateManager(hub.Object, new StateDiffService(), NullLogger<GameStateManager>.Instance);
        var serializer = new RoomStateSerializer();
        var room = new Room
        {
            Code = "RETRY1",
            GameType = GameType.Warships,
            State = GameState.Finished,
            ResultPhase = ResultPhase.GameOver,
            CurrentGameId = Guid.NewGuid().ToString("N"),
            GameStartedAt = DateTime.UtcNow.AddMinutes(-5),
            Players = [new Player { Name = "Mina", Score = 12 }]
        };
        manager.TrackRoom(room);
        await room.StateLock.WaitAsync();
        try
        {
            GameHistorySnapshot.Capture(room, DateTime.UtcNow).Should().NotBeNull();
        }
        finally
        {
            room.StateLock.Release();
        }

        var snapshot = new RoomSnapshot
        {
            RoomCode = room.Code,
            GameType = room.GameType.ToString(),
            State = room.State.ToString(),
            SchemaVersion = 3,
            Revision = 8,
            RoomEnvelopeJson = serializer.Serialize(room),
            CreatedAt = room.CreatedAt,
            UpdatedAt = room.UpdatedAt,
            ExpiresAt = room.ExpiresAt
        };
        var worker = new RoomPersistenceWorker(
            _services.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IRoomService>(),
            manager,
            serializer,
            Array.Empty<IGameService>(),
            NullLogger<RoomPersistenceWorker>.Instance);

        // Act: all bounded attempts fail, leaving the live completion available for retry.
        worker.QueueSave(snapshot).Should().BeTrue();
        await worker.FlushAsync();

        // Assert: a same-revision but different envelope cannot trigger stale completion delivery.
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.GameSessions.CountAsync()).Should().Be(0);
            var persisted = await db.ActiveRooms.SingleAsync();
            persisted.RoomEnvelopeJson.Should().Be(snapshot.RoomEnvelopeJson);
        }
        failureSwitch.Attempts.Should().Be(3);
        room.PendingGameCompletions.Should().ContainSingle();

        var mismatchedSnapshot = new RoomSnapshot
        {
            RoomCode = snapshot.RoomCode,
            GameType = snapshot.GameType,
            State = snapshot.State,
            SchemaVersion = snapshot.SchemaVersion,
            Revision = snapshot.Revision,
            RoomEnvelopeJson = snapshot.RoomEnvelopeJson.Replace("Mina", "Nina", StringComparison.Ordinal),
            CreatedAt = snapshot.CreatedAt,
            UpdatedAt = snapshot.UpdatedAt,
            ExpiresAt = snapshot.ExpiresAt
        };
        worker.QueueSave(mismatchedSnapshot).Should().BeTrue();
        await worker.FlushAsync();
        failureSwitch.Attempts.Should().Be(3);
        room.PendingGameCompletions.Should().ContainSingle();

        // Act: the exact persisted envelope is notified again after the service recovers.
        worker.QueueSave(snapshot).Should().BeTrue();
        await worker.FlushAsync();

        // Assert
        using var finalScope = _services.CreateScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await finalDb.GameSessions.CountAsync()).Should().Be(1);
        failureSwitch.Attempts.Should().Be(4);
        room.PendingGameCompletions.Should().BeEmpty();
    }

    private sealed class HistoryFailureSwitch
    {
        public int FailuresRemaining { get; set; }
        public int Attempts { get; set; }
    }

    private sealed class ControllableGameHistoryService : IGameHistoryService
    {
        private readonly GameHistoryService _inner;
        private readonly HistoryFailureSwitch _failureSwitch;

        public ControllableGameHistoryService(AppDbContext context, HistoryFailureSwitch failureSwitch)
        {
            _inner = new GameHistoryService(context);
            _failureSwitch = failureSwitch;
        }

        public Task RecordGameSession(GameCompletionSnapshot completion)
        {
            _failureSwitch.Attempts++;
            if (_failureSwitch.FailuresRemaining > 0)
            {
                _failureSwitch.FailuresRemaining--;
                throw new InvalidOperationException("Injected history storage failure.");
            }
            return _inner.RecordGameSession(completion);
        }

        public Task<List<GameSessionPlayer>> GetUserGameHistory(string userId, int count = 20) =>
            _inner.GetUserGameHistory(userId, count);
    }
}
