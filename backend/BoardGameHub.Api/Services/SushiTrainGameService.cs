using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Sushi Train!: a three-round card draft. Everyone picks one dish from their hand at the same time,
/// the picks are revealed, and the rest of each hand passes to the next seat. When the hands run out the
/// round is scored and a recap shows; anyone starts the next round. Puddings score after round three.
/// The service runs the whole game and marks it over itself. RoomService owns the state lock.
/// </summary>
public class SushiTrainGameService : BaseGameService<SushiTrainState>
{
    public const string SubmitSelectionAction = "SUBMIT_SELECTION";
    public const string ToggleChopsticksAction = "TOGGLE_CHOPSTICKS";
    public const string NextRoundAction = "NEXT_ROUND";
    public const string PickForAwayAction = "PICK_FOR_AWAY";

    public const int MakiFirst = 6;
    public const int MakiSecond = 3;
    public const int PuddingBonus = 6;

    private readonly ILogger<SushiTrainGameService> _logger;
    private readonly Random _random;

    public override GameType GameType => GameType.SushiTrain;

    public SushiTrainGameService(ILogger<SushiTrainGameService> logger) : this(logger, Random.Shared) { }

    internal SushiTrainGameService(ILogger<SushiTrainGameService> logger, Random random)
    {
        _logger = logger;
        _random = random;
    }

    public static int HandSizeFor(int players) => players switch
    {
        <= 2 => 10,
        3 => 9,
        4 => 8,
        _ => 7
    };

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting Sushi Train in room {Code}", room.Code);
        var state = new SushiTrainState { Deck = CreateDeck() };
        Shuffle(state.Deck);

