using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace BoardGameHub.Tests.Services.Games.GreatMinds;

public class GreatMindsGameServiceTests
{
    private readonly GreatMindsGameService _service =
        new(new Mock<ILogger<GreatMindsGameService>>().Object, new Random(7));

    private static Room NewRoom(int hands = 2, bool withTable = true)
    {
        var room = new Room { Code = "MIND", GameType = GameType.GreatMinds, State = GameState.Playing };
        for (var i = 1; i <= hands; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}" });
        if (withTable) room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });
        return room;
    }

    private async Task<(Room Room, GreatMindsGameState State)> Started(int hands = 2)
    {
        var room = NewRoom(hands);
        await _service.StartRound(room, new GameSettings());
        return (room, (GreatMindsGameState)room.GameData!);
    }

    private Task<bool> Act(Room room, string type, string by, object? payload = null) =>
        _service.HandleAction(room, new GameAction(type, payload == null ? null : JsonSerializer.SerializeToElement(payload)), by);

    private Task<bool> Play(Room room, string by, int card) => Act(room, "PLAY_CARD", by, new { cardValue = card });

    private async Task AllReady(Room room)
    {
        foreach (var hand in room.Players.Where(p => !p.IsScreen).ToList())
            await Act(room, "READY", hand.ConnectionId);
    }

    [Fact]
    public async Task StartRound_DealsOneCardToEachHand_AndNoneToTheTable()
    {
        var settings = new GameSettings { TimerDurationSeconds = 60 };
        var room = NewRoom(3);

        await _service.StartRound(room, settings);

        var state = Assert.IsType<GreatMindsGameState>(room.GameData);
        Assert.Equal(GreatMindsPhase.Focus, state.Phase);
        Assert.Equal(1, state.CurrentLevel);
        Assert.Equal(3, state.Lives);
        Assert.Equal(1, state.SyncTokens);
        Assert.Equal(new[] { "p1", "p2", "p3" }, state.PlayerOrder);
        Assert.All(state.PlayerHands.Values, hand => Assert.Single(hand));
        Assert.False(state.PlayerHands.ContainsKey("tv"));
        Assert.Equal(3, state.PlayerHands.Values.SelectMany(h => h).Distinct().Count());
        Assert.Equal(0, settings.TimerDurationSeconds);
    }

    [Fact]
    public async Task Ready_OpensPlayOnlyWhenEveryHandIsReady()
    {
        var (room, state) = await Started();

        Assert.True(await Act(room, "READY", "p1"));
        Assert.Equal(GreatMindsPhase.Focus, state.Phase);
        Assert.False(await Act(room, "READY", "tv"));

        Assert.True(await Act(room, "READY", "p2"));
        Assert.Equal(GreatMindsPhase.Playing, state.Phase);
        Assert.Empty(state.ReadyIds);
        Assert.Equal(GreatMindsMoment.LevelStart, state.LastMoment);
    }

    [Fact]
    public async Task Ready_IgnoresADisconnectedHand()
    {
        var (room, state) = await Started();
        room.Players.Single(p => p.ConnectionId == "p2").IsConnected = false;

        await Act(room, "READY", "p1");

        Assert.Equal(GreatMindsPhase.Playing, state.Phase);
    }

    [Fact]
    public async Task PlayCard_IsRefusedWhileFocusing_AndForAnyCardButYourLowest()
    {
        var (room, state) = await Started();
        state.PlayerHands["p1"] = new List<int> { 10, 20 };

        Assert.False(await Play(room, "p1", 10));
        await AllReady(room);
        Assert.False(await Play(room, "p1", 20));
        Assert.False(await Play(room, "p1", 99));
        Assert.Equal(new[] { 10, 20 }, state.PlayerHands["p1"]);
    }

    [Fact]
    public async Task PlayCard_InOrder_BuildsTheStack()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 12, 50 };
        state.PlayerHands["p2"] = new List<int> { 30 };

        Assert.True(await Play(room, "p1", 12));
        Assert.True(await Play(room, "p2", 30));

        Assert.Equal(30, state.TopCard);
        Assert.Equal(new[] { 12, 30 }, state.PlayedCards);
        Assert.Equal(GreatMindsMoment.Played, state.LastMoment);
        Assert.Equal("p2", state.LastMomentBy);
        Assert.Equal(2, state.Lives);
    }

    [Fact]
    public async Task PlayCard_TooEarly_DiscardsEveryLowerCard_CostsALife_AndRefocuses()
    {
        var (room, state) = await Started(3);
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 60, 90 };
        state.PlayerHands["p2"] = new List<int> { 10, 40, 70 };
        state.PlayerHands["p3"] = new List<int> { 55 };

        Assert.True(await Play(room, "p1", 60));

        Assert.Equal(2, state.Lives);
        Assert.Equal(GreatMindsPhase.Focus, state.Phase);
        Assert.Equal(GreatMindsMoment.Miss, state.LastMoment);
        Assert.Equal(new[] { 70 }, state.PlayerHands["p2"]);
        Assert.Empty(state.PlayerHands["p3"]);
        Assert.Equal(60, state.TopCard);
        var miss = Assert.IsType<GreatMindsMiss>(state.LastMiss);
        Assert.Equal("p1", miss.PlayedBy);
        Assert.Equal(new[] { 10, 40 }, miss.Discarded["p2"]);
        Assert.Equal(new[] { 55 }, miss.Discarded["p3"]);
        Assert.False(miss.Discarded.ContainsKey("p1"));

        await AllReady(room);
        Assert.Equal(GreatMindsPhase.Playing, state.Phase);
        Assert.Null(state.LastMiss);
    }

    [Fact]
    public async Task PlayCard_TooEarly_OnTheLastLife_EndsTheGame()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.Lives = 1;
        state.PlayerHands["p1"] = new List<int> { 80 };
        state.PlayerHands["p2"] = new List<int> { 5 };

        Assert.True(await Play(room, "p1", 80));

        Assert.Equal(GreatMindsPhase.GameOver, state.Phase);
        Assert.False(state.Won);
        Assert.Equal(0, state.Lives);
        Assert.Equal(GreatMindsMoment.Lost, state.LastMoment);
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        Assert.False(await Act(room, "READY", "p1"));
    }

    [Fact]
    public async Task PlayCard_TooEarly_ThatEmptiesEveryHand_StillClearsTheLevel()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 80 };
        state.PlayerHands["p2"] = new List<int> { 5 };

        await Play(room, "p1", 80);

        Assert.Equal(2, state.CurrentLevel);
        Assert.Equal(1, state.Lives);
        Assert.Equal(GreatMindsMoment.LevelCleared, state.LastMoment);
        Assert.NotNull(state.LastMiss);
    }

    [Fact]
    public async Task ClearingALevel_DealsTheNext_AndScoresTheTeam()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 20 };
        state.PlayerHands["p2"] = new List<int> { 40 };

        await Play(room, "p1", 20);
        await Play(room, "p2", 40);

        Assert.Equal(2, state.CurrentLevel);
        Assert.Equal(1, state.LevelsCleared);
        Assert.Equal(GreatMindsPhase.Focus, state.Phase);
        Assert.Equal(0, state.TopCard);
        Assert.Empty(state.PlayedCards);
        Assert.All(state.PlayerHands.Values, hand => Assert.Equal(2, hand.Count));
        Assert.All(state.PlayerHands.Values, hand => Assert.Equal(hand.OrderBy(c => c), hand));
        Assert.Null(state.RewardForLevel);
        Assert.Equal(1, room.RoundScores["p1"]);
        Assert.Equal(1, room.Players.Single(p => p.ConnectionId == "p2").Score);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(9)]
    public async Task ClearingARewardLevel_GivesALifeAndASync(int level)
    {
        var (room, state) = await Started();
        state.CurrentLevel = level;
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 1 };
        state.PlayerHands["p2"] = new List<int>();

        await Play(room, "p1", 1);

        Assert.Equal(3, state.Lives);
        Assert.Equal(2, state.SyncTokens);
        Assert.Equal(level, state.RewardForLevel);
        Assert.Equal(level + 1, state.CurrentLevel);
    }

    [Theory]
    [InlineData(2, 12)]
    [InlineData(3, 10)]
    [InlineData(4, 8)]
    public async Task ClearingTheConfiguredFinalLevel_WinsTheGame(int hands, int targetLevel)
    {
        var (room, state) = await Started(hands);
        Assert.Equal(targetLevel, state.TargetLevel);
        Assert.Equal(hands, state.Lives);
        Assert.Equal(1, state.SyncTokens);
        Assert.Equal(hands, state.PlayerHands.Count);
        state.CurrentLevel = targetLevel;
        await AllReady(room);
        foreach (var hand in state.PlayerHands.Values) hand.Clear();
        state.PlayerHands["p1"] = new List<int> { 99 };

        await Play(room, "p1", 99);

        Assert.Equal(GreatMindsPhase.GameOver, state.Phase);
        Assert.True(state.Won);
        Assert.Equal(targetLevel, state.LevelsCleared);
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        Assert.Equal(targetLevel, room.RoundScores["p2"]);
        Assert.Equal(GreatMindsMoment.Won, state.LastMoment);
    }

    [Fact]
    public async Task Sync_WaitsForEveryone_PausesPlay_ThenLaysEachLowestCardFaceUp()
    {
        var (room, state) = await Started(3);
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 15, 70 };
        state.PlayerHands["p2"] = new List<int> { 33 };
        state.PlayerHands["p3"] = new List<int> { 48, 52 };

        Assert.True(await Act(room, "PROPOSE_SYNC", "p2"));
        Assert.NotNull(state.SyncProposal);
        Assert.Equal(GreatMindsMoment.SyncProposed, state.LastMoment);
        Assert.False(await Play(room, "p1", 15));
        Assert.False(await Act(room, "PROPOSE_SYNC", "p1"));

        Assert.True(await Act(room, "AGREE_SYNC", "p1"));
        Assert.Equal(1, state.SyncTokens);
        Assert.True(await Act(room, "AGREE_SYNC", "p3"));

        Assert.Null(state.SyncProposal);
        Assert.Equal(0, state.SyncTokens);
        Assert.Equal(GreatMindsMoment.Synced, state.LastMoment);
        Assert.Equal(new Dictionary<string, int> { ["p1"] = 15, ["p2"] = 33, ["p3"] = 48 }, state.LastSync);
        Assert.Equal(new[] { 70 }, state.PlayerHands["p1"]);
        Assert.Empty(state.PlayerHands["p2"]);
        Assert.Equal(new[] { 52 }, state.PlayerHands["p3"]);
        Assert.Equal(3, state.Lives);
        Assert.True(await Play(room, "p3", 52));
    }

    [Fact]
    public async Task Sync_NeedsNoVoteFromSomeoneWithNoCards()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 15, 70 };
        state.PlayerHands["p2"] = new List<int>();

        await Act(room, "PROPOSE_SYNC", "p1");

        Assert.Null(state.SyncProposal);
        Assert.Equal(new[] { 70 }, state.PlayerHands["p1"]);
    }

    [Fact]
    public async Task Sync_ThatEmptiesEveryHand_ClearsTheLevel()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int> { 15 };
        state.PlayerHands["p2"] = new List<int> { 60 };

        await Act(room, "PROPOSE_SYNC", "p1");
        await Act(room, "AGREE_SYNC", "p2");

        Assert.Equal(2, state.CurrentLevel);
        Assert.Equal(GreatMindsMoment.LevelCleared, state.LastMoment);
    }

    [Fact]
    public async Task Sync_DeclinedByAnyone_IsCancelled_AndTheTokenKept()
    {
        var (room, state) = await Started();
        await AllReady(room);

        await Act(room, "PROPOSE_SYNC", "p1");
        Assert.True(await Act(room, "DECLINE_SYNC", "p2"));

        Assert.Null(state.SyncProposal);
        Assert.Equal(1, state.SyncTokens);
        Assert.Equal(GreatMindsMoment.SyncDeclined, state.LastMoment);
        Assert.False(await Act(room, "DECLINE_SYNC", "p2"));
    }

    [Fact]
    public async Task Sync_IsRefusedWithoutATokenOrWhileFocusing()
    {
        var (room, state) = await Started();

        Assert.False(await Act(room, "PROPOSE_SYNC", "p1"));
        await AllReady(room);
        state.SyncTokens = 0;
        Assert.False(await Act(room, "PROPOSE_SYNC", "p1"));
        Assert.False(await Act(room, "PROPOSE_SYNC", "tv"));
    }

    [Fact]
    public async Task LegacySyncTokenAction_ProposesASync()
    {
        var (room, state) = await Started();
        await AllReady(room);

        Assert.True(await Act(room, "SYNC_TOKEN", "p1"));

        Assert.Equal("p1", state.SyncProposal?.ProposedBy);
    }

    [Fact]
    public async Task AHandThatLeaves_TakesItsCards_AndCanFinishTheLevel()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.PlayerHands["p1"] = new List<int>();
        state.PlayerHands["p2"] = new List<int> { 44 };
        room.Players.RemoveAll(p => p.ConnectionId == "p2");

        Assert.True(await Act(room, "READY", "p1"));

        Assert.Equal(2, state.CurrentLevel);
        Assert.Equal(new[] { "p1" }, state.PlayerOrder);
    }

    [Fact]
    public async Task AHandThatJoinsMidLevel_SitsInFromTheNextDeal()
    {
        var (room, state) = await Started();
        await AllReady(room);
        room.Players.Add(new Player { ConnectionId = "p3", Name = "Late" });
        state.PlayerHands["p1"] = new List<int> { 10 };
        state.PlayerHands["p2"] = new List<int>();

        Assert.False(await Play(room, "p3", 1));
        await Play(room, "p1", 10);

        Assert.Contains("p3", state.PlayerOrder);
        Assert.Equal(2, state.PlayerHands["p3"].Count);
    }

    [Fact]
    public async Task APausedRoom_TakesNoActions()
    {
        var (room, state) = await Started();
        room.IsPaused = true;

        Assert.False(await Act(room, "READY", "p1"));
        Assert.Empty(state.ReadyIds);
    }

    [Fact]
    public async Task UnknownOrMalformedActions_AreIgnored()
    {
        var (room, _) = await Started();
        await AllReady(room);

        Assert.False(await Act(room, "PRESENCE_UPDATE", "p1", new { value = 0.5 }));
        Assert.False(await Act(room, "PLAY_CARD", "p1", new { cardValue = "high" }));
        Assert.False(await Act(room, "PLAY_CARD", "p1"));
    }

    [Fact]
    public async Task EndRound_LeavesTheGameRunning()
    {
        var (room, state) = await Started();

        await _service.EndRound(room);

        Assert.Equal(GameState.Playing, room.State);
        Assert.Equal(GreatMindsPhase.Focus, state.Phase);
    }

    [Fact]
    public async Task RebindPlayer_MovesHandsVotesAndMisses()
    {
        var (room, state) = await Started();
        await AllReady(room);
        state.SyncProposal = new GreatMindsSyncProposal { ProposedBy = "p1", Agreed = { "p1" } };
        state.LastMiss = new GreatMindsMiss { PlayedBy = "p1", Discarded = { ["p1"] = new List<int> { 3 } } };
        state.LastSync = new Dictionary<string, int> { ["p1"] = 4 };
        room.RoundScores["p1"] = 0;

        _service.RebindPlayer(room, "p1", "p1-new");

        Assert.Equal("p1-new", state.PlayerOrder[0]);
        Assert.True(state.PlayerHands.ContainsKey("p1-new"));
        Assert.Equal("Player 1", state.Names["p1-new"]);
        Assert.Equal("p1-new", state.SyncProposal!.ProposedBy);
        Assert.Contains("p1-new", state.SyncProposal.Agreed);
        Assert.Equal("p1-new", state.LastMiss!.PlayedBy);
        Assert.True(state.LastMiss.Discarded.ContainsKey("p1-new"));
        Assert.True(state.LastSync!.ContainsKey("p1-new"));
        Assert.True(room.RoundScores.ContainsKey("p1-new"));
    }

    [Fact]
    public void State_RoundTripsThroughTheRoomSerializer()
    {
        var state = new GreatMindsGameState
        {
            Phase = GreatMindsPhase.Playing,
            PlayerHands = { ["p1"] = new List<int> { 4, 9 } },
            SyncProposal = new GreatMindsSyncProposal { ProposedBy = "p1", Agreed = { "p1" } }
        };
        var json = JsonSerializer.SerializeToElement(state, RoomStateSerializer.GameOptions);

        var restored = Assert.IsType<GreatMindsGameState>(_service.DeserializeState(json));

        Assert.Equal(GreatMindsPhase.Playing, restored.Phase);
        Assert.Equal(new[] { 4, 9 }, restored.PlayerHands["p1"]);
        Assert.Equal("p1", restored.SyncProposal?.ProposedBy);
        Assert.Equal("Playing", json.GetProperty("phase").GetString());
    }
}
