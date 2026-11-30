using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;
using Xunit;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;

namespace BoardGameHub.Tests.Services.Games;

public class ScatterbrainGameServiceTests
{
    private readonly ScatterbrainGameService _sut;

    public ScatterbrainGameServiceTests()
    {
        _sut = new ScatterbrainGameService(new Mock<ILogger<ScatterbrainGameService>>().Object);
    }

    [Fact]
    public async Task StartRound_ShouldInitializeState_WithLetterAndCategories()
    {
        // Arrange
        var room = new Room { Code = "TEST" };
        var settings = new GameSettings { LetterMode = ScatterbrainData.LetterMode.Normal }; // Default settings? Assuming enum exists

        // Act
        await _sut.StartRound(room, settings);

        // Assert
        var state = room.GameData as ScatterbrainState;
        state.Should().NotBeNull();
        state!.Phase.Should().Be(ScatterbrainPhase.Writing);
        state.CurrentLetter.Should().NotBeNull();
        state.Categories.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CalculateScores_ShouldAwardPoints_ForValidAlliterations()
    {
        // Arrange
        var room = new Room 
        { 
            Code = "TEST",
            Players = new List<Player> 
            { 
                new Player { ConnectionId = "p1", Name = "Alice", Score = 0 },
                new Player { ConnectionId = "p2", Name = "Bob", Score = 0 }
            }
        };

        var state = new ScatterbrainState
        {
            Phase = ScatterbrainPhase.Validation,
            CurrentLetter = 'A',
            Categories = new List<string> { "Fruit", "City" }
        };
        room.GameData = state;

        // Player Answers
        // p1: "Apple" (1pt), "Athens" (1pt) - Unique?
        // p2: "Apricot" (1pt), "Athens" (1pt) - Duplicate on 2nd category
        room.PlayerAnswers["p1"] = new List<string> { "Apple", "Athens" };
        room.PlayerAnswers["p2"] = new List<string> { "Apricot", "Athens" };

        // Act
        await _sut.CalculateScores(room);

        // Assert - Unique answers only?
        // Logic check: Groups by answer. If group.Count == 1, add score.
        // Cat 1: Apple(unique), Apricot(unique). Both get points.
        // Cat 2: Athens(duplicate). Neither gets points.

        room.RoundScores["p1"].Should().Be(1); // Apple (1)
        room.RoundScores["p2"].Should().Be(1); // Apricot (1)

        // Wait, CalculateScores sets Phase = Result. Room State set in EndRound.
        state.Phase.Should().Be(ScatterbrainPhase.Result);
    }
    
    [Fact]
    public async Task CalculateScores_ShouldHandleAlliterationBonus()
    {
        // Arrange
        var room = new Room { Players = new List<Player> { new Player { ConnectionId = "p1" } } };
        var state = new ScatterbrainState { CurrentLetter = 'M', Categories = new List<string> { "Famous People" } };
        room.GameData = state;
        
        room.PlayerAnswers["p1"] = new List<string> { "Marilyn Monroe" }; // 2 pts

        // Act
        await _sut.CalculateScores(room);

        // Assert
        room.RoundScores["p1"].Should().Be(2);
    }

    [Fact]
    public async Task CalculateScores_ShouldIgnoreVetoedAnswers()
    {
        // Arrange
        var room = new Room { Players = new List<Player> { new Player { ConnectionId = "p1" } } };
        var state = new ScatterbrainState 
        { 
            CurrentLetter = 'B', 
            Categories = new List<string> { "Animal" },
            Vetoes = new Dictionary<string, List<int>> { { "p1", new List<int> { 0 } } }
        };
        room.GameData = state;
        room.PlayerAnswers["p1"] = new List<string> { "Bear" }; // Valid, but vetoed

        // Act
        await _sut.CalculateScores(room);

        // Assert
        room.RoundScores["p1"].Should().Be(0);
    }

    [Fact]
    public async Task CalculateScores_ShouldTreatCaseInsensitiveAsDuplicates()
    {
        // Arrange
        var room = new Room { Players = new List<Player> 
        { 
            new Player { ConnectionId = "p1" },
            new Player { ConnectionId = "p2" }
        } };
        var state = new ScatterbrainState 
        { 
            CurrentLetter = 'C', 
            Categories = new List<string> { "Vehicle" },
        };
        room.GameData = state;
        room.PlayerAnswers["p1"] = new List<string> { "Car" };
        room.PlayerAnswers["p2"] = new List<string> { "car" };

        // Act
        await _sut.CalculateScores(room);

        // Assert
        room.RoundScores["p1"].Should().Be(0);
        room.RoundScores["p2"].Should().Be(0);
    }

    [Fact]
    public async Task EndRound_ShouldSetStateToFinished_AndCalculateScores()
    {
        // Arrange
        var room = new Room { 
            State = GameState.Playing,
            Players = new List<Player> { new Player { ConnectionId = "p1" } }
        };
        var state = new ScatterbrainState { Phase = ScatterbrainPhase.Validation, CurrentLetter = 'Z', Categories = new List<string> { "Zoo Animal" } };
        room.GameData = state;
        room.PlayerAnswers["p1"] = new List<string> { "Zebra" };

        // Act
        await _sut.EndRound(room);

        // Assert
        room.State.Should().Be(GameState.Finished);
        room.RoundScores!["p1"].Should().Be(1);
    }

    [Fact]
    public async Task HandleAction_SubmitAnswer_ShouldWork()
    {
        var room = new Room { Players = new List<Player> { new Player { ConnectionId = "p1" } } };
        room.GameData = new ScatterbrainState { Categories = ["Fruit"] };
        var payload = JsonSerializer.SerializeToElement(new { answers = new[] { "Apple" } });
        var action = new GameAction("SUBMIT_ANSWERS", payload);

        var result = await _sut.HandleAction(room, action, "p1");

        result.Should().BeTrue();
        room.PlayerAnswers["p1"].Should().Contain("Apple");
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
        var state = new ScatterbrainState { Categories = ["Fruit"] };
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
        Assert.False(await game.HandleAction(room, final, "p1"));
    }

    [Fact]
    public async Task Writing_PreservesTheLatestValidDraft_WhenAFinalSubmissionNeverArrives()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var state = new ScatterbrainState { Categories = ["Fruit", "City"] };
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
    }

