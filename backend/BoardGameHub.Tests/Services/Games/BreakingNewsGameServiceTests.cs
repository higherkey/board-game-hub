using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class BreakingNewsGameServiceTests
{
    private DateTime _now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private readonly BreakingNewsGameService _service;

    private static readonly NewsScript[] Scripts =
    {
        new("Test Weather", "🌦️",
            new[] { "I'm {anchor}, and it's {0} today.", "Watch out for {1} and {2}.", "Stay {0}!" },
            new[] { new NewsBlank("A describing word", "soggy"), new NewsBlank("An animal", "llamas"), new NewsBlank("A food", "soup") }),
        new("Test Sports", "🏟️",
            new[] { "{anchor} with sports: the {0} won.", "Final score {1}." },
            new[] { new NewsBlank("An animal", "Penguins"), new NewsBlank("A number", "47") })
    };

    public BreakingNewsGameServiceTests()
    {
        _service = new BreakingNewsGameService(new Mock<ILogger<BreakingNewsGameService>>().Object, () => _now, new Random(3), Scripts);
    }

    private async Task<Room> Start(int players = 3, int stories = 3, int writingSeconds = 60)
    {
        var room = new Room { Code = "NEWS1", State = GameState.Playing, GameType = GameType.BreakingNews };
        room.Settings.TotalRounds = stories;
        room.Settings.TimerDurationSeconds = writingSeconds;
        room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", Score = 9, IsHost = i == 1 });
        await _service.StartRound(room, room.Settings);
        // RoomService starts the writing clock from the settings right after StartRound.
        room.RoundEndTime = writingSeconds > 0 ? _now.AddSeconds(writingSeconds) : null;
        return room;
    }

    private static BreakingNewsState State(Room room) => (BreakingNewsState)room.GameData!;

    private Task<bool> Act(Room room, string type, string id, object? payload = null) =>
        _service.HandleAction(room, new GameAction(type, JsonSerializer.SerializeToElement(payload ?? new { })), id);

    private static string Writer(BreakingNewsState state, int index = 0) => state.Writers[index];

    /** Every writer presses Done, which puts the story on air. */
    private async Task<Room> OnAir(int players = 3, int stories = 3)
    {
        var room = await Start(players, stories);
        var state = State(room);
        foreach (var writer in state.Writers) await Act(room, "DONE", writer);
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
        return room;
    }

    private async Task<Room> Voting(int players = 3, int stories = 3)
    {
        var room = await OnAir(players, stories);
        var state = State(room);
        while (state.Phase == BreakingNewsPhase.Broadcast) Assert.True(await Act(room, "NEXT_LINE", state.AnchorConnectionId));
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        return room;
    }

    [Fact]
    public async Task StartRound_SeatsHandsOnly_AndDealsEveryBlankToAWriter()
    {
        var room = await Start(players: 4, stories: 2, writingSeconds: 45);
        var state = State(room);

        Assert.Equal(new[] { "p1", "p2", "p3", "p4" }, state.PlayerOrder);
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);
        Assert.Equal(2, state.TotalStories);
        Assert.Equal(1, state.StoryNumber);
        Assert.Equal(45, state.WritingSeconds);
        Assert.Equal("p1", state.AnchorConnectionId);
        Assert.Equal(new[] { "p2", "p3", "p4" }, state.Writers);
        Assert.NotEmpty(state.Slots);
        Assert.All(state.Slots, slot => Assert.Contains(slot.OwnerId, state.Writers));
        Assert.All(state.Slots, slot => Assert.Equal(string.Empty, slot.CurrentValue));
        Assert.All(room.Players.Where(p => !p.IsScreen), p => Assert.Equal(0, p.Score));
        // The host's timer is kept for every story, not cleared.
        Assert.Equal(45, room.Settings.TimerDurationSeconds);
    }

    [Fact]
    public async Task SubmitSlot_OnlyItsWriterCanFillIt_TrimmedAndCapped()
    {
        var room = await Start();
        var state = State(room);
        var slot = state.Slots[0];
        var other = state.Writers.First(w => w != slot.OwnerId);

        Assert.False(await Act(room, "SUBMIT_SLOT", other, new { slotId = slot.Id, value = "nope" }));
        Assert.False(await Act(room, "SUBMIT_SLOT", state.AnchorConnectionId, new { slotId = slot.Id, value = "nope" }));
        Assert.False(await Act(room, "SUBMIT_SLOT", slot.OwnerId, new { slotId = 99, value = "nope" }));

        Assert.True(await Act(room, "SUBMIT_SLOT", slot.OwnerId, new { slotId = slot.Id, value = "  very   wobbly  " }));
        Assert.Equal("very wobbly", slot.CurrentValue);
        Assert.False(await Act(room, "SUBMIT_SLOT", slot.OwnerId, new { slotId = slot.Id, value = "very wobbly" }));

        Assert.True(await Act(room, "SUBMIT_SLOT", slot.OwnerId, new { slotId = slot.Id, value = new string('x', 90) }));
        Assert.Equal(BreakingNewsGameService.MaxWordLength, slot.CurrentValue.Length);
    }

    [Fact]
    public async Task Bulletins_AreForWritersOnly_AndBlankRemovesOne()
    {
        var room = await Start();
        var state = State(room);
        var writer = Writer(state);

        Assert.False(await Act(room, "SUBMIT_BULLETIN", state.AnchorConnectionId, new { text = "Anchor news" }));
        Assert.True(await Act(room, "SUBMIT_BULLETIN", writer, new { text = "A moose is on the roof" }));
        Assert.Equal("A moose is on the roof", state.Bulletins[writer]);
        Assert.True(await Act(room, "SUBMIT_BULLETIN", writer, new { text = "  " }));
        Assert.False(state.Bulletins.ContainsKey(writer));
    }

    [Fact]
    public async Task WhenEveryWriterIsDone_TheStoryGoesLive_WithSpareWordsForEmptyBlanks()
    {
        var room = await Start();
        var state = State(room);
        var filled = state.Slots[1];
        await Act(room, "SUBMIT_SLOT", filled.OwnerId, new { slotId = filled.Id, value = "giraffes" });

        Assert.True(await Act(room, "DONE", Writer(state, 0)));
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);
        // Changing your mind is allowed until everyone is done.
        Assert.True(await Act(room, "DONE", Writer(state, 0), new { done = false }));
        Assert.Empty(state.DoneWriters);
        await Act(room, "DONE", Writer(state, 0));
        Assert.True(await Act(room, "DONE", Writer(state, 1)));

        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
        Assert.Null(room.RoundEndTime);
        Assert.Equal(0, state.CurrentLine);
        Assert.Equal(Scripts[state.ScriptIndex].Lines.Length, state.Broadcast.Count);

        var everything = string.Join(" ", state.Broadcast.SelectMany(l => l.Segments).Select(s => s.Text));
        Assert.Contains("Player 1", everything);
        Assert.Contains("giraffes", everything);
        Assert.DoesNotContain("{", everything);

        var giraffes = state.Broadcast.SelectMany(l => l.Segments).First(s => s.Text == "giraffes");
        Assert.True(giraffes.IsBlank);
        Assert.Equal(filled.OwnerId, giraffes.AuthorId);
        // A spare word belongs to nobody, so nobody gets credit for it.
        var spare = state.Slots.First(s => s.Id != filled.Id);
        Assert.True(spare.IsFallback);
        Assert.Equal(Scripts[state.ScriptIndex].Blanks[spare.Id].Fallback, spare.CurrentValue);
        Assert.All(state.Broadcast.SelectMany(l => l.Segments).Where(s => s.Text == spare.CurrentValue), s => Assert.Equal(string.Empty, s.AuthorId));
    }

    [Fact]
    public async Task WritingClock_ClosesOnTheFirstTickAfterTheBuzzer_ButNotWhilePaused()
    {
        var room = await Start(writingSeconds: 30);
        var state = State(room);

        _now = _now.AddSeconds(29);
        Assert.False(await Act(room, "TICK", "screen"));
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);

        _now = _now.AddSeconds(2);
        room.IsPaused = true;
        Assert.False(await Act(room, "TICK", "screen"));
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);

        room.IsPaused = false;
        Assert.True(await Act(room, "TICK", "p2"));
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
    }

    [Fact]
    public async Task NoTimer_WritingWaitsForDoneOrForTheAnchorToGoLive()
    {
        var room = await Start(writingSeconds: 0);
        var state = State(room);
        Assert.Null(room.RoundEndTime);

        _now = _now.AddHours(1);
        Assert.False(await Act(room, "TICK", "screen"));
        Assert.False(await Act(room, "GO_LIVE", Writer(state)));
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);

        Assert.True(await Act(room, "GO_LIVE", state.AnchorConnectionId));
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
    }

    [Fact]
    public async Task EndRound_ClosesWriting_ThenCountsVotes_ButNeverEndsTheGameItself()
    {
        var room = await Start(stories: 3);
        var state = State(room);

        await _service.EndRound(room);
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
        Assert.Equal(GameState.Playing, room.State);

        await _service.EndRound(room);
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);

        while (state.Phase == BreakingNewsPhase.Broadcast) await Act(room, "NEXT_LINE", state.AnchorConnectionId);
        await Act(room, "VOTE", state.AnchorConnectionId, new { writerId = Writer(state) });
        await _service.EndRound(room);
        Assert.Equal(BreakingNewsPhase.Results, state.Phase);
        Assert.Equal(GameState.Playing, room.State);
        Assert.Equal(BreakingNewsGameService.PointsPerVote, state.Points[Writer(state)]);
    }

    [Fact]
    public async Task Broadcast_TheAnchorOrHostReadsLineByLine_ThenVotingOpens()
    {
        var room = await OnAir();
        var state = State(room);
        var lines = state.Broadcast.Count;
        var notHost = state.Writers.First(w => w != "p1");

        Assert.False(await Act(room, "NEXT_LINE", notHost));
        Assert.True(await Act(room, "NEXT_LINE", state.AnchorConnectionId));
        Assert.Equal(1, state.CurrentLine);
        // The host and the Table can step in if the anchor drops out.
        Assert.True(await Act(room, "NEXT_LINE", "screen"));
        Assert.Equal(2, state.CurrentLine);
        Assert.Equal(lines - 1, state.CurrentLine);

        Assert.True(await Act(room, "NEXT_LINE", state.AnchorConnectionId));
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        Assert.False(await Act(room, "NEXT_LINE", state.AnchorConnectionId));
    }

    [Fact]
    public async Task Interrupt_DropsTheBulletinInAfterTheCurrentLine_OncePerWriter_InTheOrderTheyCame()
    {
        var room = await Start(players: 4);
        var state = State(room);
        var first = Writer(state, 0);
        var second = Writer(state, 1);
        var silent = Writer(state, 2);
        await Act(room, "SUBMIT_BULLETIN", first, new { text = "A moose is loose" });
        await Act(room, "SUBMIT_BULLETIN", second, new { text = "Cheese prices soar" });
        await Act(room, "GO_LIVE", "p1");
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);

        Assert.False(await Act(room, "INTERRUPT", silent));
        Assert.True(await Act(room, "INTERRUPT", first));
        Assert.False(await Act(room, "INTERRUPT", first));
        Assert.True(await Act(room, "INTERRUPT", second));

        Assert.Equal(first, state.Broadcast[1].BulletinBy);
        Assert.Equal("A moose is loose", state.Broadcast[1].Segments.Single().Text);
        Assert.Equal(second, state.Broadcast[2].BulletinBy);
        Assert.Equal(Scripts[state.ScriptIndex].Lines.Length + 2, state.Broadcast.Count);
        Assert.Equal(new[] { first, second }, state.BulletinsPlayed);
    }

    [Fact]
    public async Task Voting_NobodyVotesForThemselvesOrTheAnchor_AndTheLastVoteCountsIt()
    {
        var room = await Voting();
        var state = State(room);
        var anchor = state.AnchorConnectionId;
        var a = Writer(state, 0);
        var b = Writer(state, 1);

        Assert.False(await Act(room, "VOTE", a, new { writerId = a }));
        Assert.False(await Act(room, "VOTE", a, new { writerId = anchor }));
        Assert.False(await Act(room, "VOTE", "screen", new { writerId = a }));

        Assert.True(await Act(room, "VOTE", anchor, new { writerId = a }));
        Assert.True(await Act(room, "VOTE", a, new { writerId = b, straightFace = true }));
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        Assert.True(await Act(room, "VOTE", b, new { writerId = a, straightFace = false }));

        Assert.Equal(BreakingNewsPhase.Results, state.Phase);
        Assert.Equal(2 * BreakingNewsGameService.PointsPerVote, state.StoryPoints[a]);
        Assert.Equal(BreakingNewsGameService.PointsPerVote, state.StoryPoints[b]);
        Assert.Equal(BreakingNewsGameService.PointsPerStraightFace, state.StoryPoints[anchor]);
        Assert.Equal(200, room.Players.Single(p => p.ConnectionId == a).Score);
        Assert.Equal(200, room.RoundScores[a]);
    }

    [Fact]
    public async Task AnAnchorsStraightFaceVoteDoesNotCount()
    {
        var room = await Voting();
        var state = State(room);
        await Act(room, "VOTE", state.AnchorConnectionId, new { writerId = Writer(state), straightFace = true });
        Assert.False(state.StraightFace.ContainsKey(state.AnchorConnectionId));
    }

    [Fact]
    public async Task NextStory_PassesTheDeskOn_WithANewScriptAndAFreshClock()
    {
        var room = await Voting();
        var state = State(room);
        var firstScript = state.ScriptIndex;
        Assert.True(await Act(room, "CLOSE_VOTING", "p1"));
        Assert.Equal(BreakingNewsPhase.Results, state.Phase);

        var notHost = state.Writers.First(w => w != "p1");
        Assert.False(await Act(room, "NEXT_STORY", notHost));
        _now = _now.AddMinutes(2);
        Assert.True(await Act(room, "NEXT_STORY", "p1"));

        Assert.Equal(2, state.StoryNumber);
        Assert.Equal(BreakingNewsPhase.Writing, state.Phase);
        Assert.Equal("p2", state.AnchorConnectionId);
        Assert.Equal(new[] { "p1", "p3" }, state.Writers);
        Assert.NotEqual(firstScript, state.ScriptIndex);
        Assert.Empty(state.Broadcast);
        Assert.Empty(state.Votes);
        Assert.Equal(_now.AddSeconds(60), room.RoundEndTime);
    }

    [Fact]
    public async Task TheLastStoryEndsTheGame_AndTheMostPointsWin()
    {
        var room = await Voting(stories: 1);
        var state = State(room);
        var a = Writer(state, 0);
        var b = Writer(state, 1);
        await Act(room, "VOTE", state.AnchorConnectionId, new { writerId = a });
        await Act(room, "VOTE", a, new { writerId = b });
        await Act(room, "VOTE", b, new { writerId = a });

        Assert.Equal(BreakingNewsPhase.GameOver, state.Phase);
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        Assert.Equal(new[] { a }, state.WinnerIds);
        Assert.False(await Act(room, "NEXT_STORY", "p1"));
    }

    [Fact]
    public async Task ADroppedWriterDoesNotHoldUpTheNewsroom_AndAJoinerWritesFromTheNextStory()
    {
        var room = await Start(players: 3);
        var state = State(room);
        var stays = Writer(state, 0);
        var dropped = Writer(state, 1);
        room.Players.Single(p => p.ConnectionId == dropped).IsConnected = false;

        Assert.True(await Act(room, "DONE", stays));
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);

        room.Players.Add(new Player { ConnectionId = "p4", Name = "Late Larry" });
        Assert.True(await Act(room, "TICK", "screen"));
        Assert.Contains("p4", state.PlayerOrder);
        Assert.Equal("Late Larry", state.Names["p4"]);
        Assert.DoesNotContain("p4", state.Writers);

        while (state.Phase == BreakingNewsPhase.Broadcast) await Act(room, "NEXT_LINE", "p1");
        // The dropped writer can't vote, so the ones who are here settle it.
        await Act(room, "VOTE", "p1", new { writerId = stays });
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        await Act(room, "VOTE", "p4", new { writerId = stays });
        await Act(room, "VOTE", stays, new { writerId = dropped });
        Assert.Equal(BreakingNewsPhase.Results, state.Phase);

        await Act(room, "NEXT_STORY", "p1");
        // The desk skips whoever dropped out, and the joiner is in this story.
        Assert.NotEqual(dropped, state.AnchorConnectionId);
        Assert.Contains("p4", state.Writers.Append(state.AnchorConnectionId));
    }

    [Fact]
    public async Task RebindPlayer_FollowsAReconnectedWriterEverywhere()
    {
        var room = await Start();
        var state = State(room);
        var writer = Writer(state, 0);
        var slot = state.Slots.First(s => s.OwnerId == writer);
        await Act(room, "SUBMIT_SLOT", writer, new { slotId = slot.Id, value = "zebras" });
        await Act(room, "SUBMIT_BULLETIN", writer, new { text = "Big news" });
        await Act(room, "GO_LIVE", "p1");
        await Act(room, "INTERRUPT", writer);

        _service.RebindPlayer(room, writer, "fresh");

        Assert.Contains("fresh", state.PlayerOrder);
        Assert.Contains("fresh", state.Writers);
        Assert.Equal("fresh", slot.OwnerId);
        Assert.True(state.Bulletins.ContainsKey("fresh"));
        Assert.Contains("fresh", state.BulletinsPlayed);
        Assert.Contains(state.Broadcast, line => line.BulletinBy == "fresh");
        Assert.Contains(state.Broadcast.SelectMany(l => l.Segments), s => s.AuthorId == "fresh");
        Assert.DoesNotContain(state.Broadcast.SelectMany(l => l.Segments), s => s.AuthorId == writer);
        Assert.True(state.Points.ContainsKey("fresh"));
    }

    [Fact]
    public async Task State_SurvivesARoundTripThroughJson()
    {
        var room = await OnAir();
        var json = JsonSerializer.SerializeToElement(room.GameData, RoomStateSerializer.GameOptions);
        var restored = (BreakingNewsState)_service.DeserializeState(json);

        Assert.Equal(BreakingNewsPhase.Broadcast, restored.Phase);
        Assert.Equal(State(room).Broadcast.Count, restored.Broadcast.Count);
        Assert.Equal(State(room).Writers, restored.Writers);
        Assert.Equal(State(room).Slots.Select(s => s.OwnerId), restored.Slots.Select(s => s.OwnerId));
    }

    [Fact]
    public async Task NothingHappensOnceTheGameIsOverOrOutsidePlay()
    {
        var room = await Start();
        room.State = GameState.Finished;
        Assert.False(await Act(room, "GO_LIVE", "p1"));
        Assert.False(await _service.HandleAction(new Room(), new GameAction("TICK", null), "p1"));
    }

    [Fact]
    public void EveryScript_UsesEachOfItsBlanks_AndOnlyBlanksItHas()
    {
        Assert.True(BreakingNewsScripts.All.Count >= 10);
        foreach (var script in BreakingNewsScripts.All)
        {
            var text = string.Join(" ", script.Lines);
            for (var i = 0; i < script.Blanks.Length; i++) Assert.Contains("{" + i + "}", text);
            Assert.DoesNotContain("{" + script.Blanks.Length + "}", text);
            Assert.Contains("{anchor}", text);
            Assert.All(script.Blanks, b => Assert.False(string.IsNullOrWhiteSpace(b.Fallback)));
        }
    }
}
