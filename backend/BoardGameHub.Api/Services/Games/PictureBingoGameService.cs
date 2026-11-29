using System.Text.Json;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services.Games;

/// <summary>
/// Server-authoritative Picture Bingo. RoomService owns the state lock.
/// The Table (or, with no Table, one Hand) asks for each call when the server's NextCallAt passes;
/// the server decides what is called, whether a mark counts, and who got bingo.
/// </summary>
public class PictureBingoGameService : BaseGameService<PictureBingoState>
{
    public const int CardSize = 4;
    public const int CardSquares = CardSize * CardSize;
    public const int BingoPoints = 5;
    public const int StarPoints = 1;
    public const int MaxBuddyNameLength = 20;

    public static readonly TimeSpan FirstCallDelay = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan CallInterval = TimeSpan.FromSeconds(8);
    /// <summary>The picture comes into focus over about five seconds; a mark inside this window earns a star.</summary>
    public static readonly TimeSpan StarWindow = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan OopsLock = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan TieGrace = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan RoundBreak = TimeSpan.FromSeconds(8);
    /// <summary>Device clocks drift; a request this early still counts as on time.</summary>
    public static readonly TimeSpan EarlyTolerance = TimeSpan.FromMilliseconds(750);

    /// <summary>One shape per round, in order.</summary>
    public static readonly string[] Shapes = ["Line", "Corners", "BigX"];

    /// <summary>Animals and foods. The ids match the pictures in the frontend's picture-bingo.models.ts.</summary>
    public static readonly string[] Pictures =
    [
        "dog", "cat", "cow", "pig", "frog", "monkey", "lion", "tiger", "bear", "panda",
        "bunny", "fox", "chicken", "penguin", "elephant", "giraffe", "turtle", "octopus", "butterfly", "bee",
        "apple", "banana", "strawberry", "watermelon", "grapes", "carrot", "pizza", "cheese", "cookie", "icecream"
    ];

    private static readonly int[][] Lines = BuildLines();
    private static readonly int[] Corners = [0, CardSize - 1, CardSquares - CardSize, CardSquares - 1];
    private static readonly int[] BigX = Enumerable.Range(0, CardSize)
        .SelectMany(i => new[] { i * CardSize + i, i * CardSize + (CardSize - 1 - i) }).Distinct().ToArray();

    public TimeProvider Clock { get; init; } = TimeProvider.System;
    public Random Rng { get; init; } = Random.Shared;

    public override GameType GameType => GameType.PictureBingo;

    private DateTime Now => Clock.GetUtcNow().UtcDateTime;

