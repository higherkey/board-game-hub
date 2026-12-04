using System.Globalization;
using System.Text;
using System.Text.Json;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services.Games;
using Microsoft.Extensions.Logging;

namespace BoardGameHub.Api.Services;

/// <summary>
/// One &amp; Only, server-authoritative. Each card: the guesser picks one of five words by number without seeing them,
/// everyone else writes one clue, matching clues cross each other out, the clue givers check the rest
/// (a host approves anything they cross out), and the guesser gets one guess.
/// A right guess scores a card for the team. A wrong guess loses the card and the next one; a pass loses only this one.
/// The whole stack is one platform round. RoomService owns the state lock.
/// </summary>
public class OneAndOnlyService : BaseGameService<OneAndOnlyState>
{
    public const int MaxClueLength = 24;
    public const int MaxGuessLength = 40;
    /// <summary>A clue this long or longer that sits inside the mystery word is a piece of it, so it is not allowed.</summary>
    public const int MinPartLength = 3;
    /// <summary>A drawn clue is a PNG data URL. SignalR drops frames over 32 KB by default, so the Hand shrinks drawings to fit.</summary>
    public const int MaxDrawingLength = 30_000;
    public const string DrawingPrefix = "data:image/png;base64,";

    private readonly ILogger<OneAndOnlyService> _logger;
    private readonly Random _random;

    public OneAndOnlyService(ILogger<OneAndOnlyService> logger) : this(logger, Random.Shared) { }

    internal OneAndOnlyService(ILogger<OneAndOnlyService> logger, Random random)
    {
        _logger = logger;
        _random = random;
    }

