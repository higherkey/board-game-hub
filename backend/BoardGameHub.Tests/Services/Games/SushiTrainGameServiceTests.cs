using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BoardGameHub.Tests.Services.Games;

public class SushiTrainGameServiceTests
{
    private readonly SushiTrainGameService _sut;

    public SushiTrainGameServiceTests()
    {
        _sut = new SushiTrainGameService(new Mock<ILogger<SushiTrainGameService>>().Object, new System.Random(7));
    }

    private static Room PlayingRoom(params string[] ids) => new()
    {
        GameType = GameType.SushiTrain,
        State = GameState.Playing,
        Players = ids.Select(id => new Player { ConnectionId = id, Name = id.ToUpperInvariant() }).ToList()
    };

    private static SushiCard Card(string id, SushiType type) => new() { Id = id, Type = type };

    private static SushiPlayerState Seat(string id, params SushiCard[] hand) =>
        new() { PlayerId = id, PlayerName = id, Hand = hand.ToList() };

    private static SushiTrainState StateFor(Room room, params SushiPlayerState[] seats)
    {
        var state = new SushiTrainState();
        foreach (var s in seats)
        {
            state.PlayerStates[s.PlayerId] = s;
            state.PlayerOrder.Add(s.PlayerId);
        }
        room.GameData = state;
        return state;
    }

    private static GameAction Pick(string cardId) =>
        new(SushiTrainGameService.SubmitSelectionAction, JsonSerializer.SerializeToElement(new { cardId }));

    private static GameAction Act(string type) => new(type, null);

    // ---- Setup ----

    [Theory]
    [InlineData(2, 10)]
    [InlineData(3, 9)]
    [InlineData(4, 8)]
    [InlineData(5, 7)]
    public async Task StartRound_DealsTheRightHandForThePlayerCount(int players, int handSize)
    {
        var room = PlayingRoom(Enumerable.Range(1, players).Select(i => $"p{i}").ToArray());

        await _sut.StartRound(room, new GameSettings());

        var state = (SushiTrainState)room.GameData!;
        state.PlayerStates.Should().HaveCount(players);
        state.PlayerStates.Values.Should().OnlyContain(p => p.Hand.Count == handSize);
        state.HandSize.Should().Be(handSize);
        state.Deck.Should().HaveCount(108 - players * handSize);
        state.PlayerOrder.Should().Equal(room.Players.Select(p => p.ConnectionId));
    }

    [Fact]
    public async Task StartRound_LeavesTheTableScreenOutAndResetsScores()
    {
        var room = PlayingRoom("p1", "p2");
        room.Players[0].Score = 40;
        room.Players.Add(new Player { ConnectionId = "screen", IsScreen = true });
        room.RoundScores["p1"] = 9;

        await _sut.StartRound(room, new GameSettings());

        var state = (SushiTrainState)room.GameData!;
        state.PlayerStates.Keys.Should().BeEquivalentTo("p1", "p2");
        room.Players[0].Score.Should().Be(0);
        room.RoundScores.Should().BeEmpty();
    }

    [Fact]
    public void CreateDeck_Has108Cards()
    {
        var deck = SushiTrainGameService.CreateDeck();
        deck.Should().HaveCount(108);
        deck.Count(c => c.Type == SushiType.Chopsticks).Should().Be(4);
        deck.Count(c => c.Type == SushiType.Pudding).Should().Be(10);
    }

    // ---- Drafting ----

