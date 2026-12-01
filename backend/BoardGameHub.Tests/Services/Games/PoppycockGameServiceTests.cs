using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using System.Text.Json;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class PoppycockGameServiceTests
{
    private readonly PoppycockGameService _sut = new(null, new Random(7));

    /// <summary>Host "a" plus Hands b, c and d, and a Table screen that never plays.</summary>
    private static Room CreateRoom(int hands = 4, bool withScreen = true)
    {
        var room = new Room { Code = "POPPY", GameType = GameType.Poppycock, State = GameState.Playing, RoundNumber = 1 };
        if (withScreen) room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });
        for (var i = 0; i < hands; i++)
        {
            var id = ((char)('a' + i)).ToString();
            room.Players.Add(new Player { ConnectionId = id, Name = id.ToUpperInvariant(), IsHost = i == 0 });
        }
        return room;
    }

    private static GameAction Act(string type, object? payload = null) =>
        new(type, payload == null ? null : JsonSerializer.SerializeToElement(payload));

    private async Task<PoppycockState> StartAsync(Room room)
    {
        await _sut.StartRound(room, new GameSettings());
        return (PoppycockState)room.GameData!;
    }

    [Fact]
    public async Task StartRound_PicksTheFirstHandAsDasher_AndNeverTheScreen()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);

        state.Phase.Should().Be(PoppycockPhase.Faking);
        state.DasherId.Should().Be("a");
        state.CurrentPrompt.Word.Should().NotBeNullOrWhiteSpace();
        state.CurrentPrompt.RealDefinition.Should().NotBeNullOrWhiteSpace();
        state.CurrentPrompt.Category.Should().EndWith("?");
        state.UsedWords.Should().ContainSingle().Which.Should().Be(state.CurrentPrompt.Word);
    }

    [Fact]
    public async Task StartRound_MovesTheDasherAlong_AndDoesNotRepeatAPrompt()
    {
        var room = CreateRoom();
        var seen = new List<string>();
        var dashers = new List<string?>();
        for (var round = 1; round <= 6; round++)
        {
            room.RoundNumber = round;
            var state = await StartAsync(room);
            seen.Add(state.CurrentPrompt.Word);
            dashers.Add(state.DasherId);
        }

        dashers.Should().Equal("a", "b", "c", "d", "a", "b");
        seen.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task SubmitDefinition_RejectsTheDasherTheScreenAndBlankFakes()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);

        (await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "nope" }), "a")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "nope" }), "tv")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "   " }), "b")).Should().BeFalse();
        state.PlayerSubmissions.Should().BeEmpty();
    }

    [Fact]
    public async Task SubmitDefinition_TidiesAndTrims_AndLetsAPlayerRewrite()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);

        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "  A   small   fish  " }), "b");
        state.PlayerSubmissions["b"].Should().Be("A small fish");

        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = new string('x', 400) }), "b");
        state.PlayerSubmissions["b"].Length.Should().Be(PoppycockGameService.MaxBluffLength);
        state.Phase.Should().Be(PoppycockPhase.Faking, "the Dasher opens the vote");
    }

    [Fact]
    public async Task SubmitDefinition_ThatMatchesTheAnswer_IsSpotOn()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        var answer = state.CurrentPrompt.RealDefinition;

        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = answer.ToUpperInvariant().TrimEnd('.') + "!!" }), "b");

        state.CorrectSubmissions.Should().Equal("b");
    }

    [Fact]
    public async Task MarkSpotOn_IsForTheDasherOrHost_AndCanBeUndone()
    {
        var room = CreateRoom();
        room.RoundNumber = 2; // b is the Dasher, a is the host
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "Close enough" }), "c");

        (await _sut.HandleAction(room, Act("MARK_SPOT_ON", new { playerId = "c" }), "d")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("MARK_SPOT_ON", new { playerId = "c" }), "b")).Should().BeTrue();
        state.CorrectSubmissions.Should().Equal("c");

        (await _sut.HandleAction(room, Act("UNMARK_SPOT_ON", new { playerId = "c" }), "a")).Should().BeTrue();
        state.CorrectSubmissions.Should().BeEmpty();
    }

    [Fact]
    public async Task StartVoting_ShufflesTheRealAnswerInWithTheFakes_AndMergesTwins()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "a kind of HAT!" }), "c");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A small dog" }), "d");

        (await _sut.HandleAction(room, Act("START_VOTING"), "c")).Should().BeFalse("only the Dasher or host opens the vote");
        (await _sut.HandleAction(room, Act("START_VOTING"), "a")).Should().BeTrue();

        state.Phase.Should().Be(PoppycockPhase.Voting);
        state.Options.Should().HaveCount(3);
        state.Options.Should().ContainSingle(o => o.Id == PoppycockGameService.RealId);
        state.Options.Single(o => o.Id == "b").AuthorIds.Should().Equal("b", "c");
        state.VoterIds.Should().BeEquivalentTo(new[] { "b", "c", "d" });
    }

    [Fact]
    public async Task StartVoting_NeedsAtLeastOneFake()
    {
        var room = CreateRoom();
        await StartAsync(room);

        (await _sut.HandleAction(room, Act("START_VOTING"), "a")).Should().BeFalse();
    }

    [Fact]
    public async Task SubmitVote_BlocksYourOwnFake_AndFinishesWhenEveryoneHasVoted()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A small dog" }), "c");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A loud sneeze" }), "d");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");

        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "b")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "REAL" }), "a")).Should().BeFalse("the Dasher doesn't vote");
        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "nobody" }), "b")).Should().BeFalse();

        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "REAL" }), "b")).Should().BeTrue();
        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "c")).Should().BeTrue();
        state.Phase.Should().Be(PoppycockPhase.Voting);
        (await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "d")).Should().BeTrue();

        state.Phase.Should().Be(PoppycockPhase.Result);
        // b found the truth (+2) and fooled c and d (+1 each).
        room.RoundScores["b"].Should().Be(4);
        room.RoundScores["c"].Should().Be(0);
        room.RoundScores["d"].Should().Be(0);
        room.RoundScores["a"].Should().Be(0);
        state.DasherBonus.Should().BeFalse();
        room.Players.Single(p => p.ConnectionId == "b").Score.Should().Be(4);
    }

    [Fact]
    public async Task Scoring_SharesTwinCredit_RewardsSpotOn_AndPaysTheDasherWhenNobodyFindsIt()
    {
        var room = CreateRoom(hands: 5);
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "c");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A small dog" }), "d");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "Nearly right" }), "e");
        await _sut.HandleAction(room, Act("MARK_SPOT_ON", new { playerId = "e" }), "a");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");

        state.VoterIds.Should().NotContain("e");
        state.Options.Should().NotContain(o => o.Text == "Nearly right");

        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "d" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "d" }), "c");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "d");

        state.Phase.Should().Be(PoppycockPhase.Result);
        room.RoundScores["b"].Should().Be(1);
        room.RoundScores["c"].Should().Be(1);
        room.RoundScores["d"].Should().Be(2);
        room.RoundScores["e"].Should().Be(PoppycockGameService.PointsForSpotOn);
        room.RoundScores["a"].Should().Be(0, "someone was spot on, so the Dasher didn't stump everyone");
        state.DasherBonus.Should().BeFalse();
    }

    [Fact]
    public async Task Scoring_PaysTheDasher_WhenNobodyFindsTheTruth()
    {
        var room = CreateRoom(hands: 3);
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A small dog" }), "c");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "c" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "c");

        state.DasherBonus.Should().BeTrue();
        room.RoundScores["a"].Should().Be(PoppycockGameService.PointsForStumpingEveryone);
    }

    [Fact]
    public async Task Voting_DoesNotWaitForAVoterWhoDisconnected_AndTheHostCanReveal()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A small dog" }), "c");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");
        state.VoterIds.Should().Contain("d", "d had not written yet but still votes");

        (await _sut.HandleAction(room, Act("REVEAL"), "a")).Should().BeFalse("nobody has voted yet");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "REAL" }), "b");
        room.Players.Single(p => p.ConnectionId == "d").IsConnected = false;
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "c");

        state.Phase.Should().Be(PoppycockPhase.Result);
    }

    [Fact]
    public async Task Reveal_LetsTheHostFinishTheVoteEarly()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "c");

        (await _sut.HandleAction(room, Act("REVEAL"), "d")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("REVEAL"), "a")).Should().BeTrue();

        state.Phase.Should().Be(PoppycockPhase.Result);
        room.RoundScores["b"].Should().Be(1);
    }

    [Fact]
    public async Task StartVoting_WhenEveryoneWasSpotOn_GoesStraightToTheAnswer()
    {
        var room = CreateRoom(hands: 2, withScreen: false);
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = state.CurrentPrompt.RealDefinition }), "b");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");

        state.Phase.Should().Be(PoppycockPhase.Result);
        room.RoundScores["b"].Should().Be(PoppycockGameService.PointsForSpotOn);
    }

    [Fact]
    public async Task CalculateScores_OnlyScoresARoundOnce()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "REAL" }), "c");
        await _sut.HandleAction(room, Act("REVEAL"), "a");
        await _sut.EndRound(room);

        room.Players.Single(p => p.ConnectionId == "c").Score.Should().Be(PoppycockGameService.PointsForFindingTheTruth);
        state.Phase.Should().Be(PoppycockPhase.Result);
    }

    [Fact]
    public async Task EndRound_DuringWriting_ShowsTheAnswer()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);

        await _sut.EndRound(room);

        room.State.Should().Be(GameState.Finished);
        state.Phase.Should().Be(PoppycockPhase.Result);
        state.Options.Should().ContainSingle(o => o.Id == PoppycockGameService.RealId);
    }

    [Fact]
    public async Task RebindPlayer_MovesEveryReferenceToTheNewConnection()
    {
        var room = CreateRoom();
        var state = await StartAsync(room);
        await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b");
        await _sut.HandleAction(room, Act("START_VOTING"), "a");
        await _sut.HandleAction(room, Act("SUBMIT_VOTE", new { votedId = "b" }), "c");

        _sut.RebindPlayer(room, "b", "b2");
        _sut.RebindPlayer(room, "a", "a2");

        state.DasherId.Should().Be("a2");
        state.PlayerSubmissions.Should().ContainKey("b2");
        state.Votes["c"].Should().Be("b2");
        state.VoterIds.Should().Contain("b2").And.NotContain("b");
        state.Options.Single(o => o.Id == "b2").AuthorIds.Should().Equal("b2");
    }

    [Fact]
    public async Task HandleAction_IgnoresActionsOutsidePlay()
    {
        var room = CreateRoom();
        await StartAsync(room);
        room.State = GameState.Finished;

        (await _sut.HandleAction(room, Act("SUBMIT_DEFINITION", new { definition = "A kind of hat" }), "b")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("BOGUS"), "b")).Should().BeFalse();
    }

    [Fact]
    public void Deck_HasEnoughUniqueCardsInEveryCategory()
    {
        PoppycockPrompts.All.Select(p => p.Word).Should().OnlyHaveUniqueItems();
        foreach (var kind in Enum.GetValues<PoppycockCategory>())
            PoppycockPrompts.All.Count(p => p.Kind == kind).Should().BeGreaterThanOrEqualTo(10, kind.ToString());
        PoppycockPrompts.All.Should().OnlyContain(p => p.RealDefinition.Length <= PoppycockGameService.MaxBluffLength);
    }
}
