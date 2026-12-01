using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class ScatterbrainGameServiceTests
{
    private readonly ScatterbrainGameService _sut;

    public ScatterbrainGameServiceTests()
    {
        _sut = new ScatterbrainGameService(new Mock<ILogger<ScatterbrainGameService>>().Object);
    }

    private static Room CreateRoom(int players = 3, bool withScreen = false)
    {
        var room = new Room { Code = "TEST", GameType = GameType.Scatterbrain, State = GameState.Playing, RoundNumber = 1 };
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", IsHost = i == 1, IsConnected = true });
        if (withScreen) room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true, IsConnected = true });
        return room;
    }

    private static ScatterbrainState Checking(Room room, char letter, params string[] categories)
    {
        var state = new ScatterbrainState { Phase = ScatterbrainPhase.Validation, CurrentLetter = letter, Categories = categories.ToList() };
        room.GameData = state;
        return state;
    }

    private static GameAction Act(string type, object? payload = null) =>
        new(type, payload == null ? null : JsonSerializer.SerializeToElement(payload));

    private static GameAction Target(string type, string player, int category) =>
        Act(type, new { targetPlayerId = player, categoryIndex = category });

    // ---- Starting a round ------------------------------------------------------------------------------

    [Fact]
    public async Task StartRound_DealsALetterAndTwelveCategories()
    {
        var room = CreateRoom();

        await _sut.StartRound(room, new GameSettings { LetterMode = ScatterbrainData.LetterMode.Normal });

        var state = room.GameData.Should().BeOfType<ScatterbrainState>().Subject;
        state.Phase.Should().Be(ScatterbrainPhase.Writing);
        state.CurrentLetter.Should().NotBeNull();
        state.Categories.Should().HaveCount(ScatterbrainGameService.CategoryCount);
        state.ListId.Should().NotBeNull();
        room.State.Should().Be(GameState.Playing);
    }

    [Fact]
    public async Task StartRound_UsesTheHostsListFirst_ThenTheListsAfterIt()
    {
        var room = CreateRoom();
        var settings = new GameSettings { ListId = 14 };

        await _sut.StartRound(room, settings);
        ((ScatterbrainState)room.GameData!).ListId.Should().Be(14);

        room.RoundNumber = 2;
        await _sut.StartRound(room, settings);
        ((ScatterbrainState)room.GameData!).ListId.Should().Be(15);

        room.RoundNumber = 3;
        await _sut.StartRound(room, settings);
        ((ScatterbrainState)room.GameData!).ListId.Should().Be(1);
    }

    [Fact]
    public async Task StartRound_NeverRepeatsALetterWithinAGame()
    {
        var room = CreateRoom();
        var settings = new GameSettings { LetterMode = ScatterbrainData.LetterMode.Hard };
        var pool = ScatterbrainData.LetterPool(ScatterbrainData.LetterMode.Hard);
        var letters = new List<char>();

        for (var round = 1; round <= pool.Length; round++)
        {
            room.RoundNumber = round;
            await _sut.StartRound(room, settings);
            letters.Add(((ScatterbrainState)room.GameData!).CurrentLetter!.Value);
        }

        letters.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(pool);
    }

    [Fact]
    public async Task StartRound_ANewGameForgetsLastGamesLetters()
    {
        var room = CreateRoom();
        room.GameData = new ScatterbrainState { UsedLetters = new List<char> { 'A', 'B' }, UsedListIds = new List<int> { 1 } };

        await _sut.StartRound(room, new GameSettings { ListId = 1 });

        var state = (ScatterbrainState)room.GameData!;
        state.ListId.Should().Be(1);
        state.UsedLetters.Should().ContainSingle();
    }

    [Fact]
    public async Task StartRound_GeneratedListsUseTheSeed()
    {
        var room = CreateRoom();

        await _sut.StartRound(room, new GameSettings { IsGenerative = true, GenerativeSeed = "food" });

        var state = (ScatterbrainState)room.GameData!;
        state.ListId.Should().BeNull();
        state.Categories.Should().HaveCount(ScatterbrainGameService.CategoryCount);
    }

    // ---- Writing -----------------------------------------------------------------------------------------

    [Fact]
    public async Task SubmitAnswers_FromTheHubShape_IsSavedPaddedAndTrimmed()
    {
        var room = CreateRoom();
        room.GameData = new ScatterbrainState { CurrentLetter = 'A', Categories = new() { "Fruit", "City", "Animal" } };

        var ok = await _sut.HandleAction(room, Act("SUBMIT_ANSWERS", new { answers = new[] { "  Apple   pie ", "Athens" } }), "p2");

        ok.Should().BeTrue();
        room.PlayerAnswers["p2"].Should().Equal("Apple pie", "Athens", "");
    }

    [Fact]
    public async Task SubmitAnswer_AcceptsABareList()
    {
        var room = CreateRoom();
        room.GameData = new ScatterbrainState { CurrentLetter = 'A', Categories = new() { "Fruit" } };

        var ok = await _sut.HandleAction(room, Act("SUBMIT_ANSWER", new List<string> { "Apple" }), "p1");

        ok.Should().BeTrue();
        room.PlayerAnswers["p1"].Should().Equal("Apple");
    }

    [Fact]
    public async Task SubmitAnswers_CapsLongAnswers()
    {
        var room = CreateRoom();
        room.GameData = new ScatterbrainState { CurrentLetter = 'A', Categories = new() { "Fruit" } };

        await _sut.HandleAction(room, Act("SUBMIT_ANSWERS", new { answers = new[] { new string('a', 200) } }), "p1");

        room.PlayerAnswers["p1"][0].Length.Should().Be(ScatterbrainGameService.MaxAnswerLength);
    }

    [Fact]
    public async Task SubmitAnswers_IsRefusedFromAScreenOrAStranger()
    {
        var room = CreateRoom(withScreen: true);
        room.GameData = new ScatterbrainState { CurrentLetter = 'A', Categories = new() { "Fruit" } };

        (await _sut.HandleAction(room, Act("SUBMIT_ANSWERS", new { answers = new[] { "Apple" } }), "tv")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("SUBMIT_ANSWERS", new { answers = new[] { "Apple" } }), "nobody")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("SUBMIT_ANSWERS", new { nope = 1 }), "p1")).Should().BeFalse();
        room.PlayerAnswers.Should().BeEmpty();
    }

    [Fact]
    public async Task Writing_LeavesFiveSecondsForFinalSubmissionBeforeValidation()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var room = new Room
        {
            State = GameState.Playing, RoundNumber = 2,
            Players = [new Player { ConnectionId = "p1", IsHost = true }, new Player { ConnectionId = "table", IsScreen = true }],
            RoundEndTime = clock.Now.UtcDateTime.AddMinutes(1)
        };
        var state = new ScatterbrainState { CurrentLetter = 'A', Categories = ["Fruit"] };
        room.GameData = state;

        Assert.False(await game.HandleAction(room, new GameAction("NEXT_PHASE", null), "table"));
        Assert.True(await game.HandleAction(room, new GameAction("NEXT_PHASE", null), "p1"));
        Assert.Equal(clock.Now.UtcDateTime, room.RoundEndTime);
        var final = new GameAction("SUBMIT_ANSWERS", JsonSerializer.SerializeToElement(
            new { answers = new[] { "Apple" }, roundNumber = 2, final = true }));
        clock.Now = clock.Now.AddSeconds(4);
        Assert.False(await game.HandleAction(room, final, "p1"));
        Assert.Equal(ScatterbrainPhase.Writing, state.Phase);
        clock.Now = clock.Now.AddSeconds(1);
        Assert.True(await game.HandleAction(room, final, "p1"));
        Assert.Equal("Apple", room.PlayerAnswers["p1"][0]);
        Assert.Equal(ScatterbrainPhase.Validation, state.Phase);
        Assert.Null(room.RoundEndTime);
        Assert.Equal(ScatterbrainMark.Unique, state.Results["p1"][0].Mark);
        Assert.False(await game.HandleAction(room, final, "p1"));
    }

    [Fact]
    public async Task Writing_PreservesTheLatestValidDraft_WhenAFinalSubmissionNeverArrives()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var state = new ScatterbrainState { CurrentLetter = 'A', Categories = ["Fruit", "City"] };
        var room = new Room
        {
            GameData = state, RoundNumber = 2, State = GameState.Playing,
            Players = [new Player { ConnectionId = "hand" }, new Player { ConnectionId = "table", IsScreen = true }],
            RoundEndTime = clock.Now.UtcDateTime
        };

        var current = new GameAction("SUBMIT_DRAFT",
            JsonSerializer.SerializeToElement(new { answers = new[] { "  Apple  " }, roundNumber = 2 }));
        var stale = new GameAction("SUBMIT_DRAFT",
            JsonSerializer.SerializeToElement(new { answers = new[] { "Apricot" }, roundNumber = 1 }));
        var invalid = new GameAction("SUBMIT_DRAFT",
            JsonSerializer.SerializeToElement(new { answers = "Apple", roundNumber = 2 }));
        Assert.False(await game.HandleAction(room, current, "table"));
        Assert.False(await game.HandleAction(room, stale, "hand"));
        Assert.False(await game.HandleAction(room, invalid, "hand"));
        room.IsPaused = true;
        Assert.False(await game.HandleAction(room, current, "hand"));
        room.IsPaused = false;
        Assert.True(await game.HandleAction(room, current, "hand"));
        Assert.Equal(new[] { "Apple", "" }, room.PlayerAnswers["hand"]);

        clock.Now = clock.Now.AddSeconds(5);
        Assert.False(await game.HandleAction(room, new GameAction("TICK", null), "table"));
        clock.Now = clock.Now.AddSeconds(2);
        Assert.True(await game.HandleAction(room, new GameAction("TICK", null), "table"));
        Assert.Equal(ScatterbrainPhase.Validation, state.Phase);
        Assert.Equal(new[] { "Apple", "" }, room.PlayerAnswers["hand"]);
        Assert.False(await game.HandleAction(room, current, "hand"));
    }

    [Fact]
    public async Task Reconnect_RetainsFinalSubmissionAndLetsTheOtherHandFinish()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var hand = new Player { ConnectionId = "hand" };
        var state = new ScatterbrainState { CurrentLetter = 'A', Categories = ["Fruit"] };
        var room = new Room
        {
            GameData = state, RoundNumber = 1, State = GameState.Playing,
            Players = [hand, new Player { ConnectionId = "other" }],
            RoundEndTime = clock.Now.UtcDateTime.AddSeconds(-5)
        };
        var final = new GameAction("SUBMIT_ANSWERS",
            JsonSerializer.SerializeToElement(new { answers = new[] { "Apple" }, roundNumber = 1, final = true }));

        Assert.True(await game.HandleAction(room, final, "hand"));
        Assert.Equal(ScatterbrainPhase.Writing, state.Phase);
        hand.ConnectionId = "rejoined";
        game.RebindPlayer(room, "hand", "rejoined");

        Assert.Equal(new[] { "rejoined" }, state.FinalizedHands);
        Assert.False(await game.HandleAction(room, final, "rejoined"));
        Assert.True(await game.HandleAction(room, final, "other"));
        Assert.Equal(ScatterbrainPhase.Validation, state.Phase);
    }

    // ---- Moving through the round -----------------------------------------------------------------------

    [Fact]
    public async Task NextPhase_IsHostOnly_AndStopsTheClockForChecking()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var room = CreateRoom();
        room.RoundEndTime = clock.Now.UtcDateTime.AddMinutes(1);
        var state = new ScatterbrainState { CurrentLetter = 'A', Categories = new() { "Fruit" } };
        room.GameData = state;

        (await game.HandleAction(room, Act("NEXT_PHASE"), "p2")).Should().BeFalse();
        (await game.HandleAction(room, Act("NEXT_PHASE"), "p1")).Should().BeTrue();
        room.RoundEndTime.Should().Be(clock.Now.UtcDateTime);
        state.Phase.Should().Be(ScatterbrainPhase.Writing);

        clock.Now = clock.Now.AddSeconds(8);
        (await game.HandleAction(room, Act("TICK"), "p2")).Should().BeTrue();
        state.Phase.Should().Be(ScatterbrainPhase.Validation);
        room.RoundEndTime.Should().BeNull();
        room.State.Should().Be(GameState.Playing);
    }

    [Fact]
    public async Task EndRound_WhileWriting_StartsTheGrace_ThenChecking_AndAgainScoresTheRound()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var room = CreateRoom(1);
        room.RoundEndTime = clock.Now.UtcDateTime.AddMinutes(1);
        room.GameData = new ScatterbrainState { CurrentLetter = 'Z', Categories = new() { "Zoo animal" } };
        room.PlayerAnswers["p1"] = new() { "Zebra" };

        await game.EndRound(room);
        ((ScatterbrainState)room.GameData!).Phase.Should().Be(ScatterbrainPhase.Writing);
        room.RoundEndTime.Should().Be(clock.Now.UtcDateTime);

        clock.Now = clock.Now.AddSeconds(8);
        await game.EndRound(room);
        ((ScatterbrainState)room.GameData!).Phase.Should().Be(ScatterbrainPhase.Validation);
        room.State.Should().Be(GameState.Playing);

        await game.EndRound(room);
        ((ScatterbrainState)room.GameData!).Phase.Should().Be(ScatterbrainPhase.Result);
        room.State.Should().Be(GameState.Finished);
        room.RoundScores["p1"].Should().Be(1);
        room.Players[0].Score.Should().Be(1);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task NextPhase_WaitsForAnOpenVote()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3");

        (await _sut.HandleAction(room, Act("NEXT_PHASE"), "p1")).Should().BeFalse();
        state.Phase.Should().Be(ScatterbrainPhase.Validation);
    }

    [Fact]
    public async Task EndRound_WhileAVoteIsOpen_SettlesItWithTheVotesSoFar()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Banana" };
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3");

        await _sut.EndRound(room);

        state.ActiveChallenge.Should().BeNull();
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Vetoed);
        room.RoundScores["p2"].Should().Be(0);
    }

    // ---- Checking: vetoes and challenges ----------------------------------------------------------------

    [Fact]
    public async Task ToggleVeto_IsForTheHostWhileChecking_AndFlipsBack()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };

        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 0), "p3")).Should().BeFalse();
        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 0), "p1")).Should().BeTrue();
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Vetoed);

        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 0), "p1")).Should().BeTrue();
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Unique);
    }

    [Fact]
    public async Task ToggleVeto_IsRefusedWhileWritingOrOnABlank()
    {
        var room = CreateRoom();
        room.GameData = new ScatterbrainState { CurrentLetter = 'B', Categories = new() { "Animal" } };
        room.PlayerAnswers["p2"] = new() { "Bear" };
        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 0), "p1")).Should().BeFalse();

        Checking(room, 'B', "Animal");
        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p3", 0), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 5), "p1")).Should().BeFalse();
    }

    [Fact]
    public async Task Challenge_CountsTheChallengerAgainst_AndMajorityRejects()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Banana" };

        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3")).Should().BeTrue();
        state.ActiveChallenge!.Votes.Should().ContainKey("p3").WhoseValue.Should().BeFalse();

        await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = true }), "p2");
        state.ActiveChallenge.Should().NotBeNull();
        await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = false }), "p1");

        state.ActiveChallenge.Should().BeNull();
        state.Vetoes["p2"].Should().Contain(0);
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Vetoed);
    }

    [Fact]
    public async Task Challenge_ATieKeepsTheAnswer_AndCanClearAVeto()
    {
        var room = CreateRoom(2);
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p1"] = new() { "Bison" };
        state.Vetoes["p1"] = new() { 0 };

        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p1", 0), "p2");
        await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = true }), "p1");

        state.ActiveChallenge.Should().BeNull();
        state.Vetoes["p1"].Should().BeEmpty();
        state.Results["p1"][0].Mark.Should().Be(ScatterbrainMark.Unique);
    }

    [Fact]
    public async Task Challenge_IsRefusedForYourOwnAnswer_ABlank_OrWhileAnotherVoteIsOpen()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal", "Food");
        room.PlayerAnswers["p2"] = new() { "Bear", "Bread" };

        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p2")).Should().BeFalse();
        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p3", 0), "p2")).Should().BeFalse();
        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3")).Should().BeTrue();
        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 1), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Target("TOGGLE_VETO", "p2", 0), "p1")).Should().BeFalse();
        state.ActiveChallenge!.CategoryIndex.Should().Be(0);
    }

    [Fact]
    public async Task Challenge_ScreensAndDroppedPlayersDontHoldUpTheVote()
    {
        var room = CreateRoom(3, withScreen: true);
        room.Players.Single(p => p.ConnectionId == "p3").IsConnected = false;
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };

        (await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "tv")).Should().BeFalse();
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p1");
        (await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = true }), "tv")).Should().BeFalse();
        await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = true }), "p2");

        state.ActiveChallenge.Should().BeNull();
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Unique);
    }

    [Fact]
    public async Task Vote_WithABadPayload_IsRefused()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3");

        (await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = "yes" }), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("VOTE_WORD"), "p1")).Should().BeFalse();
        state.ActiveChallenge!.Votes.Should().ContainSingle();
    }

    [Fact]
    public async Task ResolveChallenge_LetsTheHostCloseAStuckVote()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3");
        await _sut.HandleAction(room, Act("VOTE_WORD", new { approve = true }), "p2");

        (await _sut.HandleAction(room, Act("RESOLVE_CHALLENGE"), "p2")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("RESOLVE_CHALLENGE"), "p1")).Should().BeTrue();

        state.ActiveChallenge.Should().BeNull();
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Unique);
    }

    // ---- Scoring -----------------------------------------------------------------------------------------

    [Fact]
    public async Task CalculateScores_UniqueAnswersScore_DuplicatesDont()
    {
        var room = CreateRoom(2);
        var state = Checking(room, 'A', "Fruit", "City");
        room.PlayerAnswers["p1"] = new() { "Apple", "Athens" };
        room.PlayerAnswers["p2"] = new() { "Apricot", "athens!" };

        await _sut.CalculateScores(room);

        room.RoundScores["p1"].Should().Be(1);
        room.RoundScores["p2"].Should().Be(1);
        state.Results["p2"][1].Mark.Should().Be(ScatterbrainMark.Duplicate);
        state.Phase.Should().Be(ScatterbrainPhase.Result);
    }

    [Fact]
    public async Task CalculateScores_GivesAPointForEveryWordOnTheLetter()
    {
        var room = CreateRoom(1);
        Checking(room, 'M', "Famous people", "Food");
        room.PlayerAnswers["p1"] = new() { "Marilyn Monroe", "Macaroni and cheese" };

        await _sut.CalculateScores(room);

        room.RoundScores["p1"].Should().Be(3);
    }

    [Fact]
    public async Task CalculateScores_IgnoresALeadingArticle()
    {
        var room = CreateRoom(2);
        var state = Checking(room, 'B', "Musical groups");
        room.PlayerAnswers["p1"] = new() { "The Beatles" };
        room.PlayerAnswers["p2"] = new() { "beatles" };

        await _sut.CalculateScores(room);

        state.Results["p1"][0].Mark.Should().Be(ScatterbrainMark.Duplicate);
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Duplicate);
    }

    [Fact]
    public async Task CalculateScores_MarksWrongLettersBlanksAndVetoes()
    {
        var room = CreateRoom(3);
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p1"] = new() { "Cat" };
        room.PlayerAnswers["p2"] = new() { "Bear" };
        state.Vetoes["p2"] = new() { 0 };

        await _sut.CalculateScores(room);

        state.Results["p1"][0].Mark.Should().Be(ScatterbrainMark.WrongLetter);
        state.Results["p2"][0].Mark.Should().Be(ScatterbrainMark.Vetoed);
        state.Results["p3"][0].Mark.Should().Be(ScatterbrainMark.Empty);
        room.RoundScores.Values.Should().AllBeEquivalentTo(0);
    }

    [Fact]
    public async Task CalculateScores_AVetoedAnswerDoesntSpoilAMatchingOne()
    {
        var room = CreateRoom(2);
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p1"] = new() { "Bear" };
        room.PlayerAnswers["p2"] = new() { "Bear" };
        state.Vetoes["p2"] = new() { 0 };

        await _sut.CalculateScores(room);

        room.RoundScores["p1"].Should().Be(1);
    }

    [Fact]
    public async Task CalculateScores_AddsToTheRunningTotal_AndSkipsScreens()
    {
        var room = CreateRoom(1, withScreen: true);
        room.Players[0].Score = 4;
        var state = Checking(room, 'Z', "Zoo animal");
        room.PlayerAnswers["p1"] = new() { "Zebra" };

        await _sut.CalculateScores(room);

        room.Players[0].Score.Should().Be(5);
        state.Results.Should().NotContainKey("tv");
    }

    [Theory]
    [InlineData("The Beatles", "beatles")]
    [InlineData("  Rock 'n' Roll ", "rock n roll")]
    [InlineData("St. Louis", "st louis")]
    [InlineData("an", "an")]
    [InlineData("Jack-in-the-box", "jack in the box")]
    public void Words_NormalizesAnswers(string answer, string expected)
    {
        string.Join(' ', ScatterbrainGameService.Words(answer)).Should().Be(expected);
    }

    // ---- Reconnects -------------------------------------------------------------------------------------

    [Fact]
    public async Task RebindPlayer_MovesVetoesResultsAndVotes()
    {
        var room = CreateRoom();
        var state = Checking(room, 'B', "Animal");
        room.PlayerAnswers["p2"] = new() { "Bear" };
        state.Vetoes["p2"] = new() { 0 };
        ScatterbrainGameService.Evaluate(room, state);
        await _sut.HandleAction(room, Target("CHALLENGE_WORD", "p2", 0), "p3");

        _sut.RebindPlayer(room, "p2", "p2b");
        _sut.RebindPlayer(room, "p3", "p3b");

        state.Vetoes.Should().ContainKey("p2b");
        state.Results.Should().ContainKey("p2b");
        state.ActiveChallenge!.TargetPlayerId.Should().Be("p2b");
        state.ActiveChallenge.ChallengerId.Should().Be("p3b");
        state.ActiveChallenge.Votes.Should().ContainKey("p3b");
    }

    // ---- Data --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ScatterbrainData.LetterMode.Normal)]
    [InlineData(ScatterbrainData.LetterMode.Hard)]
    [InlineData((ScatterbrainData.LetterMode)99)]
    public void ScatterbrainData_GetLetter_ShouldReturnValidChar(ScatterbrainData.LetterMode mode)
    {
        var letter = ScatterbrainData.GetLetter(mode);
        char.IsLetter(letter).Should().BeTrue();
    }

    [Fact]
    public void ScatterbrainData_PickListId_SkipsUsedLists_AndStartsOverWhenAllAreUsed()
    {
        var all = ScatterbrainData.GlobalLists.Keys.ToList();
        ScatterbrainData.PickListId(null, all.Where(id => id != 7).ToList()).Should().Be(7);
        ScatterbrainData.PickListId(3, new[] { 3, 4 }).Should().Be(5);
        all.Should().Contain(ScatterbrainData.PickListId(null, all));
        ScatterbrainData.PickListId(999, Array.Empty<int>()).Should().BeOneOf(all);
    }

    [Fact]
    public void ScatterbrainData_GetRandomList_And_GenerateList_ShouldReturnCategories()
    {
        ScatterbrainData.GetRandomList().Should().NotBeNullOrEmpty();
        ScatterbrainData.GenerateList("nature").Should().NotBeNullOrEmpty();
        ScatterbrainData.GenerateList("UnknownRandomKeywordThatDoesNotMatchAnything").Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void EveryListHasEnoughCategories()
    {
        ScatterbrainData.GlobalLists.Values.Should().OnlyContain(l => l.Count >= ScatterbrainGameService.CategoryCount);
    }
}