    [Fact]
    public async Task Picks_StayHiddenUntilEveryoneHasPicked_ThenHandsPassToTheNextSeat()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Sashimi), Card("a3", SushiType.Dumpling)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Sashimi), Card("b3", SushiType.Dumpling)),
            Seat("p3", Card("c1", SushiType.Tempura), Card("c2", SushiType.Sashimi), Card("c3", SushiType.Dumpling)));

        (await _sut.HandleAction(room, Pick("a1"), "p1")).Should().BeTrue();
        (await _sut.HandleAction(room, Pick("b1"), "p2")).Should().BeTrue();
        state.PlayerStates["p1"].Tableau.Should().BeEmpty("nothing is revealed until the last pick");

        (await _sut.HandleAction(room, Pick("c1"), "p3")).Should().BeTrue();

        state.PlayerStates["p1"].Tableau.Select(c => c.Id).Should().Equal("a1");
        state.PlayerStates["p1"].Tableau[0].IsNew.Should().BeTrue();
        // p1's hand went to p2, p2's to p3, and p3's came round to p1.
        state.PlayerStates["p2"].Hand.Select(c => c.Id).Should().BeEquivalentTo("a2", "a3");
        state.PlayerStates["p3"].Hand.Select(c => c.Id).Should().BeEquivalentTo("b2", "b3");
        state.PlayerStates["p1"].Hand.Select(c => c.Id).Should().BeEquivalentTo("c2", "c3");
        state.PlayerStates.Values.Should().OnlyContain(p => !p.HasSelected && p.SelectedCardId == null);
    }

    [Fact]
    public async Task Passing_FollowsSeatOrderEvenAfterAReconnect()
    {
        var room = PlayingRoom("zed", "amy");
        var state = StateFor(room,
            Seat("zed", Card("z1", SushiType.Tempura), Card("z2", SushiType.Tempura), Card("z3", SushiType.Tempura)),
            Seat("amy", Card("a1", SushiType.Dumpling), Card("a2", SushiType.Dumpling), Card("a3", SushiType.Dumpling)));

        _sut.RebindPlayer(room, "zed", "new-zed");
        room.Players[0].ConnectionId = "new-zed";
        state.PlayerOrder.Should().Equal("new-zed", "amy");

        await _sut.HandleAction(room, Pick("z1"), "new-zed");
        await _sut.HandleAction(room, Pick("a1"), "amy");

        state.PlayerStates["amy"].Hand.Select(c => c.Type).Should().OnlyContain(t => t == SushiType.Tempura);
        state.PlayerStates["new-zed"].Hand.Select(c => c.Type).Should().OnlyContain(t => t == SushiType.Dumpling);
    }

    [Fact]
    public async Task APlayerCanChangeTheirPickWhileOthersAreThinking()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Sashimi), Card("a3", SushiType.NigiriEgg)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Sashimi), Card("b3", SushiType.Dumpling)));

        await _sut.HandleAction(room, Pick("a1"), "p1");
        await _sut.HandleAction(room, Pick("a2"), "p1");
        (await _sut.HandleAction(room, Pick("a2"), "p1")).Should().BeFalse("the same pick again changes nothing");
        state.PlayerStates["p1"].SelectedCardId.Should().Be("a2");

        await _sut.HandleAction(room, Pick("b1"), "p2");
        state.PlayerStates["p1"].Tableau.Select(c => c.Id).Should().Equal("a2");
    }

    [Fact]
    public async Task ACardThatIsNotInYourHandIsRefused()
    {
        var room = PlayingRoom("p1", "p2");
        StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Tempura)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Tempura)));

        (await _sut.HandleAction(room, Pick("b1"), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Pick("a1"), "stranger")).Should().BeFalse();
    }

    [Fact]
    public async Task MovesAreIgnoredOutsideAGame()
    {
        var room = PlayingRoom("p1");
        StateFor(room, Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Tempura)));

        room.State = GameState.Lobby;
        (await _sut.HandleAction(room, Pick("a1"), "p1")).Should().BeFalse();
        room.State = GameState.Playing;
        room.IsPaused = true;
        (await _sut.HandleAction(room, Pick("a1"), "p1")).Should().BeFalse();
    }

    [Fact]
    public async Task TheLastCardIsPlayedForEveryoneAndTheRoundIsScored()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Tempura)),
            Seat("p2", Card("b1", SushiType.Sashimi), Card("b2", SushiType.Sashimi)));

        await _sut.HandleAction(room, Pick("a1"), "p1");
        await _sut.HandleAction(room, Pick("b1"), "p2");

        state.IsRoundOver.Should().BeTrue();
        state.PlayerStates["p1"].Tableau.Select(c => c.Id).Should().BeEquivalentTo("a1", "b2");
        state.PlayerStates["p2"].Tableau.Select(c => c.Id).Should().BeEquivalentTo("b1", "a2");
        state.PlayerStates.Values.Should().OnlyContain(p => p.Hand.Count == 0);
    }

    // ---- Chopsticks ----

    [Fact]
    public async Task Chopsticks_TakeTwoDishesAndGoBackIntoThePassedHand()
    {
        var room = PlayingRoom("p1", "p2");
        var chopsticks = Card("chop", SushiType.Chopsticks);
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Wasabi), Card("a2", SushiType.NigiriSquid), Card("a3", SushiType.Tempura), Card("a4", SushiType.Tempura)),
            Seat("p2", Card("b1", SushiType.Dumpling), Card("b2", SushiType.Dumpling), Card("b3", SushiType.Dumpling), Card("b4", SushiType.Dumpling)));
        state.PlayerStates["p1"].Tableau.Add(chopsticks);

        (await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p1")).Should().BeTrue();
        await _sut.HandleAction(room, Pick("a1"), "p1");
        state.PlayerStates["p1"].HasSelected.Should().BeFalse("one more pick to go");
        await _sut.HandleAction(room, Pick("a2"), "p1");
        state.PlayerStates["p1"].HasSelected.Should().BeTrue();
        await _sut.HandleAction(room, Pick("b1"), "p2");

        var p1 = state.PlayerStates["p1"];
        p1.Tableau.Select(c => c.Id).Should().Equal("a1", "a2");
        // p1's leftover hand (with the chopsticks) went to p2.
        state.PlayerStates["p2"].Hand.Select(c => c.Id).Should().BeEquivalentTo("a3", "a4", "chop");
        p1.IsUsingChopsticks.Should().BeFalse();
    }

    [Fact]
    public async Task Chopsticks_TappingAPickedCardPutsItBack()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Sashimi), Card("a3", SushiType.Dumpling)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Sashimi), Card("b3", SushiType.Dumpling)));
        state.PlayerStates["p1"].Tableau.Add(Card("chop", SushiType.Chopsticks));

        await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p1");
        await _sut.HandleAction(room, Pick("a1"), "p1");
        await _sut.HandleAction(room, Pick("a1"), "p1");

        state.PlayerStates["p1"].SelectedCardId.Should().BeNull();
        state.PlayerStates["p1"].HasSelected.Should().BeFalse();
    }

    [Fact]
    public async Task Chopsticks_SwitchingOffKeepsTheFirstPick()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Sashimi), Card("a3", SushiType.Dumpling)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Sashimi), Card("b3", SushiType.Dumpling)));
        state.PlayerStates["p1"].Tableau.Add(Card("chop", SushiType.Chopsticks));

        await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p1");
        await _sut.HandleAction(room, Pick("a2"), "p1");
        await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p1");

        state.PlayerStates["p1"].IsUsingChopsticks.Should().BeFalse();
        state.PlayerStates["p1"].SelectedCardId.Should().Be("a2");
        state.PlayerStates["p1"].HasSelected.Should().BeTrue();
    }

    [Fact]
    public async Task Chopsticks_NeedChopsticksOnYourPlateAndTwoCardsInHand()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Tempura)),
            Seat("p2", Card("b1", SushiType.Tempura)));
        state.PlayerStates["p2"].Tableau.Add(Card("chop", SushiType.Chopsticks));

        (await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Act(SushiTrainGameService.ToggleChopsticksAction), "p2")).Should().BeFalse();
    }

    // ---- Away players ----

    [Fact]
    public async Task PickForAway_WaitsUntilEveryoneStillHereHasPicked()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        room.Players[2].IsConnected = false;
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Tempura), Card("a2", SushiType.Tempura), Card("a3", SushiType.Tempura)),
            Seat("p2", Card("b1", SushiType.Tempura), Card("b2", SushiType.Tempura), Card("b3", SushiType.Tempura)),
            Seat("p3", Card("c1", SushiType.Tempura), Card("c2", SushiType.Tempura), Card("c3", SushiType.Tempura)));

        await _sut.HandleAction(room, Pick("a1"), "p1");
        (await _sut.HandleAction(room, Act(SushiTrainGameService.PickForAwayAction), "p1")).Should().BeFalse("p2 is still choosing");

        await _sut.HandleAction(room, Pick("b1"), "p2");
        (await _sut.HandleAction(room, Act(SushiTrainGameService.PickForAwayAction), "p1")).Should().BeTrue();

        state.PlayerStates["p3"].Tableau.Should().HaveCount(1);
        state.PlayerStates.Values.Should().OnlyContain(p => p.Hand.Count == 2);
    }

    // ---- Scoring ----

    [Fact]
    public async Task Scoring_CountsSetsDumplingsAndWasabiNigiri()
    {
        var room = PlayingRoom("p1");
        var state = StateFor(room, Seat("p1", Card("last", SushiType.Dumpling)));
        var p = state.PlayerStates["p1"];
        p.Tableau.AddRange(new[]
        {
            Card("t1", SushiType.Tempura), Card("t2", SushiType.Tempura), Card("t3", SushiType.Tempura),      // 5
            Card("s1", SushiType.Sashimi), Card("s2", SushiType.Sashimi), Card("s3", SushiType.Sashimi),      // 10
            Card("d1", SushiType.Dumpling),                                                                   // + last = 3
            Card("e1", SushiType.NigiriEgg),                                                                  // 1, before the wasabi
            Card("w1", SushiType.Wasabi), Card("n1", SushiType.NigiriSalmon),                                 // 6
            Card("n2", SushiType.NigiriSquid)                                                                 // 3
        });

        await _sut.HandleAction(room, Pick("last"), "p1");
        await _sut.CalculateScores(room);

        p.RoundScore.Should().Be(5 + 10 + 3 + 1 + 6 + 3);
        room.RoundScores["p1"].Should().Be(28);
        p.TotalScore.Should().Be(28);
        room.Players[0].Score.Should().Be(28);
        p.LastRoundLines.Should().ContainEquivalentOf(new SushiScoreLine { Label = "Tempura x3", Points = 5 });
        p.LastRoundLines.Should().ContainEquivalentOf(new SushiScoreLine { Label = "Nigiri x3", Points = 10 });
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 6)]
    [InlineData(4, 10)]
    [InlineData(5, 15)]
    [InlineData(8, 15)]
    public void Dumplings_ScoreOnTheirScale(int count, int points)
    {
        SushiTrainGameService.ScoreDumplings(count).Should().Be(points);
    }

    [Fact]
    public async Task Maki_MostScoresSixAndSecondScoresThree()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        var state = StateFor(room,
            Seat("p1", Card("c1", SushiType.NigiriEgg)),
            Seat("p2", Card("c2", SushiType.NigiriEgg)),
            Seat("p3", Card("c3", SushiType.NigiriEgg)));
        state.PlayerStates["p1"].Tableau.Add(Card("m1", SushiType.Maki2));
        state.PlayerStates["p2"].Tableau.Add(Card("m2", SushiType.Maki1));

        await _sut.HandleAction(room, Pick("c1"), "p1");
        await _sut.HandleAction(room, Pick("c2"), "p2");
        await _sut.HandleAction(room, Pick("c3"), "p3");

        room.RoundScores["p1"].Should().Be(7);
        room.RoundScores["p2"].Should().Be(4);
        room.RoundScores["p3"].Should().Be(1);
    }

    [Fact]
    public async Task Maki_ATieForFirstSplitsSixAndSkipsSecond()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        var state = StateFor(room,
            Seat("p1", Card("c1", SushiType.Maki3)),
            Seat("p2", Card("c2", SushiType.Maki3)),
            Seat("p3", Card("c3", SushiType.Maki1)));

        await _sut.HandleAction(room, Pick("c1"), "p1");
        await _sut.HandleAction(room, Pick("c2"), "p2");
        await _sut.HandleAction(room, Pick("c3"), "p3");

        state.PlayerStates["p1"].RoundScore.Should().Be(3);
        state.PlayerStates["p2"].RoundScore.Should().Be(3);
        state.PlayerStates["p3"].RoundScore.Should().Be(0);
    }

    [Fact]
    public async Task RoundRecap_WaitsForNextRound_ThenDealsAFreshHandAndKeepsPuddings()
    {
        var room = PlayingRoom("p1", "p2");
        var state = StateFor(room,
            Seat("p1", Card("a1", SushiType.Pudding)),
            Seat("p2", Card("b1", SushiType.Tempura)));
        state.Deck = SushiTrainGameService.CreateDeck();

        await _sut.HandleAction(room, Pick("a1"), "p1");
        await _sut.HandleAction(room, Pick("b1"), "p2");

        state.IsRoundOver.Should().BeTrue();
        state.Round.Should().Be(1);
        (await _sut.HandleAction(room, Pick("a1"), "p1")).Should().BeFalse("no picks during the recap");

        (await _sut.HandleAction(room, Act(SushiTrainGameService.NextRoundAction), "stranger")).Should().BeFalse();
        (await _sut.HandleAction(room, Act(SushiTrainGameService.NextRoundAction), "p2")).Should().BeTrue();

        state.Round.Should().Be(2);
        state.IsRoundOver.Should().BeFalse();
        state.PlayerStates.Values.Should().OnlyContain(p => p.Hand.Count == 10 && p.Tableau.Count == 0 && p.RoundScore == 0);
        state.PlayerStates["p1"].Puddings.Should().HaveCount(1);
    }

    [Fact]
    public async Task FinalRound_ScoresPuddingsOnceAndEndsTheGame()
    {
        var room = PlayingRoom("p1", "p2");
        var state = new SushiTrainState { Round = 3 };
        state.PlayerStates["p1"] = new SushiPlayerState
        {
            PlayerId = "p1", TotalScore = 10,
            Hand = new() { Card("last1", SushiType.NigiriEgg) },
            Puddings = new() { Card("pud", SushiType.Pudding) }
        };
        state.PlayerStates["p2"] = new SushiPlayerState
        {
            PlayerId = "p2", TotalScore = 10,
            Hand = new() { Card("last2", SushiType.NigiriEgg) }
        };
        room.GameData = state;

        Assert.True(_sut.SubmitSelection(room, "p1", "last1"));
        Assert.True(_sut.SubmitSelection(room, "p2", "last2"));
        RoomLifecyclePolicy.Normalize(room);

        Assert.Equal(ResultPhase.GameOver, room.ResultPhase);
        state.IsGameOver.Should().BeTrue();
        state.WinnerIds.Should().Equal("p1");
        state.PlayerStates["p1"].PuddingScore.Should().Be(6);
        state.PlayerStates["p2"].PuddingScore.Should().Be(0, "with two players nobody loses pudding points");
        Assert.Equal(17, room.Players[0].Score);
        Assert.Equal(11, room.Players[1].Score);
        await _sut.CalculateScores(room);
        await _sut.CalculateScores(room);
        Assert.Equal(17, room.Players[0].Score);
        Assert.Equal(11, room.Players[1].Score);
        (await _sut.HandleAction(room, Act(SushiTrainGameService.NextRoundAction), "p1")).Should().BeFalse();
    }

    [Fact]
    public async Task FinalRound_FewestPuddingsLoseSixWithThreeOrMorePlayers()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        var state = StateFor(room,
            Seat("p1", Card("c1", SushiType.Pudding)),
            Seat("p2", Card("c2", SushiType.Pudding)),
            Seat("p3", Card("c3", SushiType.Wasabi)));
        state.Round = 3;
        state.PlayerStates["p1"].Puddings.Add(Card("old", SushiType.Pudding));

        await _sut.HandleAction(room, Pick("c1"), "p1");
        await _sut.HandleAction(room, Pick("c2"), "p2");
        await _sut.HandleAction(room, Pick("c3"), "p3");

        state.PlayerStates["p1"].PuddingScore.Should().Be(6);
        state.PlayerStates["p2"].PuddingScore.Should().Be(0);
        state.PlayerStates["p3"].PuddingScore.Should().Be(-6);
        state.PlayerStates["p3"].TotalScore.Should().Be(-6);
    }

    [Fact]
    public async Task Winner_ATieOnPointsGoesToMorePuddings()
    {
        var room = PlayingRoom("p1", "p2", "p3");
        var state = StateFor(room,
            Seat("p1", Card("c1", SushiType.Pudding)),
            Seat("p2", Card("c2", SushiType.NigiriEgg)),
            Seat("p3", Card("c3", SushiType.Pudding)));
        state.Round = 3;
        state.PlayerStates["p1"].TotalScore = 4;
        state.PlayerStates["p1"].Puddings.Add(Card("old", SushiType.Pudding));
        state.PlayerStates["p2"].TotalScore = 9;
        state.PlayerStates["p3"].TotalScore = 10;

        await _sut.HandleAction(room, Pick("c1"), "p1");
        await _sut.HandleAction(room, Pick("c2"), "p2");
        await _sut.HandleAction(room, Pick("c3"), "p3");

        // p1: 4 + 6 for most puddings = 10 with 2. p3: 10 with 1. p2: 9 + 1 - 6 for fewest = 4.
        state.PlayerStates["p1"].TotalScore.Should().Be(10);
        state.PlayerStates["p3"].TotalScore.Should().Be(10);
        state.PlayerStates["p2"].TotalScore.Should().Be(4);
        state.WinnerIds.Should().Equal("p1");
    }

    [Fact]
    public async Task EndRound_ShouldSetStateToFinished()
    {
        var room = new Room { GameData = new SushiTrainState() };
        await _sut.EndRound(room);
        room.State.Should().Be(GameState.Finished);
    }
}