    public override GameType GameType => GameType.OneAndOnly;

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting One & Only in room {Code}", room.Code);
        var state = new OneAndOnlyState
        {
            // The room's Rounds setting is how many cards are in the stack.
            TotalCards = Math.Clamp(settings.TotalRounds, GameSettings.MinTotalRounds, GameSettings.MaxTotalRounds),
            DrawClues = settings.OneAndOnlyDrawClues
        };
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            state.PlayerOrder.Add(player.ConnectionId);
            state.Names[player.ConnectionId] = player.Name;
            player.Score = 0;
        }
        room.GameData = state;
        room.RoundScores.Clear();
        // Start with a random guesser, then go round the table.
        var first = state.PlayerOrder.Count == 0 ? null : state.PlayerOrder[_random.Next(state.PlayerOrder.Count)];
        DealCard(state, first);
        UpdateApprovers(room, state);
        SyncScores(room, state);
        // Nobody races a clock: the team talks it through.
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || action == null || room.State != GameState.Playing || room.IsPaused || state.Phase == OneAndOnlyPhase.GameOver)
            return Task.FromResult(false);

        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (player == null) return Task.FromResult(false);

        var changed = Reconcile(room, state);
        changed |= UpdateApprovers(room, state);
        var hand = !player.IsScreen && state.PlayerOrder.Contains(connectionId);
        var payload = action.Payload;
        changed |= action.Type switch
        {
            "PICK_WORD" => hand && PickWord(room, state, connectionId, ReadInt(payload, "number"), ReadInt(payload, "turn")),
            "SUBMIT_CLUE" => hand && SubmitClue(state, connectionId, ReadString(payload, "clue"), ReadString(payload, "drawing")),
            "STRIKE_CLUE" => hand && StrikeClue(state, connectionId, ReadString(payload, "playerId")),
            "REVIEW_STRIKE" => hand && ReviewStrike(state, connectionId, ReadString(payload, "playerId"), ReadBool(payload, "approve")),
            "SHOW_CLUES" => hand && ShowClues(state, connectionId),
            "SUBMIT_GUESS" => hand && SubmitGuess(state, connectionId, ReadString(payload, "guess"), ReadBool(payload, "isPass")),
            "SKIP_WORD" => SkipWord(room, state, ReadInt(payload, "turn")),
            "NEXT_WORD" => NextWord(room, state, ReadInt(payload, "turn")),
            // SYNC only lets the server catch up, for example when a clue giver drops out mid-card.
            _ => false
        };
        changed |= Advance(room, state);
        if (changed) SyncScores(room, state);
        return Task.FromResult(changed);
    }

    // ---- Actions ----

    /// <summary>
    /// The guesser picks a number without seeing the words. When the guesser has dropped out,
    /// any clue giver can pick at random for them so the game goes on.
    /// </summary>
    private bool PickWord(Room room, OneAndOnlyState state, string connectionId, int? number, int? turn)
    {
        if (state.Phase != OneAndOnlyPhase.Picking || turn != state.Turn || state.Options.Count == 0) return false;
        int pick;
        if (connectionId == state.GuesserId)
        {
            if (number is not int n || n < 1 || n > state.Options.Count) return false;
            pick = n;
        }
        else
        {
            if (IsConnectedHand(room, state.GuesserId)) return false;
            pick = _random.Next(state.Options.Count) + 1;
        }
        state.PickedNumber = pick;
        state.Word = state.Options[pick - 1];
        state.Phase = OneAndOnlyPhase.Writing;
        return true;
    }

    private bool SubmitClue(OneAndOnlyState state, string connectionId, string? raw, string? drawing)
    {
        if (state.Phase != OneAndOnlyPhase.Writing || connectionId == state.GuesserId) return false;
        // The card's clue style is fixed when the game starts: a drawing, or one typed word. Never both.
        var clue = state.DrawClues ? string.Empty : (raw ?? string.Empty).Trim();
        var art = state.DrawClues ? (drawing ?? string.Empty) : string.Empty;
        var valid = state.DrawClues ? IsDrawing(art) : ClueProblem(clue, state.Word) == null;
        if (!valid) return false;

        var existing = state.Clues.FirstOrDefault(c => c.PlayerId == connectionId);
        if (existing != null)
        {
            // A clue can be changed until the last one is in.
            if (existing.Text == clue && existing.Drawing == art) return false;
            existing.Text = clue;
            existing.Drawing = art;
        }
        else
        {
            state.Clues.Add(new OneAndOnlyClue { PlayerId = connectionId, Text = clue, Drawing = art });
        }
        // The list is replaced whole in patches, so a fresh copy keeps every screen in step.
        state.Clues = state.Clues.ToList();
        return true;
    }

    /// <summary>
    /// A host (or anyone, when no host is approving) crosses a clue out or back in directly.
    /// Other clue givers ask a host to cross it out, and can take the request back.
    /// </summary>
    private static bool StrikeClue(OneAndOnlyState state, string connectionId, string? playerId)
    {
        if (state.Phase != OneAndOnlyPhase.Checking || connectionId == state.GuesserId) return false;
        var clue = state.Clues.FirstOrDefault(c => c.PlayerId == playerId);
        // Matching clues are crossed out by the rules, not by a vote.
        if (clue == null || clue.Duplicate) return false;
        if (CanApprove(state, connectionId))
        {
            clue.StruckBy = string.IsNullOrEmpty(clue.StruckBy) ? connectionId : string.Empty;
            clue.ProposedBy = string.Empty;
        }
        else
        {
            if (!string.IsNullOrEmpty(clue.StruckBy)) return false;
            if (string.IsNullOrEmpty(clue.ProposedBy)) clue.ProposedBy = connectionId;
            else if (clue.ProposedBy == connectionId) clue.ProposedBy = string.Empty;
            else return false;
        }
        state.Clues = state.Clues.ToList();
        return true;
    }

    /// <summary>A host approves a request to cross a clue out, or keeps the clue in.</summary>
    private static bool ReviewStrike(OneAndOnlyState state, string connectionId, string? playerId, bool approve)
    {
        if (state.Phase != OneAndOnlyPhase.Checking || state.Approvers.Count == 0 || !state.Approvers.Contains(connectionId)) return false;
        var clue = state.Clues.FirstOrDefault(c => c.PlayerId == playerId);
        if (clue == null || string.IsNullOrEmpty(clue.ProposedBy)) return false;
        if (approve) clue.StruckBy = clue.ProposedBy;
        clue.ProposedBy = string.Empty;
        state.Clues = state.Clues.ToList();
        return true;
    }

    /// <summary>With a host approving, only a host shows the clues; requests still waiting keep their clue in.</summary>
    private static bool ShowClues(OneAndOnlyState state, string connectionId)
    {
        if (state.Phase != OneAndOnlyPhase.Checking || connectionId == state.GuesserId || !CanApprove(state, connectionId)) return false;
        foreach (var clue in state.Clues) clue.ProposedBy = string.Empty;
        state.Clues = state.Clues.ToList();
        state.Phase = OneAndOnlyPhase.Guessing;
        return true;
    }

    private static bool CanApprove(OneAndOnlyState state, string connectionId) =>
        state.Approvers.Count == 0 || state.Approvers.Contains(connectionId);

    private bool SubmitGuess(OneAndOnlyState state, string connectionId, string? raw, bool isPass)
    {
        if (state.Phase != OneAndOnlyPhase.Guessing || connectionId != state.GuesserId) return false;
        var guess = (raw ?? string.Empty).Trim();
        if (guess.Length > MaxGuessLength) guess = guess[..MaxGuessLength];
        if (!isPass && Key(guess).Length == 0) return false;

        if (isPass)
        {
            Resolve(state, string.Empty, OneAndOnlyResult.Passed);
        }
        else
        {
            Resolve(state, guess, SameWord(guess, state.Word) ? OneAndOnlyResult.Correct : OneAndOnlyResult.Wrong);
        }
        return true;
    }

    /// <summary>When the guesser has dropped out, anyone can pass the card for them so the game goes on.</summary>
    private static bool SkipWord(Room room, OneAndOnlyState state, int? turn)
    {
        if (state.Phase != OneAndOnlyPhase.Guessing || turn != state.Turn || IsConnectedHand(room, state.GuesserId)) return false;
        Resolve(state, string.Empty, OneAndOnlyResult.Passed);
        return true;
    }

    private bool NextWord(Room room, OneAndOnlyState state, int? turn)
    {
        if (state.Phase != OneAndOnlyPhase.Reveal || turn != state.Turn) return false;
        if (state.CardsUsed >= state.TotalCards)
        {
            state.Phase = OneAndOnlyPhase.GameOver;
            state.Approvers = new List<string>();
            // The stack, not the room's round count, decides when the game is over.
            room.State = GameState.Finished;
            room.ResultPhase = ResultPhase.GameOver;
            room.RoundEndTime = null;
            return true;
        }
        state.CardNumber = state.CardsUsed + 1;
        DealCard(state, NextGuesser(room, state));
        UpdateApprovers(room, state);
        return true;
    }

    private static void Resolve(OneAndOnlyState state, string guess, string result)
    {
        state.Guess = guess;
        state.Result = result;
        state.CardsUsed++;
        state.BurnedCard = false;
        switch (result)
        {
            case OneAndOnlyResult.Correct:
                state.Correct++;
                break;
            case OneAndOnlyResult.Passed:
                state.Passed++;
                break;
            default:
                state.Missed++;
                // A wrong guess costs the next card too, so passing is a real choice.
                if (state.CardsUsed < state.TotalCards)
                {
                    state.CardsUsed++;
                    state.Missed++;
                    state.BurnedCard = true;
                }
                break;
        }
        state.History.Add(new OneAndOnlyCardResult
        {
            Word = state.Word,
            GuesserId = state.GuesserId,
            Guess = guess,
            Result = result,
            CluesShown = state.Clues.Count(IsShown)
        });
        state.History = state.History.ToList();
        state.Phase = OneAndOnlyPhase.Reveal;
    }

    // ---- Flow ----

    /// <summary>Move on from writing once every clue giver who is still here has a clue in.</summary>
    private static bool Advance(Room room, OneAndOnlyState state)
    {
        if (state.Phase != OneAndOnlyPhase.Writing || state.Clues.Count == 0) return false;
        var waiting = state.PlayerOrder.Any(id => id != state.GuesserId && IsConnectedHand(room, id) && state.Clues.All(c => c.PlayerId != id));
        if (waiting) return false;
        CrossOutMatches(state);
        state.Phase = OneAndOnlyPhase.Checking;
        return true;
    }

    /// <summary>Clues that are the same word, ignoring case, accents, spaces and plurals, all cross each other out. Drawings are never matched: clue givers cross those out by hand.</summary>
    internal static void CrossOutMatches(OneAndOnlyState state)
    {
        foreach (var clue in state.Clues) clue.Duplicate = false;
        foreach (var group in state.Clues.Where(c => c.Drawing.Length == 0).GroupBy(c => Stem(Key(c.Text))).Where(g => g.Count() > 1))
            foreach (var clue in group) clue.Duplicate = true;
        state.Clues = state.Clues.ToList();
    }

    private void DealCard(OneAndOnlyState state, string? guesserId)
    {
        state.Turn++;
        state.Phase = OneAndOnlyPhase.Picking;
        state.GuesserId = guesserId ?? string.Empty;
        state.Options = DrawOptions(state);
        state.PickedNumber = 0;
        state.Word = string.Empty;
        state.Clues = new List<OneAndOnlyClue>();
        state.Guess = string.Empty;
        state.Result = string.Empty;
        state.BurnedCard = false;
    }

    /// <summary>Five different words for the card, avoiding words already played or on the last card.</summary>
    private List<string> DrawOptions(OneAndOnlyState state)
    {
        var used = state.History.Select(h => h.Word).Concat(state.Options).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = OneAndOnlyWords.All.Where(w => !used.Contains(w)).ToList();
        var pool = fresh.Count >= OneAndOnlyState.OptionCount ? fresh : OneAndOnlyWords.All.ToList();
        return pool.OrderBy(_ => _random.Next()).Take(OneAndOnlyState.OptionCount).ToList();
    }

    /// <summary>Connected host Hands, other than the guesser, approve cross-outs. Returns true when the list changed.</summary>
    private static bool UpdateApprovers(Room room, OneAndOnlyState state)
    {
        var approvers = room.Players
            .Where(p => !p.IsScreen && p.IsConnected && p.ConnectionId != state.GuesserId
                && state.PlayerOrder.Contains(p.ConnectionId)
                && (p.IsHost || p.ConnectionId == room.HostPlayerId || p.ConnectionId == room.CreatorConnectionId))
            .Select(p => p.ConnectionId)
            .ToList();
        if (approvers.SequenceEqual(state.Approvers)) return false;
        state.Approvers = approvers;
        return true;
    }

    /// <summary>The next connected player after the current guesser, round the table.</summary>
    private static string? NextGuesser(Room room, OneAndOnlyState state)
    {
        var order = state.PlayerOrder;
        if (order.Count == 0) return null;
        var start = order.IndexOf(state.GuesserId);
        for (var step = 1; step <= order.Count; step++)
        {
            var id = order[((start < 0 ? -1 : start) + step + order.Count) % order.Count];
            if (IsConnectedHand(room, id)) return id;
        }
        return order[(Math.Max(start, 0) + 1) % order.Count];
    }

    /// <summary>Seat Hands that joined mid-game, drop ones that left, and keep names current.</summary>
    private static bool Reconcile(Room room, OneAndOnlyState state)
    {
        var changed = false;
        var hands = room.Players.Where(p => !p.IsScreen).ToList();
        foreach (var player in hands)
        {
            if (!state.PlayerOrder.Contains(player.ConnectionId))
            {
                state.PlayerOrder.Add(player.ConnectionId);
                changed = true;
            }
            if (state.Names.GetValueOrDefault(player.ConnectionId) != player.Name)
            {
                state.Names[player.ConnectionId] = player.Name;
                changed = true;
            }
        }
        changed |= state.PlayerOrder.RemoveAll(id => hands.All(p => p.ConnectionId != id)) > 0;
        return changed;
    }

    // ---- Words ----

    /// <summary>Why a clue can't be used, or null when it is fine. The Hand shows the same reasons before sending.</summary>
    public static string? ClueProblem(string clue, string word)
    {
        if (string.IsNullOrWhiteSpace(clue)) return "Write a clue first.";
        if (clue.Length > MaxClueLength) return "Keep it short: one word.";
        if (clue.Any(char.IsWhiteSpace)) return "Just one word, no spaces.";
        var key = Key(clue);
        if (key.Length == 0) return "Use letters or numbers.";
        var wordKey = Key(word);
        if (Stem(key) == Stem(wordKey)) return "That's the mystery word!";
        if (key.Contains(wordKey) || (key.Length >= MinPartLength && wordKey.Contains(key)))
            return "No pieces of the mystery word.";
        return null;
    }

    /// <summary>A drawn clue must be a PNG data URL within the size limit. What it shows is up to the clue giver (honour system).</summary>
    public static bool IsDrawing(string drawing) =>
        drawing.Length > DrawingPrefix.Length && drawing.Length <= MaxDrawingLength
        && drawing.StartsWith(DrawingPrefix, StringComparison.Ordinal);

    public static bool SameWord(string a, string b)
    {
        var ka = Key(a);
        return ka.Length > 0 && Stem(ka) == Stem(Key(b));
    }

    /// <summary>Lower case letters and digits only, with accents removed.</summary>
    internal static string Key(string text)
    {
        var decomposed = (text ?? string.Empty).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>A light English plural strip, so "box" and "boxes" or "berry" and "berries" count as the same word.</summary>
    internal static string Stem(string key)
    {
        if (key.Length > 4 && key.EndsWith("ies")) return key[..^3] + "y";
        if (key.Length > 3 && key.EndsWith("es"))
        {
            var root = key[..^2];
            if (root.EndsWith('s') || root.EndsWith('x') || root.EndsWith('z') || root.EndsWith("ch") || root.EndsWith("sh"))
                return root;
        }
        if (key.Length > 3 && key.EndsWith('s') && !key.EndsWith("ss")) return key[..^1];
        return key;
    }

    internal static bool IsShown(OneAndOnlyClue clue) => !clue.Duplicate && string.IsNullOrEmpty(clue.StruckBy);

    // ---- Plumbing ----

    private static bool IsConnectedHand(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) &&
        room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    /// <summary>It's a team game: everyone's score is the number of cards the team got.</summary>
    private static void SyncScores(Room room, OneAndOnlyState state)
    {
        foreach (var id in state.PlayerOrder)
        {
            room.RoundScores[id] = state.Correct;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score = state.Correct;
        }
    }

    private static string? ReadString(JsonElement? payload, string name) =>
        payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static bool ReadBool(JsonElement? payload, string name) =>
        payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? ReadInt(JsonElement? payload, string name) =>
        payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)
            ? i : null;

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    // The stack, not a timer or a generic end-round request, decides when the game is over.
    public override Task EndRound(Room room) => CalculateScores(room);

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        if (state.GuesserId == oldConnectionId) state.GuesserId = newConnectionId;
        state.Approvers.RebindItems(oldConnectionId, newConnectionId);
        foreach (var clue in state.Clues)
        {
            if (clue.PlayerId == oldConnectionId) clue.PlayerId = newConnectionId;
            if (clue.StruckBy == oldConnectionId) clue.StruckBy = newConnectionId;
            if (clue.ProposedBy == oldConnectionId) clue.ProposedBy = newConnectionId;
        }
        foreach (var card in state.History.Where(h => h.GuesserId == oldConnectionId))
            card.GuesserId = newConnectionId;
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}
