using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class OneAndOnlyServiceTests
{
    private readonly OneAndOnlyService _service = new(NullLogger<OneAndOnlyService>.Instance, new Random(11));

    /// <summary>Typed clues unless a test asks for drawings, so the text rules below keep their meaning.</summary>
    private async Task<Room> Start(int players = 4, int cards = 5, bool table = true, bool pick = true, bool drawClues = false)
    {
        var room = new Room { Code = "ONLY", State = GameState.Playing, GameType = GameType.OneAndOnly };
        room.Settings.TotalRounds = cards;
        room.Settings.OneAndOnlyDrawClues = drawClues;
        if (table) room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", Score = 7, IsConnected = true });
        await _service.StartRound(room, room.Settings);
        if (pick) await Pick(room);
        return room;
    }

    /// <summary>The guesser picks a number for the card in play.</summary>
    private async Task Pick(Room room, int number = 3)
    {
        var state = State(room);
        Assert.Equal(OneAndOnlyPhase.Picking, state.Phase);
        Assert.True(await Act(room, "PICK_WORD", state.GuesserId, new { number, turn = state.Turn }));
    }

    private static OneAndOnlyState State(Room room) => (OneAndOnlyState)room.GameData!;

    private Task<bool> Act(Room room, string type, string id, object? payload = null) =>
        _service.HandleAction(room, new GameAction(type, JsonSerializer.SerializeToElement(payload ?? new { })), id);

    private static List<string> ClueGivers(Room room) =>
        State(room).PlayerOrder.Where(id => id != State(room).GuesserId).ToList();

    /// <summary>Every clue giver writes the given clues, in seat order, then the check is done.</summary>
    private async Task<Room> ToGuessing(Room room, params string[] clues)
    {
        var givers = ClueGivers(room);
        for (var i = 0; i < givers.Count; i++)
            Assert.True(await Act(room, "SUBMIT_CLUE", givers[i], new { clue = clues[i % clues.Length] + (clues.Length < givers.Count ? i.ToString() : "") }));
        Assert.Equal(OneAndOnlyPhase.Checking, State(room).Phase);
        Assert.True(await Act(room, "SHOW_CLUES", givers[0]));
        return room;
    }

    [Fact]
    public async Task StartRound_SeatsHandsOnly_AndUsesRoundsAsCards()
    {
        var room = await Start(players: 4, cards: 3);
        var state = State(room);

        Assert.Equal(new[] { "p1", "p2", "p3", "p4" }, state.PlayerOrder);
        Assert.Equal(OneAndOnlyPhase.Writing, state.Phase);
        Assert.Equal(3, state.TotalCards);
        Assert.Equal(1, state.CardNumber);
        Assert.Contains(state.GuesserId, state.PlayerOrder);
        Assert.Contains(state.Word, OneAndOnlyWords.All);
        Assert.All(room.Players.Where(p => !p.IsScreen), p => Assert.Equal(0, p.Score));
        Assert.Equal(0, room.Settings.TimerDurationSeconds);
    }

    [Fact]
    public async Task Writing_WaitsForEveryClueGiver_ThenCrossesOutMatches()
    {
        var room = await Start(players: 4);
        var givers = ClueGivers(room);

        Assert.True(await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Trunk" }));
        Assert.True(await Act(room, "SUBMIT_CLUE", givers[1], new { clue = "trunks" }));
        Assert.Equal(OneAndOnlyPhase.Writing, State(room).Phase);

        Assert.True(await Act(room, "SUBMIT_CLUE", givers[2], new { clue = "Grey" }));
        var state = State(room);
        Assert.Equal(OneAndOnlyPhase.Checking, state.Phase);
        Assert.True(state.Clues.Single(c => c.PlayerId == givers[0]).Duplicate);
        Assert.True(state.Clues.Single(c => c.PlayerId == givers[1]).Duplicate);
        Assert.False(state.Clues.Single(c => c.PlayerId == givers[2]).Duplicate);
    }

    [Fact]
    public async Task SubmitClue_CanBeChangedUntilTheLastOneIsIn()
    {
        var room = await Start(players: 4);
        var givers = ClueGivers(room);

        Assert.True(await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Quiet" }));
        Assert.True(await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Loud" }));
        Assert.False(await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Loud" }));
        Assert.Equal("Loud", State(room).Clues.Single().Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("!!!")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    public async Task SubmitClue_RejectsCluesThatAreNotOneWord(string clue)
    {
        var room = await Start();
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { clue }));
        Assert.Empty(State(room).Clues);
    }

    [Theory]
    [InlineData("Football", "football", "That's the mystery word!")]
    [InlineData("Football", "Footballs", "That's the mystery word!")]
    [InlineData("Football", "Footballer", "No pieces of the mystery word.")]
    [InlineData("Football", "ball", "No pieces of the mystery word.")]
    [InlineData("Football", "Soccer", null)]
    [InlineData("Igloo", "Ice", null)]
    [InlineData("Café", "cafe", "That's the mystery word!")]
    public void ClueProblem_BlocksTheWordAndItsPieces(string word, string clue, string? expected)
    {
        Assert.Equal(expected, OneAndOnlyService.ClueProblem(clue, word));
    }

    [Fact]
    public async Task OnlyClueGiversAndHands_CanWrite()
    {
        var room = await Start();
        var state = State(room);
        Assert.False(await Act(room, "SUBMIT_CLUE", state.GuesserId, new { clue = "Hint" }));
        Assert.False(await Act(room, "SUBMIT_CLUE", "tv", new { clue = "Hint" }));
        Assert.False(await Act(room, "SUBMIT_CLUE", "stranger", new { clue = "Hint" }));
        Assert.Empty(state.Clues);
    }

    [Fact]
    public async Task Checking_ClueGiversCanStrikeAndUnstrike_ButNotTheGuesser()
    {
        var room = await Start(players: 4);
        var givers = ClueGivers(room);
        await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Color" });
        await Act(room, "SUBMIT_CLUE", givers[1], new { clue = "Colour" });
        await Act(room, "SUBMIT_CLUE", givers[2], new { clue = "Paint" });
        var state = State(room);

        Assert.False(await Act(room, "STRIKE_CLUE", state.GuesserId, new { playerId = givers[0] }));
        Assert.True(await Act(room, "STRIKE_CLUE", givers[2], new { playerId = givers[0] }));
        Assert.Equal(givers[2], state.Clues.Single(c => c.PlayerId == givers[0]).StruckBy);
        Assert.True(await Act(room, "STRIKE_CLUE", givers[1], new { playerId = givers[0] }));
        Assert.Equal(string.Empty, state.Clues.Single(c => c.PlayerId == givers[0]).StruckBy);

        Assert.False(await Act(room, "SHOW_CLUES", state.GuesserId));
        Assert.True(await Act(room, "SHOW_CLUES", givers[1]));
        Assert.Equal(OneAndOnlyPhase.Guessing, state.Phase);
    }

    [Fact]
    public async Task Checking_MatchingCluesStayCrossedOut()
    {
        var room = await Start(players: 3);
        var givers = ClueGivers(room);
        await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Zig" });
        await Act(room, "SUBMIT_CLUE", givers[1], new { clue = "zig" });
        Assert.False(await Act(room, "STRIKE_CLUE", givers[0], new { playerId = givers[1] }));
        Assert.All(State(room).Clues, c => Assert.True(c.Duplicate));
    }

    [Fact]
    public async Task RightGuess_ScoresTheCardForEveryone()
    {
        var room = await ToGuessing(await Start(players: 3, cards: 3), "Clue");
        var state = State(room);

        Assert.True(await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = $"  {state.Word.ToLowerInvariant()}  ", isPass = false }));
        Assert.Equal(OneAndOnlyResult.Correct, state.Result);
        Assert.Equal(OneAndOnlyPhase.Reveal, state.Phase);
        Assert.Equal(1, state.Correct);
        Assert.Equal(1, state.CardsUsed);
        Assert.All(room.Players.Where(p => !p.IsScreen), p => Assert.Equal(1, p.Score));
        Assert.Equal(1, room.RoundScores[state.GuesserId]);
    }

    [Fact]
    public async Task WrongGuess_AlsoLosesTheNextCard_ButPassLosesOnlyThisOne()
    {
        var room = await ToGuessing(await Start(players: 3, cards: 5), "Clue");
        var state = State(room);

        Assert.True(await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "Definitely not it", isPass = false }));
        Assert.Equal(OneAndOnlyResult.Wrong, state.Result);
        Assert.True(state.BurnedCard);
        Assert.Equal(2, state.CardsUsed);
        Assert.Equal(2, state.Missed);

        Assert.True(await Act(room, "NEXT_WORD", "tv", new { turn = state.Turn }));
        Assert.Equal(3, state.CardNumber);
        await Pick(room);
        await ToGuessing(room, "Clue");
        Assert.True(await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "", isPass = true }));
        Assert.Equal(OneAndOnlyResult.Passed, state.Result);
        Assert.False(state.BurnedCard);
        Assert.Equal(3, state.CardsUsed);
        Assert.Equal(1, state.Passed);
    }

    [Fact]
    public async Task WrongGuessOnTheLastCard_BurnsNothingExtra()
    {
        var room = await ToGuessing(await Start(players: 3, cards: 1), "Clue");
        var state = State(room);
        await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "Nope", isPass = false });
        Assert.False(state.BurnedCard);
        Assert.Equal(1, state.CardsUsed);
    }

    [Fact]
    public async Task OnlyTheGuesser_CanGuess_AndAnEmptyGuessIsIgnored()
    {
        var room = await ToGuessing(await Start(players: 3), "Clue");
        var state = State(room);
        Assert.False(await Act(room, "SUBMIT_GUESS", ClueGivers(room)[0], new { guess = state.Word, isPass = false }));
        Assert.False(await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "   ", isPass = false }));
        Assert.Equal(OneAndOnlyPhase.Guessing, state.Phase);
    }

    [Fact]
    public async Task NextWord_PassesTheGuessToTheNextSeat_AndNeedsTheCurrentTurn()
    {
        var room = await ToGuessing(await Start(players: 4, cards: 5), "Clue");
        var state = State(room);
        var first = state.GuesserId;
        var firstWord = state.Word;
        await Act(room, "SUBMIT_GUESS", first, new { guess = "", isPass = true });

        var turn = state.Turn;
        Assert.False(await Act(room, "NEXT_WORD", "p1", new { turn = turn - 1 }));
        Assert.True(await Act(room, "NEXT_WORD", "p1", new { turn }));
        Assert.False(await Act(room, "NEXT_WORD", "p1", new { turn }));

        var seat = state.PlayerOrder.IndexOf(first);
        Assert.Equal(state.PlayerOrder[(seat + 1) % state.PlayerOrder.Count], state.GuesserId);
        Assert.Equal(OneAndOnlyPhase.Picking, state.Phase);
        Assert.Equal(string.Empty, state.Word);
        Assert.DoesNotContain(firstWord, state.Options);
        Assert.Empty(state.Clues);
        Assert.Equal(string.Empty, state.Result);
    }

    [Fact]
    public async Task LastCard_EndsTheGame()
    {
        var room = await ToGuessing(await Start(players: 3, cards: 1), "Clue");
        var state = State(room);
        await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = state.Word, isPass = false });
        Assert.True(await Act(room, "NEXT_WORD", "tv", new { turn = state.Turn }));

        Assert.Equal(OneAndOnlyPhase.GameOver, state.Phase);
        Assert.Equal(GameState.Finished, room.State);
        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        Assert.Single(state.History);
        Assert.Equal(2, state.History[0].CluesShown);
        Assert.False(await Act(room, "NEXT_WORD", "tv", new { turn = state.Turn }));
    }

    [Fact]
    public async Task ADroppedClueGiver_DoesNotHoldUpTheCard()
    {
        var room = await Start(players: 4);
        var givers = ClueGivers(room);
        await Act(room, "SUBMIT_CLUE", givers[0], new { clue = "Alpha" });
        await Act(room, "SUBMIT_CLUE", givers[1], new { clue = "Beta" });
        room.Players.Single(p => p.ConnectionId == givers[2]).IsConnected = false;

        Assert.True(await Act(room, "SYNC", "tv"));
        Assert.Equal(OneAndOnlyPhase.Checking, State(room).Phase);
    }

    [Fact]
    public async Task SkipWord_OnlyWorksWhenTheGuesserHasDroppedOut()
    {
        var room = await ToGuessing(await Start(players: 3), "Clue");
        var state = State(room);
        Assert.False(await Act(room, "SKIP_WORD", "tv", new { turn = state.Turn }));

        room.Players.Single(p => p.ConnectionId == state.GuesserId).IsConnected = false;
        Assert.True(await Act(room, "SKIP_WORD", "tv", new { turn = state.Turn }));
        Assert.Equal(OneAndOnlyResult.Passed, state.Result);
    }

    [Fact]
    public async Task NextGuesser_SkipsPlayersWhoAreAway()
    {
        var room = await ToGuessing(await Start(players: 4), "Clue");
        var state = State(room);
        var seat = state.PlayerOrder.IndexOf(state.GuesserId);
        var skipped = state.PlayerOrder[(seat + 1) % 4];
        room.Players.Single(p => p.ConnectionId == skipped).IsConnected = false;
        await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "", isPass = true });
        await Act(room, "NEXT_WORD", "tv", new { turn = state.Turn });
        Assert.Equal(state.PlayerOrder[(seat + 2) % 4], state.GuesserId);
    }

    [Fact]
    public async Task LateJoiner_IsSeatedAndMustWrite()
    {
        var room = await Start(players: 3);
        room.Players.Add(new Player { ConnectionId = "late", Name = "Late" });
        var givers = ClueGivers(room);
        foreach (var id in givers)
            await Act(room, "SUBMIT_CLUE", id, new { clue = "Clue" + id });
        Assert.Contains("late", State(room).PlayerOrder);
        Assert.Equal(OneAndOnlyPhase.Writing, State(room).Phase);
        Assert.True(await Act(room, "SUBMIT_CLUE", "late", new { clue = "Another" }));
        Assert.Equal(OneAndOnlyPhase.Checking, State(room).Phase);
    }

    [Fact]
    public async Task Paused_IgnoresActions()
    {
        var room = await Start();
        room.IsPaused = true;
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { clue = "Hint" }));
    }

    [Fact]
    public async Task Words_AreNeverRepeatedInAGame()
    {
        var room = await Start(players: 3, cards: 20);
        var state = State(room);
        var seen = new HashSet<string> { state.Word };
        while (state.Phase != OneAndOnlyPhase.GameOver)
        {
            await ToGuessing(room, "Clue");
            await Act(room, "SUBMIT_GUESS", state.GuesserId, new { guess = "", isPass = true });
            await Act(room, "NEXT_WORD", "tv", new { turn = state.Turn });
            if (state.Phase == OneAndOnlyPhase.GameOver) break;
            await Pick(room);
            Assert.True(seen.Add(state.Word));
        }
        Assert.Equal(20, seen.Count);
    }

    [Fact]
    public void WordList_HasNoRepeatsOrSpaces()
    {
        Assert.Equal(OneAndOnlyWords.All.Length, OneAndOnlyWords.All.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(OneAndOnlyWords.All, w => Assert.DoesNotContain(' ', w));
    }

    [Theory]
    [InlineData("box", "boxes", true)]
    [InlineData("berry", "Berries", true)]
    [InlineData("glass", "glasses", true)]
    [InlineData("Ice cream", "icecream", true)]
    [InlineData("cat", "dog", false)]
    public void SameWord_ToleratesCasePluralsAndSpaces(string a, string b, bool same)
    {
        Assert.Equal(same, OneAndOnlyService.SameWord(a, b));
    }

    [Fact]
    public async Task RebindPlayer_MovesEveryReference()
    {
        var room = await Start(players: 3);
        var state = State(room);
        var giver = ClueGivers(room)[0];
        await Act(room, "SUBMIT_CLUE", giver, new { clue = "Hint" });

        _service.RebindPlayer(room, giver, "fresh");
        Assert.Contains("fresh", state.PlayerOrder);
        Assert.Equal("fresh", state.Clues.Single().PlayerId);
        Assert.True(state.Names.ContainsKey("fresh"));
    }

    [Fact]
    public async Task State_RoundTripsThroughJson()
    {
        var room = await ToGuessing(await Start(players: 3), "Clue");
        var json = JsonSerializer.SerializeToElement(room.GameData, RoomStateSerializer.GameOptions);
        var back = (OneAndOnlyState)_service.DeserializeState(json);
        Assert.Equal(OneAndOnlyPhase.Guessing, back.Phase);
        Assert.Equal(State(room).Word, back.Word);
        Assert.Equal(2, back.Clues.Count);
    }

    // ---- Picking one of five words ----

    [Fact]
    public async Task NewCard_DealsFiveWords_AndHidesTheWordUntilTheGuesserPicks()
    {
        var room = await Start(players: 4, pick: false);
        var state = State(room);

        Assert.Equal(OneAndOnlyPhase.Picking, state.Phase);
        Assert.Equal(5, state.Options.Distinct().Count());
        Assert.All(state.Options, w => Assert.Contains(w, OneAndOnlyWords.All));
        Assert.Equal(string.Empty, state.Word);
        Assert.Equal(0, state.PickedNumber);
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { clue = "Early" }));
    }

    [Fact]
    public async Task Pick_OnlyTheGuesser_WithANumberFromOneToFive_ForThisTurn()
    {
        var room = await Start(players: 4, pick: false);
        var state = State(room);
        var giver = ClueGivers(room)[0];

        Assert.False(await Act(room, "PICK_WORD", giver, new { number = 2, turn = state.Turn }));
        Assert.False(await Act(room, "PICK_WORD", state.GuesserId, new { number = 0, turn = state.Turn }));
        Assert.False(await Act(room, "PICK_WORD", state.GuesserId, new { number = 6, turn = state.Turn }));
        Assert.False(await Act(room, "PICK_WORD", state.GuesserId, new { number = 2, turn = state.Turn - 1 }));
        Assert.False(await Act(room, "PICK_WORD", "tv", new { number = 2, turn = state.Turn }));

        Assert.True(await Act(room, "PICK_WORD", state.GuesserId, new { number = 4, turn = state.Turn }));
        Assert.Equal(OneAndOnlyPhase.Writing, state.Phase);
        Assert.Equal(4, state.PickedNumber);
        Assert.Equal(state.Options[3], state.Word);
        Assert.False(await Act(room, "PICK_WORD", state.GuesserId, new { number = 1, turn = state.Turn }));
    }

    [Fact]
    public async Task Pick_AClueGiverPicksAtRandom_WhenTheGuesserIsAway()
    {
        var room = await Start(players: 4, pick: false);
        var state = State(room);
        room.Players.Single(p => p.ConnectionId == state.GuesserId).IsConnected = false;

        Assert.True(await Act(room, "PICK_WORD", ClueGivers(room)[0], new { turn = state.Turn }));
        Assert.Equal(OneAndOnlyPhase.Writing, state.Phase);
        Assert.InRange(state.PickedNumber, 1, 5);
        Assert.Equal(state.Options[state.PickedNumber - 1], state.Word);
    }

    // ---- Host approval for crossing out clues ----

    /// <summary>Makes a clue giver the host, then has every clue giver write a different clue.</summary>
    private async Task<(Room room, string host, string other)> ToCheckingWithHost(int players = 4)
    {
        var room = await Start(players);
        var givers = ClueGivers(room);
        var host = givers[0];
        room.Players.Single(p => p.ConnectionId == host).IsHost = true;
        for (var i = 0; i < givers.Count; i++)
            Assert.True(await Act(room, "SUBMIT_CLUE", givers[i], new { clue = $"Clue{i}" }));
        Assert.Equal(OneAndOnlyPhase.Checking, State(room).Phase);
        return (room, host, givers[1]);
    }

    [Fact]
    public async Task Check_AHostHandApproves_ButNotWhileTheyAreGuessing()
    {
        var (room, host, _) = await ToCheckingWithHost();
        Assert.Equal(new[] { host }, State(room).Approvers);

        var guessingHost = await Start(players: 4);
        var guesser = State(guessingHost).GuesserId;
        guessingHost.Players.Single(p => p.ConnectionId == guesser).IsHost = true;
        Assert.True(await Act(guessingHost, "SUBMIT_CLUE", ClueGivers(guessingHost)[0], new { clue = "Any" }));
        Assert.Empty(State(guessingHost).Approvers);
    }

    [Fact]
    public async Task Check_AClueGiversCrossOutWaitsForTheHost_WhoCanApproveIt()
    {
        var (room, host, other) = await ToCheckingWithHost();
        var state = State(room);
        var target = state.Clues.Single(c => c.PlayerId == host).PlayerId;

        Assert.True(await Act(room, "STRIKE_CLUE", other, new { playerId = target }));
        var clue = state.Clues.Single(c => c.PlayerId == target);
        Assert.Equal(other, clue.ProposedBy);
        Assert.Equal(string.Empty, clue.StruckBy);
        Assert.True(OneAndOnlyService.IsShown(clue));

        Assert.False(await Act(room, "REVIEW_STRIKE", other, new { playerId = target, approve = true }));
        Assert.True(await Act(room, "REVIEW_STRIKE", host, new { playerId = target, approve = true }));
        clue = state.Clues.Single(c => c.PlayerId == target);
        Assert.Equal(other, clue.StruckBy);
        Assert.Equal(string.Empty, clue.ProposedBy);
        Assert.False(OneAndOnlyService.IsShown(clue));
    }

    [Fact]
    public async Task Check_TheHostCanKeepAClue_AndTheAskerCanTakeTheRequestBack()
    {
        var (room, host, other) = await ToCheckingWithHost();
        var state = State(room);
        var target = state.Clues.Single(c => c.PlayerId == other).PlayerId;

        Assert.True(await Act(room, "STRIKE_CLUE", other, new { playerId = target }));
        Assert.True(await Act(room, "REVIEW_STRIKE", host, new { playerId = target, approve = false }));
        Assert.True(OneAndOnlyService.IsShown(state.Clues.Single(c => c.PlayerId == target)));
        Assert.Equal(string.Empty, state.Clues.Single(c => c.PlayerId == target).ProposedBy);

        Assert.True(await Act(room, "STRIKE_CLUE", other, new { playerId = target }));
        Assert.True(await Act(room, "STRIKE_CLUE", other, new { playerId = target }));
        Assert.Equal(string.Empty, state.Clues.Single(c => c.PlayerId == target).ProposedBy);
    }

    [Fact]
    public async Task Check_TheHostCrossesOutDirectly_AndOnlyTheHostShowsTheClues()
    {
        var (room, host, other) = await ToCheckingWithHost();
        var state = State(room);
        var target = state.Clues.Single(c => c.PlayerId == other).PlayerId;
        var pending = state.Clues.Single(c => c.PlayerId == host).PlayerId;

        Assert.True(await Act(room, "STRIKE_CLUE", host, new { playerId = target }));
        Assert.Equal(host, state.Clues.Single(c => c.PlayerId == target).StruckBy);

        Assert.True(await Act(room, "STRIKE_CLUE", other, new { playerId = pending }));
        Assert.False(await Act(room, "SHOW_CLUES", other));
        Assert.True(await Act(room, "SHOW_CLUES", host));
        Assert.Equal(OneAndOnlyPhase.Guessing, state.Phase);
        // A request the host never answered keeps its clue in.
        Assert.True(OneAndOnlyService.IsShown(state.Clues.Single(c => c.PlayerId == pending)));
    }

    [Fact]
    public async Task Check_WithoutAHostHand_ClueGiversCrossOutDirectly()
    {
        var room = await Start(players: 4);
        var givers = ClueGivers(room);
        for (var i = 0; i < givers.Count; i++)
            Assert.True(await Act(room, "SUBMIT_CLUE", givers[i], new { clue = $"Clue{i}" }));
        var state = State(room);
        Assert.Empty(state.Approvers);

        Assert.True(await Act(room, "STRIKE_CLUE", givers[1], new { playerId = givers[0] }));
        Assert.Equal(givers[1], state.Clues.Single(c => c.PlayerId == givers[0]).StruckBy);
        Assert.True(await Act(room, "SHOW_CLUES", givers[2]));
    }

    [Fact]
    public async Task Check_WhenTheHostDropsOut_ClueGiversCanFinishTheCheck()
    {
        var (room, host, other) = await ToCheckingWithHost();
        room.Players.Single(p => p.ConnectionId == host).IsConnected = false;

        Assert.True(await Act(room, "SHOW_CLUES", other));
        Assert.Equal(OneAndOnlyPhase.Guessing, State(room).Phase);
    }

    [Fact]
    public void RebindPlayer_MovesProposalsAndApprovers()
    {
        var room = new Room { GameType = GameType.OneAndOnly };
        var state = new OneAndOnlyState
        {
            Approvers = new List<string> { "old" },
            Clues = new List<OneAndOnlyClue> { new() { PlayerId = "x", Text = "Hi", ProposedBy = "old" } }
        };
        room.GameData = state;
        _service.RebindPlayer(room, "old", "new");
        Assert.Equal(new[] { "new" }, state.Approvers);
        Assert.Equal("new", state.Clues[0].ProposedBy);
    }

    /// <summary>A small stand-in PNG data URL. The server checks its shape and size, never what it shows.</summary>
    private static string Drawing(string payload = "iVBORw0KGgo=") => OneAndOnlyService.DrawingPrefix + payload;

    [Fact]
    public async Task DrawClues_TheHostsSettingDecidesTheCardStyle()
    {
        Assert.True(State(await Start(drawClues: true)).DrawClues);
        Assert.False(State(await Start(drawClues: false)).DrawClues);
        Assert.True(new GameSettings().OneAndOnlyDrawClues);
    }

    [Fact]
    public async Task DrawClues_AcceptsADrawingAndRejectsATypedWord()
    {
        var room = await Start(players: 3, drawClues: true);
        var giver = ClueGivers(room)[0];

        Assert.False(await Act(room, "SUBMIT_CLUE", giver, new { clue = "Typed" }));
        Assert.True(await Act(room, "SUBMIT_CLUE", giver, new { drawing = Drawing() }));
        var clue = Assert.Single(State(room).Clues);
        Assert.Equal(Drawing(), clue.Drawing);
        Assert.Equal(string.Empty, clue.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/clue.png")]
    [InlineData("data:image/png;base64,")]
    [InlineData("data:image/svg+xml;base64,PHN2Zz4=")]
    public async Task DrawClues_RejectsMissingOrForeignImages(string drawing)
    {
        var room = await Start(drawClues: true);
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { drawing }));
    }

    [Fact]
    public async Task DrawClues_RejectsDrawingsOverTheSizeLimit()
    {
        var room = await Start(drawClues: true);
        var tooBig = Drawing(new string('A', OneAndOnlyService.MaxDrawingLength));
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { drawing = tooBig }));
    }

    [Fact]
    public async Task WriteClues_RejectDrawings()
    {
        var room = await Start(drawClues: false);
        Assert.False(await Act(room, "SUBMIT_CLUE", ClueGivers(room)[0], new { drawing = Drawing() }));
    }

    [Fact]
    public async Task Drawings_AreNeverCrossedOutByTheRules()
    {
        var room = await Start(players: 3, drawClues: true);
        var givers = ClueGivers(room);

        // Identical drawings are for the clue givers to cross out by hand, so the rules leave both in.
        Assert.True(await Act(room, "SUBMIT_CLUE", givers[0], new { drawing = Drawing() }));
        Assert.True(await Act(room, "SUBMIT_CLUE", givers[1], new { drawing = Drawing() }));
        Assert.Equal(OneAndOnlyPhase.Checking, State(room).Phase);
        Assert.Equal(2, State(room).Clues.Count);
        Assert.All(State(room).Clues, c => Assert.False(c.Duplicate));
    }

    [Fact]
    public async Task Drawings_CanBeChangedUntilTheLastOneIsIn()
    {
        var room = await Start(players: 3, drawClues: true);
        var giver = ClueGivers(room)[0];

        Assert.True(await Act(room, "SUBMIT_CLUE", giver, new { drawing = Drawing("AAAA") }));
        Assert.True(await Act(room, "SUBMIT_CLUE", giver, new { drawing = Drawing("BBBB") }));
        Assert.False(await Act(room, "SUBMIT_CLUE", giver, new { drawing = Drawing("BBBB") }));
        var clue = Assert.Single(State(room).Clues);
        Assert.Equal(Drawing("BBBB"), clue.Drawing);
    }
}
