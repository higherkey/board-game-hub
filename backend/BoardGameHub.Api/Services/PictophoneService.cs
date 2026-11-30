using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Pictophone: telephone with drawings. Every Hand writes a prompt in their own book, then the books go
/// round the table, each player drawing the last sentence or writing what they think the last drawing shows.
/// With an even number of players each owner draws their own prompt first, so every book ends on a guess.
/// After the last page the host shows each book page by page, everyone stars their favourite pages,
/// and the author of each starred page scores a point.
/// The platform has no server-side timers: clients send TICK once a page's time is up, and the server fills
/// in anyone who still hasn't handed in a page. RoomService owns the state lock.
/// </summary>
public class PictophoneService : BaseGameService<PictophoneState>
{
    /// <summary>Time after the clock runs out for each phone to hand in its own page before the server fills it in.</summary>
    public static readonly TimeSpan HandInGrace = TimeSpan.FromSeconds(3);
    public const int DefaultDrawSeconds = 60;
    public const int ShortestWriteSeconds = 30;
    public const int MaxTextLength = 120;
    /// <summary>A drawing is a PNG data URL from the canvas. Anything bigger than this is refused.</summary>
    public const int MaxDrawingLength = 600_000;
    public const string NoAnswer = "(No answer)";

    private readonly ILogger<PictophoneService> _logger;
    private readonly Func<DateTime> _now;

    public override GameType GameType => GameType.Pictophone;

    public PictophoneService(ILogger<PictophoneService> logger) : this(logger, () => DateTime.UtcNow) { }

    internal PictophoneService(ILogger<PictophoneService> logger, Func<DateTime> now)
    {
        _logger = logger;
        _now = now;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting Pictophone in room {Code}", room.Code);
        var drawSeconds = settings.TimerDurationSeconds > 0 ? settings.TimerDurationSeconds : DefaultDrawSeconds;
        var state = new PictophoneState
        {
            DrawSeconds = drawSeconds,
            WriteSeconds = Math.Max(ShortestWriteSeconds, drawSeconds / 2)
        };

        // Only Hands play. A Table screen shows the game and holds no book.
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            state.SeatOrder.Add(player.ConnectionId);
            state.Names[player.ConnectionId] = player.Name;
            state.Books.Add(new PictophoneBook { OwnerId = player.ConnectionId, CurrentHolderId = player.ConnectionId });
            player.Score = 0;
        }

