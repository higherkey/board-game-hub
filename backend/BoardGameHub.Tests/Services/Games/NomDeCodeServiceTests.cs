using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using BoardGameHub.Api.Services.Games;
using FluentAssertions;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class NomDeCodeServiceTests
{
    private readonly NomDeCodeService _sut = new(new Random(11));

    private async Task<Room> Start(int players = 4, bool withScreen = true)
    {
        var room = new Room { State = GameState.Playing, GameType = GameType.NomDeCode, HostPlayerId = "p1" };
        if (withScreen) room.Players.Add(new Player { ConnectionId = "screen", Name = "Table", IsScreen = true });
        for (var i = 1; i <= players; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", IsHost = i == 1, Score = 5 });
        await _sut.StartRound(room, room.Settings);
        return room;
    }

    private static NomDeCodeState State(Room room) => (NomDeCodeState)room.GameData!;

    private Task<bool> Act(Room room, string type, string id, object? payload = null) =>
        _sut.HandleAction(room, new GameAction(type, JsonSerializer.SerializeToElement(payload ?? new { })), id);

    /// <summary>Fixed teams: p1 (spymaster) and p2 on Red, p3 (spymaster) and p4 on Blue, then the board is dealt.</summary>
    private async Task<Room> Playing()
    {
        var room = await Start();
        var state = State(room);
        state.Teams["p1"] = "Red";
        state.Teams["p2"] = "Red";
        state.Teams["p3"] = "Blue";
        state.Teams["p4"] = "Blue";
        state.RedSpymasterId = "p1";
        state.BlueSpymasterId = "p3";
        (await Act(room, "BEGIN", "p1")).Should().BeTrue();
        return room;
    }

    private static string Spymaster(NomDeCodeState state) => NomDeCodeService.SpymasterOf(state, state.CurrentTeam);
    private static string Agent(NomDeCodeState state) => state.CurrentTeam == "Red" ? "p2" : "p4";
    private static NomDeCodeCard Card(NomDeCodeState state, string type) => state.Grid.First(c => !c.IsRevealed && c.Type == type);

    /// <summary>A clue that can't clash with anything on the board.</summary>
    private Task<bool> Clue(Room room, int number = 2) =>
        Act(room, "GIVE_CLUE", Spymaster(State(room)), new { word = "Zzyzx", number });

    [Fact]
    public async Task StartRound_DealsBalancedTeams_WithASpymasterEach()
    {
        var room = await Start(players: 5);
        var state = State(room);

        state.Phase.Should().Be(NomDeCodePhase.Setup);
        state.PlayerOrder.Should().Equal("p1", "p2", "p3", "p4", "p5");
        state.Teams.Keys.Should().NotContain("screen");
        state.Teams.Values.Count(t => t == "Red").Should().Be(3);
        state.Teams.Values.Count(t => t == "Blue").Should().Be(2);
        state.Teams[state.RedSpymasterId].Should().Be("Red");
        state.Teams[state.BlueSpymasterId].Should().Be("Blue");
        state.Grid.Should().BeEmpty();
        room.Players.Where(p => !p.IsScreen).Should().OnlyContain(p => p.Score == 0);
        room.Settings.TimerDurationSeconds.Should().Be(0);
    }

    [Fact]
    public async Task JoinTeam_MovesThePlayer_AndKeepsASpymasterOnBothTeams()
    {
        var room = await Start();
        var state = State(room);
        var redSpy = state.RedSpymasterId;

        (await Act(room, "JOIN_TEAM", redSpy, new { team = "Blue" })).Should().BeTrue();

        state.Teams[redSpy].Should().Be("Blue");
        state.BlueSpymasterId.Should().NotBe(redSpy, "Blue already had a spymaster");
        state.RedSpymasterId.Should().NotBeEmpty().And.NotBe(redSpy);
        state.Teams[state.RedSpymasterId].Should().Be("Red");
        (await Act(room, "JOIN_TEAM", redSpy, new { team = "Blue" })).Should().BeFalse("they're already on Blue");
        (await Act(room, "JOIN_TEAM", redSpy, new { team = "Green" })).Should().BeFalse();
    }

    [Fact]
    public async Task BeSpymaster_TakesTheKeyInSetup()
    {
        var room = await Start();
        var state = State(room);
        var agent = state.PlayerOrder.First(id => id != state.RedSpymasterId && id != state.BlueSpymasterId);
        var team = state.Teams[agent];

        (await Act(room, "BE_SPYMASTER", agent)).Should().BeTrue();
        NomDeCodeService.SpymasterOf(state, team).Should().Be(agent);
    }

    [Fact]
    public async Task OnlyTheHost_CanShuffleOrBegin_AndOnlyWhenTeamsAreReady()
    {
        var room = await Start(players: 3);
        (await Act(room, "SHUFFLE_TEAMS", "p2")).Should().BeFalse();
        (await Act(room, "SHUFFLE_TEAMS", "p1")).Should().BeTrue();
        NomDeCodeService.SetupProblem(State(room)).Should().Contain("needs at least 2 players");
        (await Act(room, "BEGIN", "p1")).Should().BeFalse();

        room.Players.Add(new Player { ConnectionId = "p4", Name = "Player 4" });
        // The newcomer is seated on the smaller team at the next action.
        (await Act(room, "BEGIN", "p2")).Should().BeTrue("seating the newcomer changes the state");
        State(room).Phase.Should().Be(NomDeCodePhase.Setup, "only the host can begin");
        NomDeCodeService.SetupProblem(State(room)).Should().BeNull();
        (await Act(room, "BEGIN", "p1")).Should().BeTrue();
        State(room).Phase.Should().Be(NomDeCodePhase.ClueGiving);
    }

    [Fact]
    public async Task Begin_DealsTwentyFiveWords_NineEightSevenAndOne()
    {
        var room = await Playing();
        var state = State(room);
        var second = NomDeCodeService.Other(state.StartingTeam);

        state.Grid.Should().HaveCount(25);
        state.Grid.Select(c => c.Word).Should().OnlyHaveUniqueItems();
        state.Grid.Count(c => c.Type == state.StartingTeam).Should().Be(9);
        state.Grid.Count(c => c.Type == second).Should().Be(8);
        state.Grid.Count(c => c.Type == "Neutral").Should().Be(7);
        state.Grid.Count(c => c.Type == "Assassin").Should().Be(1);
        state.Grid.Should().OnlyContain(c => !c.IsRevealed);
        state.CurrentTeam.Should().Be(state.StartingTeam);
        (state.StartingTeam == "Red" ? state.RedTotal : state.BlueTotal).Should().Be(9);
    }

    [Fact]
    public async Task GiveClue_OnlyTheActiveSpymaster_WithOneWordNotOnTheBoard()
    {
        var room = await Playing();
        var state = State(room);
        var board = state.Grid[0].Word;

        (await Act(room, "GIVE_CLUE", Agent(state), new { word = "Zzyzx", number = 2 })).Should().BeFalse();
        (await Act(room, "GIVE_CLUE", NomDeCodeService.SpymasterOf(state, NomDeCodeService.Other(state.CurrentTeam)), new { word = "Zzyzx", number = 2 })).Should().BeFalse();
        (await Act(room, "GIVE_CLUE", Spymaster(state), new { word = "two words", number = 2 })).Should().BeFalse();
        (await Act(room, "GIVE_CLUE", Spymaster(state), new { word = board.ToUpperInvariant(), number = 2 })).Should().BeFalse();
        (await Act(room, "GIVE_CLUE", Spymaster(state), new { word = board + "s", number = 2 })).Should().BeFalse("it contains a board word");
        (await Act(room, "GIVE_CLUE", Spymaster(state), new { word = "Zzyzx", number = 0 })).Should().BeFalse();
        (await Act(room, "GIVE_CLUE", Spymaster(state), new { word = "Zzyzx", number = 10 })).Should().BeFalse();

        (await Clue(room, 2)).Should().BeTrue();
        state.Phase.Should().Be(NomDeCodePhase.Guessing);
        state.CurrentClue!.Word.Should().Be("Zzyzx");
        state.GuessesLeft.Should().Be(3, "a team may guess one more than the clue's number");
        state.Log.Should().ContainSingle().Which.Clue.Should().Be("Zzyzx");
    }

    [Fact]
    public void ClueProblem_AllowsHyphensAndApostrophes()
    {
        var state = new NomDeCodeState { Grid = { new NomDeCodeCard { Word = "Fire" } } };
        NomDeCodeService.ClueProblem(state, "Ice-cream").Should().BeNull();
        NomDeCodeService.ClueProblem(state, "Don't").Should().BeNull();
        NomDeCodeService.ClueProblem(state, "Firework").Should().Contain("Fire");
        NomDeCodeService.ClueProblem(state, "").Should().NotBeNull();
        NomDeCodeService.ClueProblem(state, "Ice cream").Should().Be("One word only");
    }

    [Fact]
    public async Task Point_TogglesASuggestion_ForAgentsOnTheActiveTeamOnly()
    {
        var room = await Playing();
        var state = State(room);
        await Clue(room);
        var card = state.Grid[3];

        (await Act(room, "POINT", Spymaster(state), new { cardId = card.Id })).Should().BeFalse("spymasters don't point");
        (await Act(room, "POINT", state.CurrentTeam == "Red" ? "p4" : "p2", new { cardId = card.Id })).Should().BeFalse();
        (await Act(room, "POINT", Agent(state), new { cardId = card.Id })).Should().BeTrue();
        state.Pointers[Agent(state)].Should().Be(card.Id);
        (await Act(room, "POINT", Agent(state), new { cardId = card.Id })).Should().BeTrue();
        state.Pointers.Should().NotContainKey(Agent(state));
    }

    [Fact]
    public async Task Guess_OwnAgent_KeepsTheTurn_UntilGuessesRunOut()
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        await Clue(room, 1);

        (await Act(room, "GUESS", Agent(state), new { cardId = Card(state, team).Id })).Should().BeTrue();
        state.CurrentTeam.Should().Be(team);
        state.Phase.Should().Be(NomDeCodePhase.Guessing);
        state.GuessesLeft.Should().Be(1);

        (await Act(room, "GUESS", Agent(state), new { cardId = Card(state, team).Id })).Should().BeTrue();
        state.CurrentTeam.Should().Be(NomDeCodeService.Other(team), "the bonus guess was the last one");
        state.Phase.Should().Be(NomDeCodePhase.ClueGiving);
        (team == "Red" ? state.RedFound : state.BlueFound).Should().Be(2);
        room.Players.First(p => p.ConnectionId == (team == "Red" ? "p2" : "p4")).Score.Should().Be(2);
        state.Log.Single().Guesses.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Neutral")]
    [InlineData("Other")]
    public async Task Guess_AWrongCard_EndsTheTurn(string kind)
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        await Clue(room, 3);
        var card = Card(state, kind == "Other" ? NomDeCodeService.Other(team) : kind);

        (await Act(room, "GUESS", Agent(state), new { cardId = card.Id })).Should().BeTrue();

        card.IsRevealed.Should().BeTrue();
        card.RevealedBy.Should().Be(team);
        state.CurrentTeam.Should().Be(NomDeCodeService.Other(team));
        state.Phase.Should().Be(NomDeCodePhase.ClueGiving);
        state.CurrentClue.Should().BeNull();
    }

    [Fact]
    public async Task Guess_TheAssassin_LosesTheGame()
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        await Clue(room);

        (await Act(room, "GUESS", Agent(state), new { cardId = Card(state, "Assassin").Id })).Should().BeTrue();

        state.Phase.Should().Be(NomDeCodePhase.GameOver);
        state.Winner.Should().Be(NomDeCodeService.Other(team));
        state.WinReason.Should().Be(NomDeCodeWin.Assassin);
        state.Grid.Should().OnlyContain(c => c.IsRevealed);
        room.State.Should().Be(GameState.Finished);
        room.ResultPhase.Should().Be(ResultPhase.GameOver);
        RoomLifecyclePolicy.GetState(room).Should().Be((GameState.Finished, ResultPhase.GameOver));
        var winner = room.Players.First(p => p.ConnectionId == (team == "Red" ? "p3" : "p1"));
        winner.Score.Should().Be(NomDeCodeService.WinBonus);
    }

    [Fact]
    public async Task FindingTheLastAgent_WinsForThatTeam_EvenOnTheOtherTeamsTurn()
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        var other = NomDeCodeService.Other(team);
        // Every other-team agent but one is already found.
        foreach (var card in state.Grid.Where(c => c.Type == other).Skip(1)) card.IsRevealed = true;
        await Clue(room);

        (await Act(room, "GUESS", Agent(state), new { cardId = Card(state, other).Id })).Should().BeTrue();

        state.Phase.Should().Be(NomDeCodePhase.GameOver);
        state.Winner.Should().Be(other);
        state.WinReason.Should().Be(NomDeCodeWin.AllFound);
    }

    [Fact]
    public async Task EndTurn_NeedsAtLeastOneGuess()
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        await Clue(room, 3);

        (await Act(room, "END_TURN", Agent(state))).Should().BeFalse();
        await Act(room, "GUESS", Agent(state), new { cardId = Card(state, team).Id });
        (await Act(room, "END_TURN", Agent(state))).Should().BeTrue();
        state.CurrentTeam.Should().Be(NomDeCodeService.Other(team));
    }

    [Fact]
    public async Task NothingHappens_WhilePaused_OrAfterTheGame()
    {
        var room = await Playing();
        room.IsPaused = true;
        (await Clue(room)).Should().BeFalse();
        room.IsPaused = false;
        State(room).Phase = NomDeCodePhase.GameOver;
        (await Clue(room)).Should().BeFalse();
    }

    [Fact]
    public async Task ALoneSpymaster_CanGuess_SoTheGameCanFinish()
    {
        var room = await Playing();
        var state = State(room);
        var team = state.CurrentTeam;
        var spymaster = Spymaster(state);
        await Clue(room);
        (await Act(room, "GUESS", spymaster, new { cardId = Card(state, team).Id })).Should().BeFalse();

        room.Players.First(p => p.ConnectionId == Agent(state)).IsConnected = false;
        (await Act(room, "GUESS", spymaster, new { cardId = Card(state, team).Id })).Should().BeTrue();
    }

    [Fact]
    public async Task ADroppedSpymaster_CanBeReplacedMidGame()
    {
        var room = await Playing();
        var state = State(room);
        var spymaster = Spymaster(state);
        var agent = Agent(state);

        (await Act(room, "BE_SPYMASTER", agent)).Should().BeFalse("their spymaster is still here");
        room.Players.First(p => p.ConnectionId == spymaster).IsConnected = false;
        (await Act(room, "BE_SPYMASTER", agent)).Should().BeTrue();
        Spymaster(state).Should().Be(agent);
    }

    [Fact]
    public async Task Reconcile_SeatsLateJoiners_AndDropsLeavers()
    {
        var room = await Playing();
        var state = State(room);
        room.Players.Add(new Player { ConnectionId = "p5", Name = "Player 5" });
        room.Players.RemoveAll(p => p.ConnectionId == "p3");

        (await Act(room, "PING", "p1")).Should().BeTrue();

        state.PlayerOrder.Should().Contain("p5").And.NotContain("p3");
        state.Teams["p5"].Should().Be("Blue", "Blue is the smaller team once p3 leaves");
        state.BlueSpymasterId.Should().Be("p5", "Blue's spymaster left, so the newcomer holds the key");
        state.Names.Should().NotContainKey("p3");
    }

    [Fact]
    public async Task RebindPlayer_MovesEveryReference()
    {
        var room = await Playing();
        var state = State(room);
        await Clue(room);
        var spymaster = Spymaster(state);
        await Act(room, "POINT", Agent(state), new { cardId = 0 });
        var agent = Agent(state);

        _sut.RebindPlayer(room, spymaster, "new-spy");
        _sut.RebindPlayer(room, agent, "new-agent");

        Spymaster(state).Should().Be("new-spy");
        state.CurrentClue!.GiverId.Should().Be("new-spy");
        state.Teams.Should().ContainKey("new-agent").And.NotContainKey(agent);
        state.Pointers.Should().ContainKey("new-agent");
        state.PlayerOrder.Should().Contain("new-spy");
    }

    [Fact]
    public async Task State_RoundTripsThroughJson()
    {
        var room = await Playing();
        await Clue(room);
        var json = JsonSerializer.SerializeToElement(room.GameData, RoomStateSerializer.GameOptions);

        var restored = (NomDeCodeState)_sut.DeserializeState(json);

        restored.Phase.Should().Be(NomDeCodePhase.Guessing);
        restored.Grid.Should().HaveCount(25);
        restored.CurrentClue!.Word.Should().Be("Zzyzx");
        restored.Teams.Should().BeEquivalentTo(State(room).Teams);
    }

    [Fact]
    public async Task EndRound_FinishesTheRoom()
    {
        var room = new Room { GameData = new NomDeCodeState() };
        await _sut.EndRound(room);
        room.State.Should().Be(GameState.Finished);
    }

    [Fact]
    public void WordList_HasPlentyOfUniqueSingleWords()
    {
        NomDeCodeWords.All.Count.Should().BeGreaterThan(300);
        NomDeCodeWords.All.Should().OnlyHaveUniqueItems(w => w.ToLowerInvariant());
        NomDeCodeWords.All.Should().OnlyContain(w => !w.Contains(' '));
    }
}
