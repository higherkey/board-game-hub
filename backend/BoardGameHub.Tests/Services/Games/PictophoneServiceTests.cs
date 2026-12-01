using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Xunit;

namespace BoardGameHub.Tests.Services.Games;

public class PictophoneServiceTests
{
    private const string Png = "data:image/png;base64,iVBORw0KGgo=";
    private DateTime _now = new(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);
    private readonly PictophoneService _sut;

    public PictophoneServiceTests()
    {
        _sut = new PictophoneService(NullLogger<PictophoneService>.Instance, () => _now);
    }

    private static Room NewRoom(int hands, bool withTable = false)
    {
        var room = new Room { Code = "PICT", State = GameState.Playing, GameType = GameType.Pictophone, Settings = new GameSettings { TimerDurationSeconds = 60 } };
        if (withTable) room.Players.Add(new Player { ConnectionId = "tv", Name = "TV", IsScreen = true, IsHost = true });
        for (var i = 1; i <= hands; i++)
            room.Players.Add(new Player { ConnectionId = $"p{i}", Name = $"Player {i}", IsHost = !withTable && i == 1 });
        return room;
    }

    private async Task<PictophoneState> Start(Room room)
    {
        await _sut.StartRound(room, room.Settings);
        return (PictophoneState)room.GameData!;
    }

    private static GameAction Act(string type, object? payload = null) =>
        new(type, payload == null ? null : JsonSerializer.SerializeToElement(payload));

    /// <summary>Everyone hands in a page that names its author and the round.</summary>
    private async Task PlayPhase(Room room, PictophoneState state)
    {
        var phase = state.Phase;
        foreach (var id in state.SeatOrder.ToList())
        {
            var content = phase == PictophonePhase.Drawing ? Png : $"{id} round {state.RoundIndex}";
            (await _sut.SubmitPage(room, id, content)).Should().BeTrue();
        }
    }

    private async Task PlayToReveal(Room room, PictophoneState state)
    {
        while (state.Phase is PictophonePhase.Prompting or PictophonePhase.Drawing or PictophonePhase.Guessing)
            await PlayPhase(room, state);
    }

    [Fact]
    public async Task StartRound_SeatsOnlyHands_AndWritesPromptsFirst()
    {
        var room = NewRoom(3, withTable: true);

        var state = await Start(room);

        state.SeatOrder.Should().Equal("p1", "p2", "p3");
        state.Books.Select(b => b.OwnerId).Should().Equal("p1", "p2", "p3");
        state.Phase.Should().Be(PictophonePhase.Prompting);
        state.TotalRounds.Should().Be(3);
        state.WriteSeconds.Should().Be(30);
        room.RoundEndTime.Should().Be(_now.AddSeconds(30));
    }

    [Fact]
    public async Task OddTable_PassesBooksOnEachPage_AndEndsOnAGuess()
    {
        var room = NewRoom(3);
        var state = await Start(room);

        await PlayPhase(room, state);
        state.Phase.Should().Be(PictophonePhase.Drawing);
        state.Books.Single(b => b.OwnerId == "p1").CurrentHolderId.Should().Be("p2");
        room.RoundEndTime.Should().Be(_now.AddSeconds(60));

        await PlayToReveal(room, state);

        state.Phase.Should().Be(PictophonePhase.Reveal);
        room.RoundEndTime.Should().BeNull();
        foreach (var book in state.Books)
        {
            book.Pages.Select(p => p.Type).Should().Equal(PictophonePageType.Text, PictophonePageType.Drawing, PictophonePageType.Text);
            book.Pages.Select(p => p.AuthorId).Should().OnlyHaveUniqueItems();
            book.Pages[0].AuthorId.Should().Be(book.OwnerId);
        }
    }

