using System.Text.Json;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services.Games;

/// <summary>
/// Animal Sounds: each turn one noisemaker sees a hidden animal (sometimes with a silly twist) and performs it
/// out loud; everyone else taps the matching picture. Little players get 4 big easy pictures, Big players get
/// 9 with look-alikes. Every right guess adds an animal to a shared barn, so the room plays toward one goal.
/// Server-authoritative; RoomService serializes mutations with StateLock.
/// </summary>
public class AnimalSoundsGameService : BaseGameService<AnimalSoundsState>
{
    public const int LittleGridSize = 4;
    public const int BigGridSize = 9;
    /// <summary>Share of every possible right guess the room needs to fill the barn.</summary>
    public const double BarnShare = 0.6;
    /// <summary>Tables this size or smaller go round twice, so everyone performs more than once.</summary>
    public const int TwoLapMaxPlayers = 5;

    private readonly Random _random;

    public override GameType GameType => GameType.AnimalSounds;

    public AnimalSoundsGameService() : this(Random.Shared) { }

    internal AnimalSoundsGameService(Random random)
    {
        _random = random;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        var players = room.Players.Where(p => !p.IsScreen).Select(p => p.ConnectionId).ToList();
        var laps = players.Count <= TwoLapMaxPlayers ? 2 : 1;
        var totalTurns = Math.Max(1, players.Count * laps);
        var state = new AnimalSoundsState
        {
            TurnOrder = players,
            TotalTurns = totalTurns,
            BarnGoal = (int)Math.Ceiling(BarnShare * Math.Max(1, players.Count - 1) * totalTurns)
        };
        room.GameData = state;
        room.RoundScores.Clear();
        settings.TotalRounds = 1;
        settings.TimerDurationSeconds = 0;
        BeginTurn(room, state, previousTwist: null);
        return Task.CompletedTask;
    }

    public override Task CalculateScores(Room room) => Task.CompletedTask;

