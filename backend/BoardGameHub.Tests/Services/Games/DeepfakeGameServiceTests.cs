using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class DeepfakeGameServiceTests
{
    private const string Stroke = "0.1,0.2;0.3,0.4;0.5,0.6";
    private readonly DeepfakeGameService _sut;

    public DeepfakeGameServiceTests()
    {
        _sut = new DeepfakeGameService(new Mock<ILogger<DeepfakeGameService>>().Object, new Random(11));
    }

    private async Task<Room> Start(int players = 4, bool table = true, int round = 1)
    {
        var room = new Room { Code = "DEEP", State = GameState.Playing, GameType = GameType.Deepfake, RoundNumber = round };
        if (table) room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", IsHost = i == 1 });
        await _sut.StartRound(room, room.Settings);
        return room;
    }

    private static DeepfakeState State(Room room) => (DeepfakeState)room.GameData!;

    private Task<bool> Act(Room room, string type, string id, object? payload = null) =>
        _sut.HandleAction(room, new GameAction(type, JsonSerializer.SerializeToElement(payload ?? new { })), id);

    private async Task DrawAll(Room room)
    {
        var state = State(room);
        while (state.Phase == DeepfakePhase.Drawing)
            (await Act(room, "SUBMIT_STROKE", state.CurrentDrawerId, new { pathData = Stroke })).Should().BeTrue();
    }

    /// <summary>Every artist votes for <paramref name="suspect"/>; the suspect votes for someone else.</summary>
    private async Task VoteFor(Room room, string suspect)
    {
        var state = State(room);
        foreach (var voter in state.PlayerOrder.ToList())
        {
            var accused = voter == suspect ? state.PlayerOrder.First(id => id != suspect) : suspect;
            (await Act(room, "SUBMIT_VOTE", voter, new { accusedId = accused })).Should().BeTrue();
        }
    }

    [Fact]
    public async Task StartRound_SeatsHandsOnly_WithCategoryWordColoursAndAnAi()
    {
        var room = await Start(players: 4);
        var state = State(room);

        state.PlayerOrder.Should().BeEquivalentTo(new[] { "p1", "p2", "p3", "p4" });
        state.PlayerOrder.Should().NotContain("screen");
        state.Phase.Should().Be(DeepfakePhase.Drawing);
        state.Category.Should().NotBeNullOrWhiteSpace();
        DeepfakeGameService.Prompts.Single(p => p.Category == state.Category).Words.Should().Contain(state.Prompt);
        state.PlayerOrder.Should().Contain(state.AiConnectionId);
        state.Colors.Values.Should().OnlyHaveUniqueItems();
        state.Names["p2"].Should().Be("Player 2");
        state.TotalRounds.Should().Be(DeepfakeGameService.Laps);
        state.CurrentDrawerId.Should().Be(state.PlayerOrder[0]);
        room.Settings.TimerDurationSeconds.Should().Be(0);
    }

    [Fact]
    public void DrawingOrder_NeverLetsTheAiDrawFirst_AndRotatesEachRound()
    {
        var seats = new List<string> { "a", "b", "c", "d" };
        DeepfakeGameService.DrawingOrder(seats, "a", 1).Should().Equal("b", "a", "c", "d");
        DeepfakeGameService.DrawingOrder(seats, "z", 2).Should().Equal("b", "c", "d", "a");
        DeepfakeGameService.DrawingOrder(seats, "c", 3).Should().Equal("d", "c", "a", "b");
    }

    [Fact]
    public async Task StartRound_DoesNotPickTheSameAiTwiceInARow()
    {
        var room = await Start(players: 3);
        for (var round = 2; round < 12; round++)
        {
            var previous = State(room).AiConnectionId;
            room.RoundNumber = round;
            await _sut.StartRound(room, room.Settings);
            State(room).AiConnectionId.Should().NotBe(previous);
        }
    }

    [Fact]
    public async Task Strokes_GoInTurnOrder_TwoLapsThenVoting()
    {
        var room = await Start(players: 3);
        var state = State(room);
        var first = state.CurrentDrawerId;
        var second = state.PlayerOrder[1];

        (await Act(room, "SUBMIT_STROKE", second, new { pathData = Stroke })).Should().BeFalse();
        (await Act(room, "SUBMIT_STROKE", "screen", new { pathData = Stroke })).Should().BeFalse();
        (await Act(room, "SUBMIT_STROKE", first, new { pathData = Stroke })).Should().BeTrue();
        state.CurrentDrawerId.Should().Be(second);
        state.Strokes.Single().OwnerId.Should().Be(first);
        state.Strokes.Single().Color.Should().Be(state.Colors[first]);

        await DrawAll(room);
        state.Strokes.Should().HaveCount(6);
        state.Phase.Should().Be(DeepfakePhase.Voting);
        state.CurrentDrawerId.Should().BeEmpty();
        (await Act(room, "SUBMIT_STROKE", first, new { pathData = Stroke })).Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("0.5,0.5")]
    [InlineData("0.1,0.1;banana")]
    [InlineData("0.1,0.1;NaN,0.2")]
    [InlineData("1;2;3")]
    public async Task SubmitStroke_RejectsUnusablePaths(string path)
    {
        var room = await Start();
        var state = State(room);
        (await Act(room, "SUBMIT_STROKE", state.CurrentDrawerId, new { pathData = path })).Should().BeFalse();
        state.Strokes.Should().BeEmpty();
    }

    [Fact]
    public void NormalizePath_ClampsToTheCanvas_AndCapsPoints()
    {
        DeepfakeGameService.NormalizePath("-1,0.5;0.123456,2").Should().Be("0,0.5;0.1235,1");
        var huge = string.Join(';', Enumerable.Range(0, 2000).Select(_ => "0.5,0.5"));
        DeepfakeGameService.NormalizePath(huge)!.Split(';').Should().HaveCount(DeepfakeGameService.MaxStrokePoints);
    }

    [Fact]
    public async Task Votes_CannotBeForYourselfOrSomeoneOutsideTheRound()
    {
        var room = await Start();
        await DrawAll(room);
        (await Act(room, "SUBMIT_VOTE", "p1", new { accusedId = "p1" })).Should().BeFalse();
        (await Act(room, "SUBMIT_VOTE", "p1", new { accusedId = "screen" })).Should().BeFalse();
        (await Act(room, "SUBMIT_VOTE", "screen", new { accusedId = "p1" })).Should().BeFalse();
        (await Act(room, "SUBMIT_VOTE", "p1", new { accusedId = "p2" })).Should().BeTrue();
        State(room).Phase.Should().Be(DeepfakePhase.Voting);
    }

    [Fact]
    public async Task CatchingTheAi_GivesItAGuess_AndAMissScoresTheArtists()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await DrawAll(room);
        await VoteFor(room, state.AiConnectionId);

        state.Phase.Should().Be(DeepfakePhase.Guessing);
        state.AccusedId.Should().Be(state.AiConnectionId);
        state.AiCaught.Should().BeTrue();

        var artist = state.PlayerOrder.First(id => id != state.AiConnectionId);
        (await Act(room, "SUBMIT_AI_GUESS", artist, new { guess = state.Prompt })).Should().BeFalse();
        (await Act(room, "SUBMIT_AI_GUESS", state.AiConnectionId, new { guess = "definitely not it" })).Should().BeTrue();

        state.Phase.Should().Be(DeepfakePhase.Results);
        state.Outcome.Should().Be(DeepfakeOutcome.Caught);
        state.AiWon.Should().BeFalse();
        foreach (var id in state.PlayerOrder.Where(id => id != state.AiConnectionId))
        {
            room.RoundScores[id].Should().Be(DeepfakeGameService.ArtistPoints);
            room.Players.Single(p => p.ConnectionId == id).Score.Should().Be(DeepfakeGameService.ArtistPoints);
        }
        room.RoundScores[state.AiConnectionId].Should().Be(0);
    }

    [Fact]
    public async Task ACaughtAi_ThatNamesTheWord_StealsTheWin()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await DrawAll(room);
        await VoteFor(room, state.AiConnectionId);

        (await Act(room, "SUBMIT_AI_GUESS", state.AiConnectionId, new { guess = "  the " + state.Prompt.ToUpperInvariant() + "! " })).Should().BeTrue();

        state.Outcome.Should().Be(DeepfakeOutcome.Guessed);
        state.AiWon.Should().BeTrue();
        room.RoundScores[state.AiConnectionId].Should().Be(DeepfakeGameService.AiPoints);
        room.Players.Single(p => p.ConnectionId == state.AiConnectionId).Score.Should().Be(DeepfakeGameService.AiPoints);
    }

    [Fact]
    public async Task VotingTheWrongPlayer_LetsTheAiEscape()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await DrawAll(room);
        var innocent = state.PlayerOrder.First(id => id != state.AiConnectionId);
        await VoteFor(room, innocent);

        state.Phase.Should().Be(DeepfakePhase.Results);
        state.Outcome.Should().Be(DeepfakeOutcome.Escaped);
        state.AccusedId.Should().Be(innocent);
        room.RoundScores[state.AiConnectionId].Should().Be(DeepfakeGameService.AiPoints);
        room.RoundScores[innocent].Should().Be(0);
    }

    [Fact]
    public async Task ATiedVote_LetsTheAiEscape()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await DrawAll(room);
        var ai = state.AiConnectionId;
        var others = state.PlayerOrder.Where(id => id != ai).ToList();
        // Two votes for the AI, two for one artist.
        await Act(room, "SUBMIT_VOTE", others[0], new { accusedId = ai });
        await Act(room, "SUBMIT_VOTE", others[1], new { accusedId = ai });
        await Act(room, "SUBMIT_VOTE", others[2], new { accusedId = others[0] });
        await Act(room, "SUBMIT_VOTE", ai, new { accusedId = others[0] });

        state.AccusedId.Should().BeEmpty();
        state.Outcome.Should().Be(DeepfakeOutcome.Escaped);
        state.AiWon.Should().BeTrue();
    }

    [Theory]
    [InlineData("Ice Cream", "ice-cream", true)]
    [InlineData("Penguin", "penguins", true)]
    [InlineData("Hot Air Balloon", "a hot air balloon", true)]
    [InlineData("Pizza", "piza", false)]
    [InlineData("Owl", "", false)]
    public void GuessMatches_IsForgivingAboutFormatting(string prompt, string guess, bool expected)
    {
        DeepfakeGameService.GuessMatches(guess, prompt).Should().Be(expected);
    }

    [Fact]
    public async Task PointsAreOnlyAwardedOnce_AndCarryOverBetweenRounds()
    {
        var room = await Start(players: 3);
        var state = State(room);
        await DrawAll(room);
        var innocent = state.PlayerOrder.First(id => id != state.AiConnectionId);
        await VoteFor(room, innocent);
        var ai = state.AiConnectionId;

        await _sut.CalculateScores(room);
        await _sut.EndRound(room);
        room.Players.Single(p => p.ConnectionId == ai).Score.Should().Be(DeepfakeGameService.AiPoints);

        room.RoundNumber = 2;
        room.State = GameState.Playing;
        await _sut.StartRound(room, room.Settings);
        room.Players.Single(p => p.ConnectionId == ai).Score.Should().Be(DeepfakeGameService.AiPoints);
        State(room).RoundPoints.Values.Should().AllBeEquivalentTo(0);
    }

    [Fact]
    public async Task EndRound_EarlySettlesTheRoundWithNoPoints()
    {
        var room = await Start();
        await _sut.EndRound(room);
        room.State.Should().Be(GameState.Finished);
        State(room).Phase.Should().Be(DeepfakePhase.Results);
        State(room).Outcome.Should().Be(DeepfakeOutcome.Abandoned);
        room.Players.Should().OnlyContain(p => p.Score == 0);
    }

    [Fact]
    public async Task Skip_OnlyTheHostOrTable_AndOnlyPastSomeoneWhoDroppedOut()
    {
        var room = await Start(players: 4);
        var state = State(room);
        var drawer = state.CurrentDrawerId;
        var notHost = room.Players.First(p => !p.IsScreen && !p.IsHost && p.ConnectionId != drawer).ConnectionId;

        (await Act(room, "SKIP", "screen")).Should().BeFalse(); // the drawer is still here
        room.Players.Single(p => p.ConnectionId == drawer).IsConnected = false;
        (await Act(room, "SKIP", notHost)).Should().BeFalse();
        (await Act(room, "SKIP", "screen")).Should().BeTrue();
        state.CurrentDrawerId.Should().NotBe(drawer);
        state.Strokes.Should().BeEmpty();
    }

    [Fact]
    public async Task Skip_ClosesAVoteThatWaitsOnADisconnectedPlayer()
    {
        var room = await Start(players: 4);
        var state = State(room);
        await DrawAll(room);
        var ai = state.AiConnectionId;
        var absent = state.PlayerOrder.First(id => id != ai && id != "p1");
        foreach (var voter in state.PlayerOrder.Where(id => id != absent))
            await Act(room, "SUBMIT_VOTE", voter, new { accusedId = voter == ai ? absent : ai });
        state.Phase.Should().Be(DeepfakePhase.Voting);

        (await Act(room, "SKIP", "p1")).Should().BeFalse();
        room.Players.Single(p => p.ConnectionId == absent).IsConnected = false;
        (await Act(room, "SKIP", "p1")).Should().BeTrue();
        state.Phase.Should().Be(DeepfakePhase.Guessing);
    }

    [Fact]
    public async Task APlayerWhoLeaves_IsDroppedFromTheOrder_AndTheTurnMovesOn()
    {
        var room = await Start(players: 4);
        var state = State(room);
        var leaver = state.PlayerOrder.First(id => id != state.AiConnectionId);
        // Make the leaver the current drawer.
        while (state.CurrentDrawerId != leaver)
            await Act(room, "SUBMIT_STROKE", state.CurrentDrawerId, new { pathData = Stroke });
        var seat = state.SeatIndex;
        var next = state.PlayerOrder[(seat + 1) % state.PlayerOrder.Count];
        var before = state.Strokes.Count;

        room.Players.RemoveAll(p => p.ConnectionId == leaver);
        (await Act(room, "SUBMIT_STROKE", next, new { pathData = Stroke })).Should().BeTrue();
        state.PlayerOrder.Should().NotContain(leaver);
        state.Strokes.Should().HaveCount(before + 1);
        state.Strokes[^1].OwnerId.Should().Be(next);
    }

    [Fact]
    public async Task TheAiLeaving_CallsOffTheRound()
    {
        var room = await Start(players: 4);
        var state = State(room);
        room.Players.RemoveAll(p => p.ConnectionId == state.AiConnectionId);

        (await Act(room, "SUBMIT_STROKE", state.CurrentDrawerId, new { pathData = Stroke })).Should().BeTrue();
        state.Phase.Should().Be(DeepfakePhase.Results);
        state.Outcome.Should().Be(DeepfakeOutcome.Abandoned);
        room.Players.Should().OnlyContain(p => p.Score == 0);
    }

    [Fact]
    public async Task HandleAction_IgnoresActionsOutsidePlay()
    {
        var room = await Start();
        room.State = GameState.Finished;
        (await Act(room, "SUBMIT_STROKE", State(room).CurrentDrawerId, new { pathData = Stroke })).Should().BeFalse();
    }

    [Fact]
    public async Task RebindPlayer_MovesEverythingToTheNewConnection()
    {
        var room = await Start(players: 3);
        var state = State(room);
        var ai = state.AiConnectionId;
        var drawer = state.CurrentDrawerId;

        _sut.RebindPlayer(room, ai, "ai-new");
        state.AiConnectionId.Should().Be("ai-new");
        state.PlayerOrder.Should().Contain("ai-new");
        state.Colors.Should().ContainKey("ai-new");
        state.Names.Should().ContainKey("ai-new");

        _sut.RebindPlayer(room, drawer, "drawer-new");
        state.CurrentDrawerId.Should().Be(drawer == ai ? "ai-new" : "drawer-new");
    }
}
