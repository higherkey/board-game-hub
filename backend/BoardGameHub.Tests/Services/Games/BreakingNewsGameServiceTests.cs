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
        new("Test Weather", "bi-cloud-sun",
            new[] { "I'm {anchor}, and it's {0} today.", "Watch out for {1} and {2}.", "Stay {0}!" },
            new[] { new NewsBlank("A describing word", "soggy"), new NewsBlank("An animal", "llamas"), new NewsBlank("A food", "soup") }, "🌦️"),
        new("Test Sports", "bi-trophy",
            new[] { "{anchor} with sports: the {0} won.", "Final score {1}." },
            new[] { new NewsBlank("An animal", "Penguins"), new NewsBlank("A number", "47") }, "🏟️")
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
        await RollToEnd(room);
        Assert.Equal(BreakingNewsPhase.Voting, State(room).Phase);
        return room;
    }

    /** Lets the teleprompter run past its last line; the next tick opens the vote. */
    private async Task RollToEnd(Room room)
    {
        if (room.RoundEndTime is { } ends) _now = ends.AddMilliseconds(1);
        await Act(room, "TICK", "screen");
    }

    /** Moves the clock to the middle of the given line of the broadcast and ticks. */
    private async Task RollTo(Room room, int line)
    {
        var state = State(room);
        var start = room.RoundEndTime!.Value.AddMilliseconds(-BreakingNewsGameService.TotalMs(state));
        var offset = state.Broadcast.Take(line).Sum(l => BreakingNewsGameService.LineMs(state, l));
        _now = start.AddMilliseconds(offset + 100);
        await Act(room, "TICK", "screen");
        Assert.Equal(line, state.CurrentLine);
    }

    /** Puts the story on air with one writer's words in the first line, so laughs have someone to score. */
    private async Task<(Room room, string author, string other)> OnAirWithWordsInLineOne(int players = 4)
    {
        var room = await Start(players);
        var state = State(room);
        // Both test scripts put blank 0 in their first line.
        var author = state.Slots.Single(slot => slot.Id == 0).OwnerId;
        await Act(room, "SUBMIT_SLOT", author, new { slotId = 0, value = "sparkly" });
        await Act(room, "GO_LIVE", "p1");
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);
        return (room, author, state.Writers.First(w => w != author));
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
        Assert.Equal(Scripts[state.ScriptIndex].LegacyIcon, state.ScriptIcon);
        Assert.Equal(Scripts[state.ScriptIndex].Icon, state.ScriptIconClass);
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
        // The room clock now times the broadcast: the countdown plus every line.
        Assert.Equal(_now.AddMilliseconds(BreakingNewsGameService.LeadInMs + BreakingNewsGameService.TotalMs(state)), room.RoundEndTime);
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

        // Ending the round on air (or the broadcast clock running out) closes the broadcast and opens the vote.
        await _service.EndRound(room);
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        Assert.Null(room.RoundEndTime);
        await Act(room, "VOTE", state.AnchorConnectionId, new { writerId = Writer(state) });
        await _service.EndRound(room);
        Assert.Equal(BreakingNewsPhase.Results, state.Phase);
        Assert.Equal(GameState.Playing, room.State);
        Assert.Equal(BreakingNewsGameService.PointsPerVote, state.Points[Writer(state)]);
    }

    [Fact]
    public async Task Broadcast_TheTeleprompterScrollsByItself_ThenVotingOpens()
    {
        var room = await OnAir();
        var state = State(room);
        var start = _now;

        // A short countdown, then the script rolls: the room clock ends when the last line does.
        Assert.Equal(start.AddMilliseconds(BreakingNewsGameService.LeadInMs + BreakingNewsGameService.TotalMs(state)), room.RoundEndTime);
        Assert.Equal(0, state.CurrentLine);
        Assert.False(await Act(room, "NEXT_LINE", state.AnchorConnectionId));

        await RollTo(room, 1);
        await RollTo(room, state.Broadcast.Count - 1);
        Assert.Equal(BreakingNewsPhase.Broadcast, state.Phase);

        await RollToEnd(room);
        Assert.Equal(BreakingNewsPhase.Voting, state.Phase);
        Assert.Null(room.RoundEndTime);
    }

    [Fact]
    public async Task Broadcast_StandsStillWhilePaused()
    {
        var room = await OnAir();
        var state = State(room);
        await RollTo(room, 1);

        // The room's pause keeps what was left; the teleprompter stays on the same line however long the break.
        room.IsPaused = true;
        room.TimeRemainingWhenPaused = room.RoundEndTime!.Value - _now;
        _now = _now.AddMinutes(10);
        Assert.Equal(1, _service.LineAt(room, state));
    }

    [Fact]
    public async Task Broadcast_SplitsTheScriptIntoWords_KeepingPunctuationAttached()
    {
        var room = await OnAir();
        var state = State(room);
        var words = string.Concat(state.Broadcast[0].Segments.Select(s => (s.SpaceBefore ? " " : "") + s.Text));
        var script = Scripts[state.ScriptIndex];
        Assert.Equal(script.Lines[0].Replace("{anchor}", state.Names[state.AnchorConnectionId]).Replace("{0}", script.Blanks[0].Fallback), words);
        Assert.True(state.Broadcast[0].Segments.Count > 3);
        Assert.Equal(state.Broadcast.Select((_, i) => i), state.Broadcast.Select(l => l.Id));
    }

    [Fact]
    public async Task EditWord_WritersSwapWordsAhead_ButNotInTheLineBeingReadOrTheNextOne()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await Act(room, "GO_LIVE", "p1");
        var writer = Writer(state);
        var last = state.Broadcast[^1];

        Assert.False(await Act(room, "EDIT_WORD", writer, new { lineId = state.Broadcast[0].Id, index = 0, text = "Nope" }));
        Assert.False(await Act(room, "EDIT_WORD", writer, new { lineId = state.Broadcast[1].Id, index = 0, text = "Nope" }));
        Assert.False(await Act(room, "EDIT_WORD", state.AnchorConnectionId, new { lineId = last.Id, index = 0, text = "Nope" }));
        Assert.False(await Act(room, "EDIT_WORD", "screen", new { lineId = last.Id, index = 0, text = "Nope" }));
        Assert.False(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 99, text = "Nope" }));
        Assert.False(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 0, text = "   " }));

        var original = last.Segments[0].Text;
        Assert.True(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 0, text = "  Llamas   ate  " }));
        var segment = last.Segments[0];
        Assert.Equal("Llamas ate", segment.Text);
        Assert.Equal(original, segment.Original);
        Assert.Equal(writer, segment.EditedBy);
        Assert.Equal(writer, segment.AuthorId);
        Assert.True(segment.IsBlank);
        Assert.Equal(BreakingNewsGameService.EditsPerStory - 1, state.EditsLeft[writer]);

        // A second edit keeps the script's original word for the replay.
        Assert.True(await Act(room, "EDIT_WORD", Writer(state, 1), new { lineId = last.Id, index = 0, text = "Goats" }));
        Assert.Equal(original, last.Segments[0].Original);
    }

    [Fact]
    public async Task EditWord_UsesUpTheWritersEdits_AndMovesOnlyTheEndOfTheBroadcast()
    {
        var room = await Start(players: 4);
        var state = State(room);
        state.MsPerWord = 1000;
        await Act(room, "GO_LIVE", "p1");
        var writer = Writer(state);
        var last = state.Broadcast[^1];
        var ends = room.RoundEndTime!.Value;
        var before = BreakingNewsGameService.LineMs(state, last);

        Assert.True(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 0, text = "one two three four five six" }));
        var grew = BreakingNewsGameService.LineMs(state, last) - before;
        Assert.True(grew > 0);
        Assert.Equal(ends.AddMilliseconds(grew), room.RoundEndTime);

        for (var i = 1; i < BreakingNewsGameService.EditsPerStory; i++)
            Assert.True(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 0, text = $"word{i}" }));
        Assert.Equal(0, state.EditsLeft[writer]);
        Assert.False(await Act(room, "EDIT_WORD", writer, new { lineId = last.Id, index = 0, text = "more" }));
    }

    [Fact]
    public async Task Laugh_ScoresTheWritersInTheLineOnAir_OncePerPlayer_AndNeverFromTheAnchor()
    {
        var (room, author, other) = await OnAirWithWordsInLineOne();
        var state = State(room);
        var line = state.Broadcast[0].Id;

        Assert.False(await Act(room, "LAUGH", state.AnchorConnectionId, new { lineId = line }));
        Assert.False(await Act(room, "LAUGH", "screen", new { lineId = line }));
        Assert.False(await Act(room, "LAUGH", other, new { lineId = state.Broadcast[2].Id }));

        Assert.True(await Act(room, "LAUGH", other, new { lineId = line }));
        Assert.False(await Act(room, "LAUGH", other, new { lineId = line }));
        Assert.Equal(1, state.LaughsEarned[author]);

        // Laughing at your own words scores nobody.
        Assert.True(await Act(room, "LAUGH", author, new { lineId = line }));
        Assert.Equal(1, state.LaughsEarned[author]);
    }

    [Fact]
    public async Task Interrupt_IsEarnedWithLaughs_ThenCutsInAfterTheLineBeingRead_Once()
    {
        var (room, author, other) = await OnAirWithWordsInLineOne(players: 5);
        var state = State(room);
        var third = state.Writers.First(w => w != author && w != other);
        await Act(room, "SUBMIT_BULLETIN", author, new { text = "A moose is loose" });
        Assert.False(await Act(room, "INTERRUPT", author));

        await Act(room, "LAUGH", other, new { lineId = state.Broadcast[0].Id });
        Assert.DoesNotContain(author, state.BreakingEarned);
        await Act(room, "LAUGH", third, new { lineId = state.Broadcast[0].Id });
        Assert.Contains(author, state.BreakingEarned);

        await RollTo(room, 1);
        var ends = room.RoundEndTime!.Value;
        var lines = state.Broadcast.Count;
        Assert.True(await Act(room, "INTERRUPT", author, new { text = "  Cheese   prices soar  " }));
        var bulletin = state.Broadcast[2];
        Assert.Equal(author, bulletin.BulletinBy);
        Assert.Equal("Cheese prices soar", string.Join(' ', bulletin.Segments.Select(s => s.Text)));
        Assert.All(bulletin.Segments, s => Assert.Equal(author, s.AuthorId));
        Assert.Equal(lines + 1, state.Broadcast.Count);
        Assert.Equal(ends.AddMilliseconds(BreakingNewsGameService.LineMs(state, bulletin)), room.RoundEndTime);
        Assert.Equal(1, state.CurrentLine);

        Assert.False(await Act(room, "INTERRUPT", author, new { text = "Again!" }));
        Assert.Equal(new[] { author }, state.BulletinsPlayed);
    }

    [Fact]
    public async Task Laughs_AddToTheStoryPoints()
    {
        var (room, author, other) = await OnAirWithWordsInLineOne();
        var state = State(room);
        await Act(room, "LAUGH", other, new { lineId = state.Broadcast[0].Id });
        await Act(room, "LAUGH", state.Writers.First(w => w != author && w != other), new { lineId = state.Broadcast[0].Id });
        await RollToEnd(room);
        await _service.EndRound(room);
        Assert.Equal(2 * BreakingNewsGameService.PointsPerLaugh, state.StoryPoints[author]);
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

        await RollToEnd(room);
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
        state.BreakingEarned.Add(writer);
        state.LaughsEarned[writer] = 2;
        state.Laughs.Add($"0:{writer}");
        Assert.True(await Act(room, "INTERRUPT", writer));
        Assert.True(await Act(room, "EDIT_WORD", writer, new { lineId = state.Broadcast[^1].Id, index = 0, text = "Moose" }));

        _service.RebindPlayer(room, writer, "fresh");

        Assert.Contains("fresh", state.BreakingEarned);
        Assert.Equal(2, state.LaughsEarned["fresh"]);
        Assert.True(state.EditsLeft.ContainsKey("fresh"));
        Assert.Contains("0:fresh", state.Laughs);
        Assert.Equal("fresh", state.Broadcast[^1].Segments[0].EditedBy);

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

    /// <summary>Remaining real ms for the script to move normalLeft ms at a speed, given one window from now.</summary>
    private static double ExpectedRemainingMs(double normalLeft, double speed)
    {
        const double window = BreakingNewsGameService.SpeedWindowMs;
        var inWindow = window * speed;
        return normalLeft <= inWindow ? normalLeft / speed : window + (normalLeft - inWindow);
    }

    [Fact]
    public async Task SpeedUp_RunsTheScriptFast_ThenNormalSpeedAgain()
    {
        var room = await OnAir();
        var state = State(room);
        var start = _now;
        var total = BreakingNewsGameService.TotalMs(state);
        _now = start.AddMilliseconds(BreakingNewsGameService.LeadInMs + 1000);

        Assert.True(await Act(room, "SPEED_UP", Writer(state)));

        var remaining = (room.RoundEndTime!.Value - _now).TotalMilliseconds;
        var expected = ExpectedRemainingMs(total - 1000.0, BreakingNewsGameService.SpeedFast);
        Assert.InRange(remaining, expected - 1, expected + 1);
        Assert.Single(state.SpeedSegments);
        // A 1.5x window of 10 s moves 15 s of script. The 1 s before it moved at normal speed.
        Assert.Equal(17_000, BreakingNewsGameService.NormalMsAt(state, 12_000), 3);
    }

    [Fact]
    public async Task SlowDown_RunsTheScriptSlow_AndTakesTheMeterCost()
    {
        var room = await OnAir();
        var state = State(room);
        var total = BreakingNewsGameService.TotalMs(state);
        _now = _now.AddMilliseconds(BreakingNewsGameService.LeadInMs + 1000);

        Assert.True(await Act(room, "SLOW_DOWN", Writer(state)));

        var remaining = (room.RoundEndTime!.Value - _now).TotalMilliseconds;
        var expected = ExpectedRemainingMs(total - 1000.0, BreakingNewsGameService.SpeedSlow);
        Assert.InRange(remaining, expected - 1, expected + 1);
        Assert.Equal(BreakingNewsGameService.SabotageMeterMax - BreakingNewsGameService.SpeedCost, state.SabotageMeter, 3);
    }

    [Fact]
    public async Task SpeedWindows_AreForWritersOnly_OnAir_AndNotDuringTheLeadIn()
    {
        var room = await Start();
        var state = State(room);
        Assert.False(await Act(room, "SPEED_UP", Writer(state)));

        room = await OnAir();
        state = State(room);
        Assert.False(await Act(room, "SPEED_UP", state.AnchorConnectionId));
        Assert.False(await Act(room, "SPEED_UP", Writer(state)));
    }

    [Fact]
    public async Task SpeedWindows_NeedTheSharedMeter_AndTheMeterComesBack()
    {
        var room = await OnAir();
        var state = State(room);
        var writer = Writer(state);
        var start = _now;
        _now = start.AddMilliseconds(BreakingNewsGameService.LeadInMs + 500);

        Assert.True(await Act(room, "SPEED_UP", writer));   // 100 -> 50
        Assert.True(await Act(room, "SLOW_DOWN", writer));  // 50 -> 0
        Assert.False(await Act(room, "SPEED_UP", writer));  // nothing left to spend

        _now = _now.AddSeconds(10);                          // 5 points a second: back to 50
        Assert.True(await Act(room, "SPEED_UP", writer));
    }

    [Fact]
    public async Task SpeedWindows_HoldStillWhilePaused()
    {
        var room = await OnAir();
        var state = State(room);
        var start = _now;
        _now = start.AddMilliseconds(BreakingNewsGameService.LeadInMs + 1000);
        Assert.True(await Act(room, "SPEED_UP", Writer(state)));

        room.IsPaused = true;
        room.TimeRemainingWhenPaused = room.RoundEndTime!.Value - _now;
        _now = _now.AddMinutes(10);
        Assert.Equal(0, _service.LineAt(room, state));
    }

    [Fact]
    public void SpeedWindows_RoundTripThroughTheClock()
    {
        var state = new BreakingNewsState();
        state.SpeedSegments.Add(new SpeedSegment { StartMs = 2000, EndMs = 12000, Speed = 0.6 });
        state.SpeedSegments.Add(new SpeedSegment { StartMs = 15000, EndMs = 25000, Speed = 1.5 });
        foreach (var game in new double[] { 0, 1500, 5000, 13000, 20000, 40000 })
        {
            var normal = BreakingNewsGameService.NormalMsAt(state, game);
            Assert.Equal(game, BreakingNewsGameService.GameMsToMove(state, 0, normal), 3);
        }
    }

    [Fact]
    public void EveryScript_UsesEachOfItsBlanks_AndOnlyBlanksItHas()
    {
        Assert.True(BreakingNewsScripts.All.Count >= 10);
        foreach (var script in BreakingNewsScripts.All)
        {
            Assert.StartsWith("bi-", script.Icon);
            Assert.False(string.IsNullOrWhiteSpace(script.LegacyIcon));
            var text = string.Join(" ", script.Lines);
            for (var i = 0; i < script.Blanks.Length; i++) Assert.Contains("{" + i + "}", text);
            Assert.DoesNotContain("{" + script.Blanks.Length + "}", text);
            Assert.Contains("{anchor}", text);
            Assert.All(script.Blanks, b => Assert.False(string.IsNullOrWhiteSpace(b.Fallback)));
        }
    }
}