    public override Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state != null) state.Phase = AnimalSoundsPhase.GameOver;
        room.State = GameState.Finished;
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || room.State != GameState.Playing || room.IsPaused) return Task.FromResult(false);
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (player == null) return Task.FromResult(false);

        var handled = action.Type switch
        {
            "SET_LEVEL" => SetLevel(state, player, action.Payload),
            "GUESS" => Guess(room, state, player, action.Payload),
            "SWAP" => Swap(room, state, connectionId),
            "REVEAL" => CanRunTurn(room, state, player) && Reveal(room, state),
            "NEXT" => CanRunTurn(room, state, player) && Next(room, state),
            _ => false
        };
        return Task.FromResult(handled);
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        state.TurnOrder.RebindItems(oldConnectionId, newConnectionId);
        state.LastCorrect.RebindItems(oldConnectionId, newConnectionId);
        state.Levels.RebindKey(oldConnectionId, newConnectionId);
        state.Options.RebindKey(oldConnectionId, newConnectionId);
        state.Guesses.RebindKey(oldConnectionId, newConnectionId);
        state.LastPoints.RebindKey(oldConnectionId, newConnectionId);
        if (state.NoisemakerId == oldConnectionId) state.NoisemakerId = newConnectionId;
    }

    /// <summary>Little or Big, for this player. A guesser who hasn't tapped yet gets a fresh grid at the new size.</summary>
    private bool SetLevel(AnimalSoundsState state, Player player, JsonElement? payload)
    {
        if (player.IsScreen || payload is not { } p || !p.TryGetProperty("level", out var levelProp)) return false;
        var level = levelProp.GetString();
        if (level is not (AnimalSoundsLevel.Little or AnimalSoundsLevel.Big)) return false;
        state.Levels[player.ConnectionId] = level;
        if (state.Phase == AnimalSoundsPhase.Performing && state.Animal != null &&
            player.ConnectionId != state.NoisemakerId && !state.Guesses.ContainsKey(player.ConnectionId))
        {
            state.Options[player.ConnectionId] = BuildOptions(state.Animal.Id, level);
        }
        return true;
    }

    private bool Guess(Room room, AnimalSoundsState state, Player player, JsonElement? payload)
    {
        if (state.Phase != AnimalSoundsPhase.Performing || player.IsScreen || player.ConnectionId == state.NoisemakerId) return false;
        if (state.Guesses.ContainsKey(player.ConnectionId)) return false;
        if (payload is not { } p || !p.TryGetProperty("animalId", out var idProp)) return false;
        var animalId = idProp.GetString();
        if (!state.Options.TryGetValue(player.ConnectionId, out var options) || options.All(o => o.Id != animalId)) return false;

        state.Guesses[player.ConnectionId] = animalId!;
        // Everyone dealt in this turn has tapped; late joiners without a grid don't hold the reveal up.
        if (Guessers(room, state).Where(state.Options.ContainsKey).All(state.Guesses.ContainsKey)) Reveal(room, state);
        return true;
    }

    /// <summary>The noisemaker may trade an animal they don't know for another, once, before anyone taps.</summary>
    private bool Swap(Room room, AnimalSoundsState state, string connectionId)
    {
        if (state.Phase != AnimalSoundsPhase.Performing || connectionId != state.NoisemakerId ||
            state.SwapUsed || state.Guesses.Count > 0) return false;
        state.Animal = PickAnimal(state, exclude: state.Animal?.Id);
        state.SwapUsed = true;
        DealOptions(room, state);
        return true;
    }

    private static bool CanRunTurn(Room room, AnimalSoundsState state, Player player) =>
        player.ConnectionId == state.NoisemakerId || player.IsScreen || player.IsHost ||
        room.HostPlayerId == player.ConnectionId || room.HostScreenId == player.ConnectionId ||
        room.CreatorConnectionId == player.ConnectionId;

    private static bool Reveal(Room room, AnimalSoundsState state)
    {
        var animal = state.Animal;
        if (state.Phase != AnimalSoundsPhase.Performing || animal == null) return false;
        var correct = state.Guesses.Where(g => g.Value == animal.Id).Select(g => g.Key).ToList();
        var noisemakerPoints = correct.Count * (state.Twist != null ? 2 : 1);

        state.LastCorrect = correct;
        state.LastPoints = new Dictionary<string, int>();
        foreach (var id in correct) AddPoints(room, state, id, 1);
        if (noisemakerPoints > 0) AddPoints(room, state, state.NoisemakerId, noisemakerPoints);

        state.BarnCount += correct.Count;
        for (var i = 0; i < correct.Count && state.Barn.Count < state.BarnGoal; i++) state.Barn.Add(animal.Emoji);
        state.Phase = AnimalSoundsPhase.Reveal;
        return true;
    }

    private bool Next(Room room, AnimalSoundsState state)
    {
        if (state.Phase != AnimalSoundsPhase.Reveal) return false;
        if (state.TurnIndex + 1 >= state.TotalTurns)
        {
            state.Phase = AnimalSoundsPhase.GameOver;
            return true;
        }
        var previousTwist = state.Twist;
        state.TurnIndex++;
        BeginTurn(room, state, previousTwist);
        return true;
    }

    private static void AddPoints(Room room, AnimalSoundsState state, string id, int points)
    {
        state.LastPoints[id] = state.LastPoints.GetValueOrDefault(id) + points;
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
        if (player != null) player.Score += points;
    }

    private void BeginTurn(Room room, AnimalSoundsState state, AnimalTwist? previousTwist)
    {
        state.Phase = AnimalSoundsPhase.Performing;
        state.NoisemakerId = PickNoisemaker(room, state);
        state.Animal = PickAnimal(state, exclude: state.Animal?.Id);
        // Never on the first turn or twice running, so players learn the game first and twists stay a treat.
        state.Twist = state.TurnIndex > 0 && previousTwist == null && _random.Next(3) == 0
            ? AnimalSoundsData.Twists[_random.Next(AnimalSoundsData.Twists.Count)]
            : null;
        state.SwapUsed = false;
        state.Guesses.Clear();
        state.LastCorrect = new List<string>();
        state.LastPoints = new Dictionary<string, int>();
        DealOptions(room, state);
    }

    /// <summary>Goes round the table in order, skipping anyone who has left or dropped off.</summary>
    private static string PickNoisemaker(Room room, AnimalSoundsState state)
    {
        if (state.TurnOrder.Count == 0) return string.Empty;
        for (var step = 0; step < state.TurnOrder.Count; step++)
        {
            var id = state.TurnOrder[(state.TurnIndex + step) % state.TurnOrder.Count];
            if (room.Players.Any(p => p.ConnectionId == id && p.IsConnected && !p.IsScreen)) return id;
        }
        return state.TurnOrder[state.TurnIndex % state.TurnOrder.Count];
    }

    /// <summary>A Little noisemaker only gets animals little kids know.</summary>
    private AnimalCard PickAnimal(AnimalSoundsState state, string? exclude)
    {
        var little = state.Levels.GetValueOrDefault(state.NoisemakerId) == AnimalSoundsLevel.Little;
        var pool = AnimalSoundsData.Animals.Where(a => (!little || a.Easy) && a.Id != exclude).ToList();
        return pool[_random.Next(pool.Count)].ToCard();
    }

    private void DealOptions(Room room, AnimalSoundsState state)
    {
        state.Options = new Dictionary<string, List<AnimalCard>>();
        if (state.Animal == null) return;
        foreach (var id in Guessers(room, state))
            state.Options[id] = BuildOptions(state.Animal.Id, state.Levels.GetValueOrDefault(id, AnimalSoundsLevel.Big));
    }

    /// <summary>Connected phone players other than the noisemaker.</summary>
    private static IEnumerable<string> Guessers(Room room, AnimalSoundsState state) =>
        room.Players.Where(p => !p.IsScreen && p.IsConnected && p.ConnectionId != state.NoisemakerId).Select(p => p.ConnectionId);

    /// <summary>
    /// Little: the answer and 3 easy animals that don't look alike. Big: the answer, its look-alikes, then
    /// any other animals up to 9. Always shuffled, always exactly one right answer.
    /// </summary>
    internal List<AnimalCard> BuildOptions(string answerId, string level)
    {
        var answer = AnimalSoundsData.Find(answerId) ?? AnimalSoundsData.Animals[0];
        List<AnimalSoundsData.Animal> picks;
        if (level == AnimalSoundsLevel.Little)
        {
            var others = Shuffle(AnimalSoundsData.Animals.Where(a => a.Easy && a.Group != answer.Group).ToList());
            picks = others.Take(LittleGridSize - 1).Prepend(answer).ToList();
        }
        else
        {
            var lookAlikes = Shuffle(AnimalSoundsData.Animals.Where(a => a.Group == answer.Group && a.Id != answer.Id).ToList());
            var rest = Shuffle(AnimalSoundsData.Animals.Where(a => a.Group != answer.Group).ToList());
            picks = lookAlikes.Concat(rest).Take(BigGridSize - 1).Prepend(answer).ToList();
        }
        return Shuffle(picks).Select(a => a.ToCard()).ToList();
    }

    private List<T> Shuffle<T>(List<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
        return items;
    }
}