        var seats = state.SeatOrder.Count;
        // An even table draws its own prompt first, so every book still ends on a guess.
        state.TotalRounds = seats % 2 == 0 ? seats + 1 : seats;
        state.Phase = PictophonePhase.Prompting;
        room.GameData = state;
        room.RoundScores.Clear();
        SyncScores(room, state);
        StartPhaseClock(room, state);
        return Task.CompletedTask;
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The host's "End round". While pages are being made, hand in what everyone has and go straight to the books.
    /// During the showcase it ends the game.
    /// </summary>
    public override Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state == null) return Task.CompletedTask;
        if (IsMakingPages(state.Phase))
        {
            FillMissingPages(room, state);
            BeginReveal(room, state);
        }
        else if (state.Phase == PictophonePhase.Reveal)
        {
            Finish(room, state);
        }
        SyncScores(room, state);
        return Task.CompletedTask;
    }

    /// <summary>Hand in a page for the book this player holds. Returns true when it was taken.</summary>
    public Task<bool> SubmitPage(Room room, string playerId, string content)
    {
        var state = GetState(room);
        if (state == null || !IsMakingPages(state.Phase)) return Task.FromResult(false);
        if (!AddPage(state, playerId, content)) return Task.FromResult(false);
        if (state.SeatOrder.All(state.PendingNextPhase.Contains)) AdvancePhase(room, state);
        return Task.FromResult(true);
    }

    public override async Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null) return false;
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (player == null) return false;

        switch (action.Type)
        {
            case "SUBMIT_PAGE":
                return TryGetString(action, "content", out var content)
                    && await SubmitPage(room, connectionId, content);

            case "SUBMIT_DRAFT":
                // Kept so a page that is still in progress can be handed in when time runs out.
                if (!IsMakingPages(state.Phase) || !TryGetString(action, "content", out var draft)) return false;
                if (!state.SeatOrder.Contains(connectionId) || state.PendingNextPhase.Contains(connectionId)) return false;
                if (!IsAcceptable(state.Phase, draft)) return false;
                state.Drafts[connectionId] = draft;
                // Drafts never leave the server, so there is nothing to broadcast.
                return false;

            case "TICK":
                return Tick(room, state);

            case "FORCE_NEXT_PHASE":
                // The host moves on without waiting for everyone.
                if (!player.IsHost || !IsMakingPages(state.Phase)) return false;
                FillMissingPages(room, state);
                return true;

            case "REVEAL_NEXT":
                return player.IsHost && RevealNext(state);

            case "REVEAL_PREVIOUS":
                return player.IsHost && RevealPrevious(state);

            case "FINISH":
                if (!player.IsHost || state.Phase != PictophonePhase.Reveal) return false;
                Finish(room, state);
                return true;

            case "STAR_PAGE":
                return ToggleStar(room, state, action, connectionId);
        }

        return false;
    }

    public List<string> GetPromptSuggestions()
    {
        var suggestions = new List<string> {
            "A cat in a hat", "Rocket to the moon", "Dancing dinosaur",
            "Self-cooking spaghetti", "Underwater basket weaving", "Robot butler",
            "Ghost playing chess", "Squirrel with a jetpack", "Cloud with sunglasses",
            "Melting clock", "Garden of giant gummy bears", "Panda riding a unicycle",
            "Grandma on a skateboard", "A snowman at the beach", "Dragon at the dentist",
            "Pizza delivery by pigeon", "A shy volcano", "Octopus doing laundry"
        };
        return suggestions.OrderBy(_ => Random.Shared.Next()).Take(3).ToList();
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        state.SeatOrder.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        foreach (var book in state.Books)
        {
            if (book.OwnerId == oldConnectionId) book.OwnerId = newConnectionId;
            if (book.CurrentHolderId == oldConnectionId) book.CurrentHolderId = newConnectionId;
            foreach (var page in book.Pages)
            {
                if (page.AuthorId == oldConnectionId) page.AuthorId = newConnectionId;
                page.Stars.RebindItems(oldConnectionId, newConnectionId);
            }
        }

        state.PendingNextPhase.RebindSet(oldConnectionId, newConnectionId);
        state.Drafts.RebindKey(oldConnectionId, newConnectionId);
    }

    private static bool IsMakingPages(PictophonePhase phase) =>
        phase is PictophonePhase.Prompting or PictophonePhase.Drawing or PictophonePhase.Guessing;

    private static bool TryGetString(GameAction action, string name, out string value)
    {
        value = string.Empty;
        if (action.Payload is not { ValueKind: JsonValueKind.Object } payload) return false;
        if (!payload.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return false;
        value = prop.GetString() ?? string.Empty;
        return true;
    }

    /// <summary>Writing is short plain text. A drawing is an image data URL from the canvas, or empty when nothing was drawn.</summary>
    private static bool IsAcceptable(PictophonePhase phase, string content)
    {
        if (phase == PictophonePhase.Drawing)
            return content.Length == 0 || content.Length <= MaxDrawingLength && content.StartsWith("data:image/", StringComparison.Ordinal);
        return content.Length <= MaxTextLength * 4;
    }

    private static bool AddPage(PictophoneState state, string playerId, string content)
    {
        if (!state.SeatOrder.Contains(playerId) || state.PendingNextPhase.Contains(playerId)) return false;
        var book = state.Books.FirstOrDefault(b => b.CurrentHolderId == playerId);
        if (book == null) return false;

        var drawing = state.Phase == PictophonePhase.Drawing;
        if (!IsAcceptable(state.Phase, content)) return false;
        if (!drawing)
        {
            content = content.Trim();
            if (content.Length > MaxTextLength) content = content[..MaxTextLength];
            if (content.Length == 0) content = NoAnswer;
        }

        book.Pages.Add(new PictophonePage
        {
            AuthorId = playerId,
            Type = drawing ? PictophonePageType.Drawing : PictophonePageType.Text,
            Content = content
        });
        state.PendingNextPhase.Add(playerId);
        state.Drafts.Remove(playerId);
        return true;
    }

    /// <summary>Hand in a page for everyone who hasn't: their draft if there is one, otherwise a blank page.</summary>
    private void FillMissingPages(Room room, PictophoneState state)
    {
        var phase = state.Phase;
        foreach (var id in state.SeatOrder.Where(id => !state.PendingNextPhase.Contains(id)).ToList())
        {
            state.Drafts.TryGetValue(id, out var draft);
            var content = draft ?? (phase == PictophonePhase.Drawing ? string.Empty : NoAnswer);
            if (!AddPage(state, id, content)) AddPage(state, id, phase == PictophonePhase.Drawing ? string.Empty : NoAnswer);
        }
        if (state.Phase == phase && state.SeatOrder.All(state.PendingNextPhase.Contains)) AdvancePhase(room, state);
    }

    /// <summary>Once the clock and its grace have run out, hand in the stragglers' pages so a dropped phone can't stall the table.</summary>
    private bool Tick(Room room, PictophoneState state)
    {
        if (!IsMakingPages(state.Phase) || room.IsPaused || room.RoundEndTime is not { } ends) return false;
        if (_now() < ends + HandInGrace) return false;
        FillMissingPages(room, state);
        return true;
    }

    private void AdvancePhase(Room room, PictophoneState state)
    {
        state.PendingNextPhase.Clear();
        state.Drafts.Clear();
        state.RoundIndex++;

        if (state.RoundIndex >= state.TotalRounds)
        {
            BeginReveal(room, state);
            return;
        }

        var drawOwnPrompt = state.Phase == PictophonePhase.Prompting && state.SeatOrder.Count % 2 == 0;
        if (!drawOwnPrompt) PassBooks(state);
        state.Phase = state.Phase == PictophonePhase.Drawing ? PictophonePhase.Guessing : PictophonePhase.Drawing;
        StartPhaseClock(room, state);
    }

    /// <summary>Every book moves one seat on, in the order the table sat down.</summary>
    private static void PassBooks(PictophoneState state)
    {
        var seats = state.SeatOrder;
        foreach (var book in state.Books)
        {
            var seat = seats.IndexOf(book.CurrentHolderId);
            if (seat >= 0) book.CurrentHolderId = seats[(seat + 1) % seats.Count];
        }
    }

    private void StartPhaseClock(Room room, PictophoneState state)
    {
        var seconds = state.Phase == PictophonePhase.Drawing ? state.DrawSeconds : state.WriteSeconds;
        var now = _now();
        room.RoundStartTime = now;
        room.RoundEndTime = now.AddSeconds(seconds);
        room.TimeRemainingWhenPaused = room.IsPaused ? TimeSpan.FromSeconds(seconds) : null;
    }

    private static void BeginReveal(Room room, PictophoneState state)
    {
        state.Phase = PictophonePhase.Reveal;
        state.PendingNextPhase.Clear();
        state.Drafts.Clear();
        state.ShowcaseBookIndex = state.Books.Count > 0 ? 0 : -1;
        state.ShowcasePageIndex = state.Books.Count > 0 ? 0 : -1;
        room.RoundEndTime = null;
        room.TimeRemainingWhenPaused = null;
    }

    private static bool RevealNext(PictophoneState state)
    {
        if (state.Phase != PictophonePhase.Reveal || state.Books.Count == 0) return false;
        var book = state.Books[state.ShowcaseBookIndex];
        if (state.ShowcasePageIndex + 1 < book.Pages.Count)
        {
            state.ShowcasePageIndex++;
            return true;
        }
        if (state.ShowcaseBookIndex + 1 < state.Books.Count)
        {
            state.ShowcaseBookIndex++;
            state.ShowcasePageIndex = 0;
            return true;
        }
        // The last page of the last book is showing. The host finishes the game from here.
        return false;
    }

    private static bool RevealPrevious(PictophoneState state)
    {
        if (state.Phase != PictophonePhase.Reveal || state.Books.Count == 0) return false;
        if (state.ShowcasePageIndex > 0)
        {
            state.ShowcasePageIndex--;
            return true;
        }
        if (state.ShowcaseBookIndex > 0)
        {
            state.ShowcaseBookIndex--;
            state.ShowcasePageIndex = Math.Max(0, state.Books[state.ShowcaseBookIndex].Pages.Count - 1);
            return true;
        }
        return false;
    }

    /// <summary>Star or unstar a page that has been shown. Nobody stars their own page.</summary>
    private static bool ToggleStar(Room room, PictophoneState state, GameAction action, string connectionId)
    {
        if (state.Phase != PictophonePhase.Reveal || action.Payload is not { ValueKind: JsonValueKind.Object } payload) return false;
        if (!payload.TryGetProperty("bookIndex", out var b) || !b.TryGetInt32(out var bookIndex)) return false;
        if (!payload.TryGetProperty("pageIndex", out var p) || !p.TryGetInt32(out var pageIndex)) return false;
        if (bookIndex < 0 || bookIndex >= state.Books.Count) return false;
        // Only pages the showcase has reached can be starred.
        if (bookIndex > state.ShowcaseBookIndex) return false;
        var book = state.Books[bookIndex];
        if (pageIndex < 0 || pageIndex >= book.Pages.Count) return false;
        if (bookIndex == state.ShowcaseBookIndex && pageIndex > state.ShowcasePageIndex) return false;

        var page = book.Pages[pageIndex];
        if (page.AuthorId == connectionId) return false;
        if (!page.Stars.Remove(connectionId)) page.Stars.Add(connectionId);
        SyncScores(room, state);
        return true;
    }

    private static void Finish(Room room, PictophoneState state)
    {
        state.Phase = PictophonePhase.GameOver;
        room.RoundEndTime = null;
        room.TimeRemainingWhenPaused = null;
        SyncScores(room, state);
    }

    /// <summary>A point for every star on a page you made.</summary>
    private static void SyncScores(Room room, PictophoneState state)
    {
        var stars = state.SeatOrder.ToDictionary(id => id, _ => 0);
        foreach (var page in state.Books.SelectMany(b => b.Pages))
        {
            if (stars.ContainsKey(page.AuthorId)) stars[page.AuthorId] += page.Stars.Count;
        }
        state.Scores = stars;
        foreach (var (id, score) in stars)
        {
            room.RoundScores[id] = score;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score = score;
        }
    }
}