    [Fact]
    public async Task EvenTable_OwnerDrawsTheirOwnPrompt_SoTheBookStillEndsOnAGuess()
    {
        var room = NewRoom(4);
        var state = await Start(room);
        state.TotalRounds.Should().Be(5);

        await PlayPhase(room, state);
        state.Phase.Should().Be(PictophonePhase.Drawing);
        state.Books.Single(b => b.OwnerId == "p1").CurrentHolderId.Should().Be("p1");

        await PlayToReveal(room, state);

        foreach (var book in state.Books)
        {
            book.Pages.Should().HaveCount(5);
            book.Pages.Last().Type.Should().Be(PictophonePageType.Text);
            book.Pages[0].AuthorId.Should().Be(book.OwnerId);
            book.Pages[1].AuthorId.Should().Be(book.OwnerId);
            book.Pages.Skip(1).Select(p => p.AuthorId).Should().OnlyHaveUniqueItems();
        }
    }

    [Fact]
    public async Task SubmitPage_RefusesASecondPage_TheTable_AndBadDrawings()
    {
        var room = NewRoom(3, withTable: true);
        var state = await Start(room);

        (await _sut.SubmitPage(room, "tv", "I am the TV")).Should().BeFalse();
        (await _sut.SubmitPage(room, "p1", "A shy volcano")).Should().BeTrue();
        (await _sut.SubmitPage(room, "p1", "Changed my mind")).Should().BeFalse();
        await _sut.SubmitPage(room, "p2", "Robot butler");
        await _sut.SubmitPage(room, "p3", "   ");

        state.Books.Single(b => b.OwnerId == "p3").Pages.Single().Content.Should().Be(PictophoneService.NoAnswer);
        state.Phase.Should().Be(PictophonePhase.Drawing);
        (await _sut.SubmitPage(room, "p1", "not a picture")).Should().BeFalse();
        (await _sut.SubmitPage(room, "p1", Png)).Should().BeTrue();
    }

    [Fact]
    public async Task SubmitPage_TrimsLongWriting()
    {
        var room = NewRoom(3);
        var state = await Start(room);

        await _sut.SubmitPage(room, "p1", new string('a', 200));

        state.Books[0].Pages.Single().Content.Should().HaveLength(PictophoneService.MaxTextLength);
    }

    [Fact]
    public async Task Tick_WaitsForTheGrace_ThenHandsInDraftsAndBlanks()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await PlayPhase(room, state); // Now drawing.
        await _sut.HandleAction(room, Act("SUBMIT_DRAFT", new { content = Png }), "p2");
        await _sut.SubmitPage(room, "p1", Png);

        _now = room.RoundEndTime!.Value.AddSeconds(1);
        (await _sut.HandleAction(room, Act("TICK"), "p1")).Should().BeFalse();

        _now = room.RoundEndTime!.Value + PictophoneService.HandInGrace;
        (await _sut.HandleAction(room, Act("TICK"), "p1")).Should().BeTrue();