        // Only Hand players sit at the counter; a Table screen watches.
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            state.PlayerOrder.Add(player.ConnectionId);
            state.PlayerStates[player.ConnectionId] = new SushiPlayerState
            {
                PlayerId = player.ConnectionId,
                PlayerName = player.Name
            };
            player.Score = 0;
        }

        DealHands(state);
        room.GameData = state;
        room.RoundScores.Clear();
        // Turns end when everyone has picked, never on a room clock.
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    public override Task CalculateScores(Room room)
    {
        if (room?.GameData is not SushiTrainState state) return Task.CompletedTask;

        room.RoundScores ??= new Dictionary<string, int>();
        foreach (var pState in state.PlayerStates.Values)
        {
            var player = room.Players.FirstOrDefault(pl => pl.ConnectionId == pState.PlayerId);
            if (player != null) player.Score = pState.TotalScore;
            room.RoundScores[pState.PlayerId] = pState.RoundScore;
        }
        return Task.CompletedTask;
    }

    public override async Task EndRound(Room room)
    {
        room.State = GameState.Finished;
        await CalculateScores(room);
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.IsPaused || room.State is GameState.Lobby or GameState.Finished || state.IsGameOver)
            return Task.FromResult(false);

        var acted = action.Type switch
        {
            SubmitSelectionAction => SubmitSelection(room, connectionId, ReadCardId(action)),
            ToggleChopsticksAction => ToggleChopsticks(room, connectionId),
            NextRoundAction => NextRound(room, connectionId),
            PickForAwayAction => PickForAway(room, connectionId),
            _ => false
        };
        return Task.FromResult(acted);
    }

    // ---- Drafting ----

    /// <summary>
    /// Pick a dish. Until the last player picks, a player can change their mind: tapping another card
    /// moves the pick, and with Chopsticks tapping a picked card puts it back.
    /// </summary>
    public bool SubmitSelection(Room room, string connectionId, string cardId)
    {
        if (room?.GameData is not SushiTrainState state || state.IsRoundOver || state.IsGameOver) return false;
        if (!state.PlayerStates.TryGetValue(connectionId, out var playerState)) return false;
        if (!playerState.Hand.Exists(c => c.Id == cardId)) return false;

        if (playerState.IsUsingChopsticks)
        {
            if (playerState.SelectedCardId == cardId)
            {
                playerState.SelectedCardId = playerState.SelectedCardId2;
                playerState.SelectedCardId2 = null;
                playerState.HasSelected = false;
            }
            else if (playerState.SelectedCardId2 == cardId)
            {
                playerState.SelectedCardId2 = null;
                playerState.HasSelected = false;
            }
            else if (playerState.SelectedCardId == null)
            {
                playerState.SelectedCardId = cardId;
            }
            else
            {
                playerState.SelectedCardId2 = cardId;
                playerState.HasSelected = true;
            }
        }
        else
        {
            if (playerState.HasSelected && playerState.SelectedCardId == cardId) return false;
            playerState.SelectedCardId = cardId;
            playerState.HasSelected = true;
        }

        CheckTurnComplete(room, state);
        return true;
    }

    /// <summary>Chopsticks on your plate let you take two dishes this turn; the Chopsticks go back into the hand you pass.</summary>
    public bool ToggleChopsticks(Room room, string connectionId)
    {
        if (room?.GameData is not SushiTrainState state || state.IsRoundOver || state.IsGameOver) return false;
        if (!state.PlayerStates.TryGetValue(connectionId, out var playerState)) return false;
        if (!playerState.Tableau.Exists(c => c.Type == SushiType.Chopsticks)) return false;

        if (!playerState.IsUsingChopsticks)
        {
            // Two picks need two cards in hand.
            if (playerState.Hand.Count < 2) return false;
            playerState.IsUsingChopsticks = true;
            // Keep a single pick made before switching as the first of the two.
            playerState.HasSelected = false;
            playerState.SelectedCardId2 = null;
            return true;
        }

        playerState.IsUsingChopsticks = false;
        playerState.SelectedCardId2 = null;
        playerState.HasSelected = playerState.SelectedCardId != null;
        CheckTurnComplete(room, state);
        return true;
    }

    /// <summary>
    /// When everyone still here has picked but someone dropped off, anyone can pick a random dish for them,
    /// so one lost phone never stalls the table.
    /// </summary>
    public bool PickForAway(Room room, string connectionId)
    {
        if (room?.GameData is not SushiTrainState state || state.IsRoundOver || state.IsGameOver) return false;
        if (!IsInRoom(room, connectionId)) return false;

        var waiting = state.PlayerStates.Values.Where(p => !p.HasSelected).ToList();
        if (waiting.Count == 0 || waiting.Exists(p => IsConnectedHand(room, p.PlayerId))) return false;

        foreach (var away in waiting)
        {
            away.IsUsingChopsticks = false;
            away.SelectedCardId2 = null;
            var options = away.Hand.Where(c => c.Id != away.SelectedCardId).ToList();
            away.SelectedCardId ??= options[_random.Next(options.Count)].Id;
            away.HasSelected = true;
        }

        CheckTurnComplete(room, state);
        return true;
    }

    /// <summary>After the recap, anyone at the table starts the next round.</summary>
    public bool NextRound(Room room, string connectionId)
    {
        if (room?.GameData is not SushiTrainState state || !state.IsRoundOver || state.IsGameOver) return false;
        if (!IsInRoom(room, connectionId)) return false;

        foreach (var p in state.PlayerStates.Values)
        {
            p.Tableau.Clear();
            p.RoundScore = 0;
            p.LastRoundLines.Clear();
        }
        state.Round++;
        state.IsRoundOver = false;
        DealHands(state);
        _ = CalculateScores(room);
        return true;
    }

    private void CheckTurnComplete(Room room, SushiTrainState state)
    {
        if (state.PlayerStates.Count == 0 || !state.PlayerStates.Values.All(p => p.HasSelected)) return;

        RevealPicks(state);

        if (state.PlayerStates.Values.All(p => p.Hand.Count == 0))
        {
            ScoreRound(state);
        }
        else
        {
            PassHands(state);
            // The last card is no choice, so it's played for everyone.
            if (state.PlayerStates.Values.All(p => p.Hand.Count == 1))
            {
                foreach (var p in state.PlayerStates.Values)
                {
                    p.SelectedCardId = p.Hand[0].Id;
                    p.HasSelected = true;
                }
                RevealPicks(state, clearNew: false);
                ScoreRound(state);
            }
        }

        _ = CalculateScores(room);
    }

    private static void RevealPicks(SushiTrainState state, bool clearNew = true)
    {
        foreach (var p in state.PlayerStates.Values)
        {
            if (clearNew) foreach (var c in p.Tableau) c.IsNew = false;

            PlayCard(p, p.SelectedCardId);
            if (p.IsUsingChopsticks && p.SelectedCardId2 != null)
            {
                PlayCard(p, p.SelectedCardId2);
                // The Chopsticks go back into the hand that's passed on.
                var chopsticks = p.Tableau.First(c => c.Type == SushiType.Chopsticks);
                p.Tableau.Remove(chopsticks);
                chopsticks.IsNew = false;
                p.Hand.Add(chopsticks);
            }

            p.SelectedCardId = null;
            p.SelectedCardId2 = null;
            p.IsUsingChopsticks = false;
            p.HasSelected = false;
        }
    }

    private static void PlayCard(SushiPlayerState p, string? cardId)
    {
        var card = p.Hand.Find(c => c.Id == cardId);
        if (card == null) return;
        p.Hand.Remove(card);
        card.IsNew = true;
        p.Tableau.Add(card);
    }

    /// <summary>Each hand moves one seat on: seat 0 passes to seat 1, the last seat to seat 0.</summary>
    private static void PassHands(SushiTrainState state)
    {
        var seats = Seats(state);
        if (seats.Count < 2) return;
        var hands = seats.Select(id => state.PlayerStates[id].Hand).ToList();
        for (var i = 0; i < seats.Count; i++)
            state.PlayerStates[seats[i]].Hand = hands[(i - 1 + seats.Count) % seats.Count];
    }

    /// <summary>Seats in passing order, with anyone missing from the list (older saves) added at the end.</summary>
    private static List<string> Seats(SushiTrainState state)
    {
        var seats = state.PlayerOrder.Where(state.PlayerStates.ContainsKey).ToList();
        seats.AddRange(state.PlayerStates.Keys.Where(id => !seats.Contains(id)).OrderBy(id => id, StringComparer.Ordinal));
        return seats;
    }

    // ---- Scoring ----

    private void ScoreRound(SushiTrainState state)
    {
        foreach (var p in state.PlayerStates.Values)
        {
            p.RoundScore = 0;
            p.LastRoundLines.Clear();
        }

        ScoreMaki(state);

        foreach (var p in state.PlayerStates.Values)
        {
            var tempuras = p.Tableau.Count(c => c.Type == SushiType.Tempura);
            AddLine(p, $"Tempura x{tempuras}", tempuras / 2 * 5, tempuras);

            var sashimis = p.Tableau.Count(c => c.Type == SushiType.Sashimi);
            AddLine(p, $"Sashimi x{sashimis}", sashimis / 3 * 10, sashimis);

            var dumplings = p.Tableau.Count(c => c.Type == SushiType.Dumpling);
            AddLine(p, $"Dumplings x{dumplings}", ScoreDumplings(dumplings), dumplings);

            // A Wasabi triples the next Nigiri played after it.
            var nigiri = 0;
            var nigiriCount = 0;
            var activeWasabi = 0;
            foreach (var card in p.Tableau)
            {
                if (card.Type == SushiType.Wasabi) activeWasabi++;
                else if (IsNigiri(card.Type))
                {
                    nigiriCount++;
                    var value = GetNigiriValue(card);
                    if (activeWasabi > 0)
                    {
                        value *= 3;
                        activeWasabi--;
                    }
                    nigiri += value;
                }
            }
            AddLine(p, nigiriCount == 1 ? "Nigiri" : $"Nigiri x{nigiriCount}", nigiri, nigiriCount);

            p.TotalScore += p.RoundScore;
            // Puddings stay on the side until the end of the game.
            p.Puddings.AddRange(p.Tableau.Where(c => c.Type == SushiType.Pudding));
        }

        state.IsRoundOver = true;
        if (state.Round >= SushiTrainState.TotalRounds)
        {
            ScorePuddings(state);
            state.IsGameOver = true;
            PickWinners(state);
        }
    }

    private static void AddLine(SushiPlayerState p, string label, int points, int cards)
    {
        if (cards == 0) return;
        p.LastRoundLines.Add(new SushiScoreLine { Label = label, Points = points });
        p.RoundScore += points;
    }

    /// <summary>Most Maki icons scores 6, second most 3. Ties split the points, rounded down; a tie for first gives no second place.</summary>
    private static void ScoreMaki(SushiTrainState state)
    {
        var counts = state.PlayerStates.Values.Select(p => (Player: p, Count: p.Tableau.Sum(GetMakiCount))).ToList();
        foreach (var (player, count) in counts.Where(x => x.Count > 0))
            player.LastRoundLines.Add(new SushiScoreLine { Label = $"Maki rolls ({count})", Points = 0 });

        var max = counts.Count == 0 ? 0 : counts.Max(x => x.Count);
        if (max == 0) return;

        var firsts = counts.Where(x => x.Count == max).ToList();
        foreach (var (player, _) in firsts) AwardMaki(player, MakiFirst / firsts.Count);
        if (firsts.Count > 1) return;

        var others = counts.Where(x => x.Count < max && x.Count > 0).ToList();
        if (others.Count == 0) return;
        var secondMax = others.Max(x => x.Count);
        var seconds = others.Where(x => x.Count == secondMax).ToList();
        foreach (var (player, _) in seconds) AwardMaki(player, MakiSecond / seconds.Count);
    }

    private static void AwardMaki(SushiPlayerState player, int points)
    {
        var line = player.LastRoundLines.Find(l => l.Label.StartsWith("Maki", StringComparison.Ordinal));
        if (line != null) line.Points = points;
        player.RoundScore += points;
    }

    /// <summary>
    /// After round three: most puddings +6, fewest -6, ties split (rounded down). With two players nobody loses points,
    /// and if everyone has the same number, nobody scores.
    /// </summary>
    private static void ScorePuddings(SushiTrainState state)
    {
        var counts = state.PlayerStates.Values.Select(p => (Player: p, Count: p.Puddings.Count)).ToList();
        if (counts.Count == 0) return;
        var max = counts.Max(x => x.Count);
        var min = counts.Min(x => x.Count);
        if (max == min) return;

        var mosts = counts.Where(x => x.Count == max).ToList();
        foreach (var (player, _) in mosts) player.PuddingScore += PuddingBonus / mosts.Count;

        if (state.PlayerStates.Count > 2)
        {
            var leasts = counts.Where(x => x.Count == min).ToList();
            foreach (var (player, _) in leasts) player.PuddingScore -= PuddingBonus / leasts.Count;
        }

        foreach (var (player, _) in counts) player.TotalScore += player.PuddingScore;
    }

    /// <summary>Most points wins; a tie goes to whoever has more puddings, and a tie on both is shared.</summary>
    private static void PickWinners(SushiTrainState state)
    {
        state.WinnerIds.Clear();
        if (state.PlayerStates.Count == 0) return;
        var best = state.PlayerStates.Values
            .OrderByDescending(p => p.TotalScore).ThenByDescending(p => p.Puddings.Count).First();
        state.WinnerIds.AddRange(state.PlayerStates.Values
            .Where(p => p.TotalScore == best.TotalScore && p.Puddings.Count == best.Puddings.Count)
            .Select(p => p.PlayerId));
    }

    private static bool IsNigiri(SushiType type) => type is SushiType.NigiriEgg or SushiType.NigiriSalmon or SushiType.NigiriSquid;

    private static int GetNigiriValue(SushiCard card) => card.Type switch
    {
        SushiType.NigiriEgg => 1,
        SushiType.NigiriSalmon => 2,
        SushiType.NigiriSquid => 3,
        _ => 0
    };

    private static int GetMakiCount(SushiCard card) => card.Type switch
    {
        SushiType.Maki1 => 1,
        SushiType.Maki2 => 2,
        SushiType.Maki3 => 3,
        _ => 0
    };

    public static int ScoreDumplings(int count) => count switch
    {
        <= 0 => 0,
        1 => 1,
        2 => 3,
        3 => 6,
        4 => 10,
        _ => 15
    };

    // ---- Dealing ----

    private static void DealHands(SushiTrainState state)
    {
        var handSize = HandSizeFor(state.PlayerStates.Count);
        state.HandSize = handSize;
        foreach (var id in Seats(state))
        {
            var p = state.PlayerStates[id];
            var cards = state.Deck.Take(handSize).ToList();
            state.Deck.RemoveRange(0, cards.Count);
            p.Hand = cards;
            p.SelectedCardId = null;
            p.SelectedCardId2 = null;
            p.IsUsingChopsticks = false;
            p.HasSelected = false;
        }
    }

    /// <summary>108 cards: enough for five players over three rounds (105).</summary>
    public static List<SushiCard> CreateDeck()
    {
        var deck = new List<SushiCard>();
        void Add(SushiType type, int count, int val = 0)
        {
            for (var i = 0; i < count; i++) deck.Add(new SushiCard { Type = type, Value = val });
        }

        Add(SushiType.Tempura, 14);
        Add(SushiType.Sashimi, 14);
        Add(SushiType.Dumpling, 14);
        Add(SushiType.Maki1, 6, 1);
        Add(SushiType.Maki2, 12, 2);
        Add(SushiType.Maki3, 8, 3);
        Add(SushiType.NigiriSalmon, 10, 2);
        Add(SushiType.NigiriSquid, 5, 3);
        Add(SushiType.NigiriEgg, 5, 1);
        Add(SushiType.Pudding, 10);
        Add(SushiType.Wasabi, 6);
        Add(SushiType.Chopsticks, 4);
        return deck;
    }

    private void Shuffle<T>(List<T> list)
    {
        for (var n = list.Count - 1; n > 0; n--)
        {
            var k = _random.Next(n + 1);
            (list[k], list[n]) = (list[n], list[k]);
        }
    }

    // ---- Helpers ----

    private static string ReadCardId(GameAction action) =>
        action.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } payload
        && payload.TryGetProperty("cardId", out var prop)
        && prop.ValueKind == System.Text.Json.JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    private static bool IsInRoom(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) && room.Players.Exists(p => p.ConnectionId == connectionId);

    private static bool IsConnectedHand(Room room, string connectionId) =>
        room.Players.Exists(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;

        if (state.PlayerStates.Remove(oldConnectionId, out var playerState))
        {
            playerState.PlayerId = newConnectionId;
            state.PlayerStates[newConnectionId] = playerState;
        }
        var seat = state.PlayerOrder.IndexOf(oldConnectionId);
        if (seat >= 0) state.PlayerOrder[seat] = newConnectionId;
        for (var i = 0; i < state.WinnerIds.Count; i++)
            if (state.WinnerIds[i] == oldConnectionId) state.WinnerIds[i] = newConnectionId;
    }
}