    [Fact]
    public async Task Reconnect_RetainsFinalSubmissionAndLetsTheOtherHandFinish()
    {
        var clock = new TestClock();
        var game = new ScatterbrainGameService(Mock.Of<ILogger<ScatterbrainGameService>>(), clock);
        var hand = new Player { ConnectionId = "hand" };
        var state = new ScatterbrainState { Categories = ["Fruit"] };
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

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task HandleAction_ToggleVeto_ShouldWork()
    {
        var room = new Room { Players = new List<Player> { new Player { ConnectionId = "p1", IsHost = true } } };
        var state = new ScatterbrainState { Phase = ScatterbrainPhase.Validation };
        room.GameData = state;
        var payload = JsonSerializer.SerializeToElement(new { TargetPlayerId = "p1", CategoryIndex = 0 });
        var action = new GameAction("TOGGLE_VETO", payload);

        var result = await _sut.HandleAction(room, action, "p1");

        result.Should().BeTrue();
        state.Vetoes["p1"].Should().Contain(0);
    }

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
    public void ScatterbrainData_GetRandomList_And_GenerateList_ShouldReturnCategories()
    {
        var randomList = ScatterbrainData.GetRandomList();
        randomList.Should().NotBeNullOrEmpty();

        var aiListWithKeyword = ScatterbrainData.GenerateList("nature");
        aiListWithKeyword.Should().NotBeNullOrEmpty();

        var aiListFallback = ScatterbrainData.GenerateList("UnknownRandomKeywordThatDoesNotMatchAnything");
        aiListFallback.Should().NotBeNullOrEmpty();
    }
}