public class PictophoneState
{
    public PictophonePhase Phase { get; set; } = PictophonePhase.Lobby;
    /// <summary>Hands in the order books are passed. A Table screen has no seat.</summary>
    public List<string> SeatOrder { get; set; } = new();
    /// <summary>Names at the start of the game, so a page still shows its author if they leave.</summary>
    public Dictionary<string, string> Names { get; set; } = new();
    public List<PictophoneBook> Books { get; set; } = new();
    public HashSet<string> PendingNextPhase { get; set; } = new(); // Players who have handed in this phase's page
    /// <summary>Each player's page in progress. Server only: drafts can be whole drawings and nobody else needs them.</summary>
    [JsonIgnore]
    public Dictionary<string, string> Drafts { get; set; } = new();
    public int RoundIndex { get; set; } = 0;
    public int TotalRounds { get; set; }
    public int DrawSeconds { get; set; } = PictophoneService.DefaultDrawSeconds;
    public int WriteSeconds { get; set; } = PictophoneService.ShortestWriteSeconds;
    /// <summary>Stars each player's pages have earned.</summary>
    public Dictionary<string, int> Scores { get; set; } = new();

    // Reveal Showcase
    public int ShowcaseBookIndex { get; set; } = -1;
    public int ShowcasePageIndex { get; set; } = -1;
}

public class PictophoneBook
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string OwnerId { get; set; } = string.Empty;
    public string CurrentHolderId { get; set; } = string.Empty;
    public List<PictophonePage> Pages { get; set; } = new();
}

public class PictophonePage
{
    public PictophonePageType Type { get; set; }
    public string Content { get; set; } = string.Empty; // Text, or an image data URL (empty when nothing was drawn)
    public string AuthorId { get; set; } = string.Empty;
    public List<string> Stars { get; set; } = new(); // ConnectionIds of people who starred this
}

public enum PictophonePhase
{
    Lobby,
    Prompting,
    Drawing,
    Guessing,
    Reveal,
    GameOver
}

public enum PictophonePageType
{
    Text,
    Drawing
}