    public override Task StartRound(Room room, GameSettings settings)
    {
        var state = new PictureBingoState { TotalRounds = Shapes.Length, Shape = Shapes[0] };
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            Deal(state, player.ConnectionId, player.Name);
            player.Score = 0;
        }
        state.NextCallAt = Now + FirstCallDelay;
        state.LastEvent = "Get ready for the first picture!";
        room.GameData = state;
        room.RoundScores.Clear();
        // One whole match is one platform round; the three shape rounds are managed here.
        settings.TotalRounds = 1;
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing || room.IsPaused || state.Phase == "GameOver")
            return Task.FromResult(false);

        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (player == null) return Task.FromResult(false);

        var accepted = action.Type switch
        {
            "NEXT_CALL" => NextCall(state, action.Payload),
            "NEXT_ROUND" => NextRound(room, state, action.Payload),
            "MARK" => !player.IsScreen && Mark(room, state, connectionId, action.Payload),
            "SET_BUDDY" => !player.IsScreen && SetBuddy(state, connectionId, action.Payload),
            "JOIN" => !player.IsScreen && Join(state, player),
            _ => false
        };
        return Task.FromResult(accepted);
    }

    private bool NextCall(PictureBingoState state, JsonElement? payload)
    {
        var now = Now;
        if (state.Phase != "Calling" || !TryInt(payload, "callNumber", out var callNumber) ||
            callNumber != state.CallNumber || now < state.NextCallAt - EarlyTolerance)
            return false;

        var called = state.Calls.ToHashSet();
        // Prefer pictures someone can still mark, so no call is wasted.
        var wanted = state.Cards.Values
            .SelectMany(c => c.Pictures.Where((_, i) => !c.Marked[i]))
            .Where(p => !called.Contains(p)).Distinct().ToList();
        if (wanted.Count == 0) wanted = Pictures.Where(p => !called.Contains(p)).ToList();
        if (wanted.Count == 0)
        {
            EndRound(state, now, "Every picture has been called.");
            return true;
        }

        var picture = wanted[Rng.Next(wanted.Count)];
        state.Calls.Add(picture);
        state.CallNumber++;
        state.CurrentCall = picture;
        state.CalledAt = now;
        state.NextCallAt = now + CallInterval;
        // Golden calls are a treat: not in the first few calls, and never two close together.
        state.CurrentCallGolden = state.CallNumber >= 4 && state.CallNumber - state.LastGoldenCallNumber > 3 && Rng.Next(6) == 0;
        if (state.CurrentCallGolden) state.LastGoldenCallNumber = state.CallNumber;
        state.LastEvent = state.CurrentCallGolden ? $"Golden {picture}!" : string.Empty;
        return true;
    }

    private bool NextRound(Room room, PictureBingoState state, JsonElement? payload)
    {
        if (state.Phase != "RoundOver" || !TryInt(payload, "round", out var round) || round != state.Round ||
            Now < state.NextRoundAt - EarlyTolerance)
            return false;

        if (state.Round >= state.TotalRounds)
        {
            state.Phase = "GameOver";
            var best = state.Cards.Values.Select(c => c.Score).DefaultIfEmpty(0).Max();
            state.WinnerIds = state.PlayerOrder.Where(id => state.Cards[id].Score == best).ToList();
            state.LastEvent = string.Empty;
            room.State = GameState.Finished;
            room.RoundEndTime = null;
            return true;
        }

        state.Round++;
        state.Shape = Shapes[state.Round - 1];
        state.Phase = "Calling";
        state.Calls = new List<string>();
        state.CallNumber = 0;
        state.CurrentCall = string.Empty;
        state.CurrentCallGolden = false;
        state.LastGoldenCallNumber = 0;
        state.RoundWinnerIds = new List<string>();
        state.NextCallAt = Now + FirstCallDelay;
        state.LastEvent = "New cards! Get ready.";
        foreach (var card in state.Cards.Values)
        {
            var fresh = NewCard();
            card.Pictures = fresh.Pictures;
            card.Marked = fresh.Marked;
            card.WildMarks = 0;
            card.OopsUntil = default;
        }
        return true;
    }

    private bool Mark(Room room, PictureBingoState state, string connectionId, JsonElement? payload)
    {
        var now = Now;
        if (!state.Cards.TryGetValue(connectionId, out var card) || !TryInt(payload, "index", out var index) ||
            index is < 0 or >= CardSquares || card.Marked[index] || now < card.OopsUntil)
            return false;
        // After a bingo, only a card that can still tie on this call may keep marking.
        if (state.Phase == "RoundOver" && (now > state.TieGraceUntil || state.RoundWinnerIds.Contains(connectionId)))
            return false;

        var picture = card.Pictures[index];
        if (state.Calls.Contains(picture))
        {
            card.Marked[index] = true;
            if (picture == state.CurrentCall)
            {
                if (now - state.CalledAt <= StarWindow) card.Stars++;
                if (state.CurrentCallGolden) card.WildMarks++;
            }
        }
        else if (card.WildMarks > 0)
        {
            card.WildMarks--;
            card.Marked[index] = true;
        }
        else
        {
            // Not called yet: a short lock stops tapping everything to fish for stars.
            card.OopsUntil = now + OopsLock;
            return true;
        }

        if (IsComplete(card.Marked, state.Shape) && !state.RoundWinnerIds.Contains(connectionId))
        {
            card.Bingos++;
            state.RoundWinnerIds.Add(connectionId);
            if (state.Phase == "Calling") EndRound(state, now, string.Empty);
            state.LastEvent = $"Bingo for {string.Join(" and ", state.RoundWinnerIds.Select(id => DisplayName(state.Cards[id])))}!";
        }
        UpdateScore(card);
        SyncScores(room, state);
        return true;
    }

    private static void EndRound(PictureBingoState state, DateTime now, string message)
    {
        state.Phase = "RoundOver";
        state.TieGraceUntil = now + TieGrace;
        state.NextRoundAt = now + RoundBreak;
        state.LastEvent = message;
    }

    private static bool SetBuddy(PictureBingoState state, string connectionId, JsonElement? payload)
    {
        if (!state.Cards.TryGetValue(connectionId, out var card) ||
            payload is not { ValueKind: JsonValueKind.Object } element ||
            !element.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            return false;
        var name = string.Join(' ', (nameElement.GetString() ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > MaxBuddyNameLength) name = name[..MaxBuddyNameLength].TrimEnd();
        if (name == card.BuddyName) return false;
        card.BuddyName = name;
        return true;
    }

    private bool Join(PictureBingoState state, Player player)
    {
        // Late arrivals get a card of their own and play from the next call.
        if (state.Cards.ContainsKey(player.ConnectionId)) return false;
        Deal(state, player.ConnectionId, player.Name);
        return true;
    }

    private void Deal(PictureBingoState state, string connectionId, string name)
    {
        var card = NewCard();
        card.PlayerName = name;
        state.Cards[connectionId] = card;
        state.PlayerOrder.Add(connectionId);
    }

    private PictureBingoCard NewCard()
    {
        var pictures = Pictures.ToArray();
        Rng.Shuffle(pictures);
        return new PictureBingoCard
        {
            Pictures = pictures.Take(CardSquares).ToList(),
            Marked = Enumerable.Repeat(false, CardSquares).ToList()
        };
    }

    /// <summary>The squares that make the shape. A Line is any one row, column or diagonal.</summary>
    public static bool IsComplete(IReadOnlyList<bool> marked, string shape)
    {
        if (marked.Count != CardSquares) return false;
        return shape switch
        {
            "Line" => Lines.Any(line => line.All(i => marked[i])),
            "Corners" => Corners.All(i => marked[i]),
            "BigX" => BigX.All(i => marked[i]),
            _ => false
        };
    }

    public static string DisplayName(PictureBingoCard card) =>
        string.IsNullOrEmpty(card.BuddyName) ? card.PlayerName : $"{card.BuddyName} and {card.PlayerName}";

    private static int[][] BuildLines()
    {
        var lines = new List<int[]>();
        for (var r = 0; r < CardSize; r++) lines.Add(Enumerable.Range(0, CardSize).Select(c => r * CardSize + c).ToArray());
        for (var c = 0; c < CardSize; c++) lines.Add(Enumerable.Range(0, CardSize).Select(r => r * CardSize + c).ToArray());
        lines.Add(Enumerable.Range(0, CardSize).Select(i => i * CardSize + i).ToArray());
        lines.Add(Enumerable.Range(0, CardSize).Select(i => i * CardSize + (CardSize - 1 - i)).ToArray());
        return lines.ToArray();
    }

    private static bool TryInt(JsonElement? payload, string name, out int value)
    {
        value = 0;
        return payload is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var number) &&
            number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out value);
    }

    private static void UpdateScore(PictureBingoCard card) =>
        card.Score = card.Bingos * BingoPoints + card.Stars * StarPoints;

    private static void SyncScores(Room room, PictureBingoState state)
    {
        foreach (var (id, card) in state.Cards)
        {
            room.RoundScores[id] = card.Score;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score = card.Score;
        }
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    // The cards, not a timer or a generic end-round request, decide when the game is over.
    public override Task EndRound(Room room) => CalculateScores(room);

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null || !state.Cards.Remove(oldConnectionId, out var card)) return;
        state.Cards[newConnectionId] = card;
        string Swap(string id) => id == oldConnectionId ? newConnectionId : id;
        state.PlayerOrder = state.PlayerOrder.Select(Swap).ToList();
        state.RoundWinnerIds = state.RoundWinnerIds.Select(Swap).ToList();
        state.WinnerIds = state.WinnerIds.Select(Swap).ToList();
        if (room.RoundScores.Remove(oldConnectionId, out var score)) room.RoundScores[newConnectionId] = score;
    }
}
