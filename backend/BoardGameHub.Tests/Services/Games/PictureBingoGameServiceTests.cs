using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;

namespace BoardGameHub.Tests.Services.Games;

public class PictureBingoGameServiceTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    private readonly ManualClock _clock = new();
    private readonly PictureBingoGameService _service;

    public PictureBingoGameServiceTests()
    {
        _service = new PictureBingoGameService { Clock = _clock, Rng = new Random(42) };
    }

    private async Task<Room> Start(int players = 2)
    {
        var room = new Room { State = GameState.Playing, GameType = GameType.PictureBingo };
        room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}" });
        await _service.StartRound(room, room.Settings);
        return room;
    }

    private static PictureBingoState State(Room room) => (PictureBingoState)room.GameData!;

    private Task<bool> Act(Room room, string id, string action, object? payload = null) =>
        _service.HandleAction(room, new GameAction(action, payload == null ? null : JsonSerializer.SerializeToElement(payload)), id);

    private async Task<string> Call(Room room)
    {
        var state = State(room);
        _clock.Now = state.NextCallAt;
        Assert.True(await Act(room, "screen", "NEXT_CALL", new { callNumber = state.CallNumber }));
        return state.CurrentCall;
    }

    /// <summary>Calls a chosen picture directly, as if the server had drawn it.</summary>
    private static void CallPicture(PictureBingoState state, string picture)
    {
        state.Calls.Add(picture);
        state.CallNumber++;
        state.CurrentCall = picture;
    }

    [Fact]
    public async Task StartRound_DealsA4x4CardToEveryHand_AndManagesItsOwnRounds()
    {
        var room = await Start(3);
        var state = State(room);

        Assert.Equal(new[] { "p1", "p2", "p3" }, state.PlayerOrder);
        Assert.DoesNotContain("screen", state.Cards.Keys);
        foreach (var card in state.Cards.Values)
        {
            Assert.Equal(16, card.Pictures.Count);
            Assert.Equal(16, card.Pictures.Distinct().Count());
            Assert.All(card.Pictures, p => Assert.Contains(p, PictureBingoGameService.Pictures));
            Assert.All(card.Marked, m => Assert.False(m));
        }
        Assert.Equal("Calling", state.Phase);
        Assert.Equal("Line", state.Shape);
        Assert.Equal(3, state.TotalRounds);
        Assert.Equal(1, room.Settings.TotalRounds);
        Assert.Equal(0, room.Settings.TimerDurationSeconds);
        Assert.Equal(_clock.Now.UtcDateTime + PictureBingoGameService.FirstCallDelay, state.NextCallAt);
    }

    [Fact]
    public async Task NextCall_WaitsForTheServerClock_AndIgnoresDuplicates()
    {
        var room = await Start();
        var state = State(room);

        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = 0 }));
        _clock.Now = state.NextCallAt;
        Assert.True(await Act(room, "screen", "NEXT_CALL", new { callNumber = 0 }));
        Assert.Equal(1, state.CallNumber);
        Assert.Single(state.Calls);
        Assert.Equal(state.Calls[0], state.CurrentCall);
        Assert.Equal(_clock.Now.UtcDateTime, state.CalledAt);

        // A second device asking for the same call changes nothing.
        Assert.False(await Act(room, "p1", "NEXT_CALL", new { callNumber = 0 }));
        Assert.False(await Act(room, "p1", "NEXT_CALL", new { callNumber = 1 }));
        Assert.False(await Act(room, "p1", "NEXT_CALL"));
        Assert.Equal(1, state.CallNumber);
    }

    [Fact]
    public async Task NextCall_NeverRepeatsAPicture_AndPrefersOnesOnCards()
    {
        var room = await Start(1);
        var state = State(room);
        var onCard = state.Cards["p1"].Pictures.ToHashSet();

        for (var i = 0; i < 16; i++) await Call(room);

        Assert.Equal(16, state.Calls.Distinct().Count());
        Assert.All(state.Calls, p => Assert.Contains(p, onCard));
    }

    [Fact]
    public async Task NextCall_IsRefusedWhilePaused()
    {
        var room = await Start();
        _clock.Now = State(room).NextCallAt;
        room.IsPaused = true;
        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = 0 }));
    }

    [Fact]
    public async Task Mark_EarlyEarnsAStar_LateStillMarks()
    {
        var room = await Start(1);
        var state = State(room);
        var card = state.Cards["p1"];

        var first = await Call(room);
        var index = card.Pictures.IndexOf(first);
        Assert.True(index >= 0);
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(await Act(room, "p1", "MARK", new { index }));
        Assert.True(card.Marked[index]);
        Assert.Equal(1, card.Stars);
        Assert.Equal(1, card.Score);
        Assert.Equal(1, room.Players.Single(p => p.ConnectionId == "p1").Score);

        var second = await Call(room);
        var late = card.Pictures.IndexOf(second);
        _clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(await Act(room, "p1", "MARK", new { index = late }));
        Assert.True(card.Marked[late]);
        Assert.Equal(1, card.Stars);

        // Marking the same square twice is refused.
        Assert.False(await Act(room, "p1", "MARK", new { index = late }));
    }

    [Fact]
    public async Task Mark_OnAPictureNotYetCalled_LocksTheCardBriefly()
    {
        var room = await Start(1);
        var state = State(room);
        var card = state.Cards["p1"];
        await Call(room);
        var wrong = Enumerable.Range(0, 16).First(i => !state.Calls.Contains(card.Pictures[i]));
        var right = card.Pictures.IndexOf(state.CurrentCall);

        Assert.True(await Act(room, "p1", "MARK", new { index = wrong }));
        Assert.False(card.Marked[wrong]);
        Assert.True(card.OopsUntil > _clock.Now.UtcDateTime);
        Assert.False(await Act(room, "p1", "MARK", new { index = right }));

        _clock.Advance(PictureBingoGameService.OopsLock);
        Assert.True(await Act(room, "p1", "MARK", new { index = right }));
        Assert.True(card.Marked[right]);
    }

    [Fact]
    public async Task Mark_RejectsScreensBadIndexesAndUnknownPlayers()
    {
        var room = await Start();
        await Call(room);
        Assert.False(await Act(room, "screen", "MARK", new { index = 0 }));
        Assert.False(await Act(room, "p1", "MARK", new { index = 16 }));
        Assert.False(await Act(room, "p1", "MARK", new { index = -1 }));
        Assert.False(await Act(room, "p1", "MARK", new { square = 1 }));
        Assert.False(await Act(room, "ghost", "MARK", new { index = 0 }));
        Assert.False(await Act(room, "p1", "DANCE"));
    }

    [Theory]
    [InlineData("Line", new[] { 0, 1, 2, 3 }, true)]
    [InlineData("Line", new[] { 1, 5, 9, 13 }, true)]
    [InlineData("Line", new[] { 0, 5, 10, 15 }, true)]
    [InlineData("Line", new[] { 3, 6, 9, 12 }, true)]
    [InlineData("Line", new[] { 0, 1, 2, 4 }, false)]
    [InlineData("Corners", new[] { 0, 3, 12, 15 }, true)]
    [InlineData("Corners", new[] { 0, 3, 12, 14 }, false)]
    [InlineData("BigX", new[] { 0, 5, 10, 15, 3, 6, 9, 12 }, true)]
    [InlineData("BigX", new[] { 0, 5, 10, 15 }, false)]
    [InlineData("Nope", new[] { 0, 1, 2, 3 }, false)]
    public void IsComplete_KnowsEachShape(string shape, int[] marked, bool expected)
    {
        var squares = Enumerable.Range(0, 16).Select(i => marked.Contains(i)).ToList();
        Assert.Equal(expected, PictureBingoGameService.IsComplete(squares, shape));
        Assert.False(PictureBingoGameService.IsComplete(new List<bool> { true }, shape));
    }

    [Fact]
    public async Task Bingo_EndsTheRound_LetsATieOnTheSameCallIn_ThenDealsTheNextShape()
    {
        var room = await Start(3);
        var state = State(room);
        var p1 = state.Cards["p1"];
        var p2 = state.Cards["p2"];

        // p1 and p2 both have their top row nearly done; the last picture is on both rows.
        for (var i = 0; i < 3; i++) { p1.Marked[i] = true; p2.Marked[i] = true; }
        p2.Pictures[3] = p1.Pictures[3];
        var last = p1.Pictures[3];
        CallPicture(state, last);
        state.CalledAt = _clock.Now.UtcDateTime;

        Assert.True(await Act(room, "p1", "MARK", new { index = 3 }));
        Assert.Equal("RoundOver", state.Phase);
        Assert.Equal(new[] { "p1" }, state.RoundWinnerIds);
        Assert.Equal(1, p1.Bingos);
        Assert.Equal(PictureBingoGameService.BingoPoints + 1, p1.Score);
        Assert.Contains("Player 1", state.LastEvent);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await Act(room, "p2", "MARK", new { index = 3 }));
        Assert.Equal(new[] { "p1", "p2" }, state.RoundWinnerIds);
        Assert.Contains("Player 1 and Player 2", state.LastEvent);
        // A winner cannot keep marking, and the grace ends.
        Assert.False(await Act(room, "p1", "MARK", new { index = 4 }));
        _clock.Advance(PictureBingoGameService.TieGrace);
        Assert.False(await Act(room, "p3", "MARK", new { index = state.Cards["p3"].Pictures.IndexOf(last) }));

        // No new calls during the break; the next round waits for the break to end.
        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = state.CallNumber }));
        Assert.False(await Act(room, "screen", "NEXT_ROUND", new { round = 1 }));
        _clock.Now = state.NextRoundAt;
        Assert.False(await Act(room, "screen", "NEXT_ROUND", new { round = 2 }));
        Assert.True(await Act(room, "screen", "NEXT_ROUND", new { round = 1 }));

        Assert.Equal("Calling", state.Phase);
        Assert.Equal(2, state.Round);
        Assert.Equal("Corners", state.Shape);
        Assert.Empty(state.Calls);
        Assert.Equal(0, state.CallNumber);
        Assert.Empty(state.RoundWinnerIds);
        Assert.All(state.Cards.Values, c => Assert.All(c.Marked, m => Assert.False(m)));
        Assert.Equal(PictureBingoGameService.BingoPoints + 1, p1.Score);
    }

    [Fact]
    public async Task FinalRound_EndsTheGameWithTheHighestScore()
    {
        var room = await Start();
        var state = State(room);
        state.Round = 3;
        state.Shape = "BigX";
        var p2 = state.Cards["p2"];
        p2.Bingos = 1;
        p2.Score = 5;
        foreach (var i in new[] { 0, 5, 10, 15, 3, 6, 9 }) p2.Marked[i] = true;
        CallPicture(state, p2.Pictures[12]);
        state.CalledAt = _clock.Now.UtcDateTime - TimeSpan.FromSeconds(10);

        Assert.True(await Act(room, "p2", "MARK", new { index = 12 }));
        Assert.Equal("RoundOver", state.Phase);
        _clock.Now = state.NextRoundAt;
        Assert.True(await Act(room, "screen", "NEXT_ROUND", new { round = 3 }));

        Assert.Equal("GameOver", state.Phase);
        Assert.Equal(new[] { "p2" }, state.WinnerIds);
        Assert.Equal(10, p2.Score);
        Assert.Equal(GameState.Finished, room.State);
        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = state.CallNumber }));
        Assert.True(RoomLifecyclePolicy.GetState(room) is (GameState.Finished, ResultPhase.GameOver));
    }

    [Fact]
    public async Task GoldenCall_GivesAWildMarkForAnySquare()
    {
        var room = await Start();
        var state = State(room);
        var card = state.Cards["p1"];
        CallPicture(state, card.Pictures[5]);
        state.CurrentCallGolden = true;
        state.CalledAt = _clock.Now.UtcDateTime;

        Assert.True(await Act(room, "p1", "MARK", new { index = 5 }));
        Assert.Equal(1, card.WildMarks);

        var uncalled = Enumerable.Range(0, 16).First(i => !card.Marked[i] && !state.Calls.Contains(card.Pictures[i]));
        Assert.True(await Act(room, "p1", "MARK", new { index = uncalled }));
        Assert.True(card.Marked[uncalled]);
        Assert.Equal(0, card.WildMarks);
        Assert.Equal(default, card.OopsUntil);
    }

    [Fact]
    public async Task GoldenCalls_AreRareAndNeverClose()
    {
        var room = await Start(4);
        var state = State(room);
        var golden = new List<int>();
        for (var i = 0; i < 24; i++)
        {
            await Call(room);
            if (state.CurrentCallGolden) golden.Add(state.CallNumber);
        }
        Assert.All(golden, n => Assert.True(n >= 4));
        Assert.All(golden.Zip(golden.Skip(1)), pair => Assert.True(pair.Second - pair.First > 3));
    }

    [Fact]
    public async Task NextCall_EndsTheRoundWhenEveryPictureIsCalled()
    {
        var room = await Start(1);
        var state = State(room);
        state.Calls = PictureBingoGameService.Pictures.ToList();
        state.CallNumber = state.Calls.Count;
        _clock.Now = state.NextCallAt;

        Assert.True(await Act(room, "screen", "NEXT_CALL", new { callNumber = state.CallNumber }));
        Assert.Equal("RoundOver", state.Phase);
        Assert.Empty(state.RoundWinnerIds);
    }

    [Fact]
    public async Task SetBuddy_NamesTheLittleOneOnTheCard()
    {
        var room = await Start();
        var card = State(room).Cards["p1"];

        Assert.True(await Act(room, "p1", "SET_BUDDY", new { name = "  Mia   Rose  " }));
        Assert.Equal("Mia Rose", card.BuddyName);
        Assert.Equal("Mia Rose and Player 1", PictureBingoGameService.DisplayName(card));
        Assert.False(await Act(room, "p1", "SET_BUDDY", new { name = "Mia Rose" }));
        Assert.True(await Act(room, "p1", "SET_BUDDY", new { name = new string('x', 40) }));
        Assert.Equal(PictureBingoGameService.MaxBuddyNameLength, card.BuddyName.Length);
        Assert.True(await Act(room, "p1", "SET_BUDDY", new { name = "" }));
        Assert.Equal("Player 1", PictureBingoGameService.DisplayName(card));
        Assert.False(await Act(room, "p1", "SET_BUDDY", new { name = 7 }));
        Assert.False(await Act(room, "screen", "SET_BUDDY", new { name = "Tv" }));
    }

    [Fact]
    public async Task Join_DealsALateArrivalACard_Once()
    {
        var room = await Start();
        room.Players.Add(new Player { ConnectionId = "late", Name = "Grandpa" });

        Assert.True(await Act(room, "late", "JOIN"));
        Assert.Equal("Grandpa", State(room).Cards["late"].PlayerName);
        Assert.Contains("late", State(room).PlayerOrder);
        Assert.False(await Act(room, "late", "JOIN"));
        Assert.False(await Act(room, "screen", "JOIN"));
    }

    [Fact]
    public async Task RebindPlayer_MovesTheCardToTheNewConnection()
    {
        var room = await Start();
        var state = State(room);
        state.RoundWinnerIds.Add("p1");
        room.RoundScores["p1"] = 6;

        _service.RebindPlayer(room, "p1", "p1-new");

        Assert.False(state.Cards.ContainsKey("p1"));
        Assert.True(state.Cards.ContainsKey("p1-new"));
        Assert.Equal(new[] { "p1-new", "p2" }, state.PlayerOrder);
        Assert.Equal(new[] { "p1-new" }, state.RoundWinnerIds);
        Assert.Equal(6, room.RoundScores["p1-new"]);
        _service.RebindPlayer(room, "nobody", "x");
    }

    [Fact]
    public async Task State_SurvivesJsonRoundTrip()
    {
        var room = await Start();
        await Call(room);
        var json = JsonSerializer.SerializeToElement(room.GameData, RoomStateSerializer.GameOptions);
        room.GameData = json;

        await _service.EndRound(room);
        var restored = (PictureBingoState)room.GameData!;
        Assert.Equal(1, restored.CallNumber);
        Assert.Equal(16, restored.Cards["p1"].Pictures.Count);
        Assert.Equal(0, room.RoundScores["p1"]);
    }

    [Fact]
    public async Task Actions_AreRefusedOnceTheRoomIsNotPlaying()
    {
        var room = await Start();
        room.State = GameState.Lobby;
        _clock.Now = State(room).NextCallAt;
        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = 0 }));
        room.State = GameState.Playing;
        room.GameData = null;
        Assert.False(await Act(room, "screen", "NEXT_CALL", new { callNumber = 0 }));
    }
}