        state.Phase.Should().Be(PictophonePhase.Guessing);
        state.Books.Single(b => b.Pages[1].AuthorId == "p2").Pages[1].Content.Should().Be(Png);
        state.Books.Single(b => b.Pages[1].AuthorId == "p3").Pages[1].Content.Should().BeEmpty();
    }

    [Fact]
    public async Task Tick_DoesNothingWhilePaused()
    {
        var room = NewRoom(3);
        await Start(room);
        room.IsPaused = true;
        _now = room.RoundEndTime!.Value.AddMinutes(5);

        (await _sut.HandleAction(room, Act("TICK"), "p1")).Should().BeFalse();
    }

    [Fact]
    public async Task SubmitDraft_IsKeptOffTheWire()
    {
        var room = NewRoom(3);
        var state = await Start(room);

        (await _sut.HandleAction(room, Act("SUBMIT_DRAFT", new { content = "half a thought" }), "p1")).Should().BeFalse();

        state.Drafts["p1"].Should().Be("half a thought");
        var json = JsonSerializer.Serialize(state, RoomStateSerializer.GameOptions);
        json.Should().NotContain("half a thought");
    }

    [Fact]
    public async Task ForceNext_IsForTheHostOnly()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await _sut.HandleAction(room, Act("SUBMIT_DRAFT", new { content = "Dragon at the dentist" }), "p3");

        (await _sut.HandleAction(room, Act("FORCE_NEXT_PHASE"), "p2")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("FORCE_NEXT_PHASE"), "p1")).Should().BeTrue();

        state.Phase.Should().Be(PictophonePhase.Drawing);
        state.Books.Single(b => b.OwnerId == "p3").Pages.Single().Content.Should().Be("Dragon at the dentist");
        state.Books.Single(b => b.OwnerId == "p2").Pages.Single().Content.Should().Be(PictophoneService.NoAnswer);
    }

    [Fact]
    public async Task Reveal_StepsThroughEveryPage_ThenTheHostFinishes()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await PlayToReveal(room, state);

        (await _sut.HandleAction(room, Act("REVEAL_NEXT"), "p2")).Should().BeFalse();
        var steps = 0;
        while (await _sut.HandleAction(room, Act("REVEAL_NEXT"), "p1")) steps++;
        steps.Should().Be(8); // Nine pages in all, the first shows straight away.
        state.ShowcaseBookIndex.Should().Be(2);
        state.ShowcasePageIndex.Should().Be(2);

        (await _sut.HandleAction(room, Act("REVEAL_PREVIOUS"), "p1")).Should().BeTrue();
        state.ShowcasePageIndex.Should().Be(1);

        (await _sut.HandleAction(room, Act("FINISH"), "p2")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("FINISH"), "p1")).Should().BeTrue();
        state.Phase.Should().Be(PictophonePhase.GameOver);

        RoomLifecyclePolicy.Normalize(room);
        room.State.Should().Be(GameState.Finished);
        room.ResultPhase.Should().Be(ResultPhase.GameOver);
    }

    [Fact]
    public async Task Stars_ScoreForTheAuthor_ToggleOff_AndSkipYourOwnPages()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await PlayToReveal(room, state);
        var star = new { bookIndex = 0, pageIndex = 0 }; // p1's own prompt.

        (await _sut.HandleAction(room, Act("STAR_PAGE", star), "p1")).Should().BeFalse();
        (await _sut.HandleAction(room, Act("STAR_PAGE", new { bookIndex = 0, pageIndex = 1 }), "p2")).Should().BeFalse("that page hasn't been shown yet");
        (await _sut.HandleAction(room, Act("STAR_PAGE", star), "p2")).Should().BeTrue();
        (await _sut.HandleAction(room, Act("STAR_PAGE", star), "p3")).Should().BeTrue();

        state.Scores["p1"].Should().Be(2);
        room.Players.Single(p => p.ConnectionId == "p1").Score.Should().Be(2);
        room.RoundScores["p1"].Should().Be(2);

        (await _sut.HandleAction(room, Act("STAR_PAGE", star), "p3")).Should().BeTrue();
        state.Scores["p1"].Should().Be(1);
    }

    [Fact]
    public async Task EndRound_JumpsToTheBooks_ThenEndsTheGame()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await PlayPhase(room, state);
        await _sut.SubmitPage(room, "p1", Png);

        await _sut.EndRound(room);

        state.Phase.Should().Be(PictophonePhase.Reveal);
        state.Books.Should().OnlyContain(b => b.Pages.Count == 2);
        RoomLifecyclePolicy.Normalize(room);
        room.State.Should().Be(GameState.Playing);

        await _sut.EndRound(room);
        state.Phase.Should().Be(PictophonePhase.GameOver);
    }

    [Fact]
    public async Task Rebind_KeepsTheSeatAndTheBook()
    {
        var room = NewRoom(3);
        var state = await Start(room);
        await PlayPhase(room, state);

        _sut.RebindPlayer(room, "p2", "p2-new");

        state.SeatOrder.Should().Equal("p1", "p2-new", "p3");
        state.Books.Single(b => b.OwnerId == "p1").CurrentHolderId.Should().Be("p2-new");
        state.Books.Single(b => b.OwnerId == "p2-new").Pages[0].AuthorId.Should().Be("p2-new");
        state.Names.Should().ContainKey("p2-new");
        (await _sut.SubmitPage(room, "p2-new", Png)).Should().BeTrue();
    }

    [Fact]
    public async Task HandleAction_SubmitPage_Works()
    {
        var room = NewRoom(3);
        await Start(room);

        var result = await _sut.HandleAction(room, Act("SUBMIT_PAGE", new { content = "My Prompt" }), "p1");

        result.Should().BeTrue();
    }
}
