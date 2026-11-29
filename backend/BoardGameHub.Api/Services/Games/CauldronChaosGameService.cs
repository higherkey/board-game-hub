using System.Collections.Concurrent;
using System.Text.Json;
using BoardGameHub.Api.Models;
using Microsoft.Extensions.DependencyInjection;

namespace BoardGameHub.Api.Services.Games;

/// <summary>
/// Server-authoritative Cauldron Chaos. RoomService serializes actions with StateLock; a per-room ticker
/// expires orders and ends the level-up break, taking the same lock.
/// </summary>
public class CauldronChaosGameService : BaseGameService<CauldronChaosState>
{
    private readonly IServiceProvider? _serviceProvider;
    private readonly Random _random;
    private readonly ConcurrentDictionary<string, byte> _tickers = new();

    /// <summary>How often a running game checks for expired orders.</summary>
    internal TimeSpan TickInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    public override GameType GameType => GameType.CauldronChaos;

    public CauldronChaosGameService(IServiceProvider serviceProvider) : this(serviceProvider, Random.Shared)
    {
    }

    internal CauldronChaosGameService(IServiceProvider? serviceProvider, Random random)
    {
        _serviceProvider = serviceProvider;
        _random = random;
    }

    public override Task StartRound(Room room, GameSettings settings)
    {
        // Play again keeps everyone's reading choice and the preset.
        var previous = GetState(room);
        var state = new CauldronChaosState { Preset = previous?.Preset ?? CauldronPreset.Mixed };
        foreach (var player in Hands(room))
        {
            var old = previous?.Seats.FirstOrDefault(s => s.PlayerId == player.ConnectionId);
            state.Seats.Add(new CauldronSeat
            {
                PlayerId = player.ConnectionId,
                ReadsText = old?.ReadsText ?? true,
                HasChosen = old?.HasChosen ?? false
            });
        }
        room.GameData = state;
        room.RoundScores.Clear();
        foreach (var player in room.Players) player.Score = 0;
        settings.TotalRounds = 1;
        settings.TimerDurationSeconds = 0;
        return Task.CompletedTask;
    }

    // The game ends by its own rules, never on a generic timer or score request.
    public override Task EndRound(Room room) => Task.CompletedTask;

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        if (state == null || player == null || room.State != GameState.Playing || room.IsPaused)
            return Task.FromResult(false);

        var now = DateTime.UtcNow;
        // Catch up on anything that expired since the last tick, so a sleeping ticker never freezes play.
        var swept = state.Phase is CauldronPhase.Brewing or CauldronPhase.LevelUp && Tick(room, state, now);
        var changed = action.Type switch
        {
            "SET_READER" => SetReader(room, state, player, action.Payload),
            "SET_PRESET" => SetPreset(state, player, action.Payload),
            "BEGIN" => Begin(room, state, player, now),
            "OPERATE" => Operate(room, state, player, action.Payload, now),
            _ => false
        };
        if (state.Phase is CauldronPhase.Brewing or CauldronPhase.LevelUp) EnsureTicker(room.Code);
        return Task.FromResult(changed || swept);
    }

    private static bool SetReader(Room room, CauldronChaosState state, Player player, JsonElement? payload)
    {
        if (state.Phase != CauldronPhase.Setup || state.Preset != CauldronPreset.Mixed || player.IsScreen ||
            !TryBool(payload, "reads", out var reads))
            return false;
        var seat = state.Seats.FirstOrDefault(s => s.PlayerId == player.ConnectionId);
        if (seat == null)
        {
            if (state.Seats.Count >= CauldronRules.MaxPlayers || !Hands(room).Contains(player)) return false;
            seat = new CauldronSeat { PlayerId = player.ConnectionId };
            state.Seats.Add(seat);
        }
        seat.ReadsText = reads;
        seat.HasChosen = true;
        return true;
    }

    private static bool SetPreset(CauldronChaosState state, Player player, JsonElement? payload)
    {
        if (state.Phase != CauldronPhase.Setup || !(player.IsHost || player.IsScreen) ||
            payload is not { ValueKind: JsonValueKind.Object } value ||
            !value.TryGetProperty("preset", out var property) || property.ValueKind != JsonValueKind.String ||
            !Enum.TryParse<CauldronPreset>(property.GetString(), ignoreCase: true, out var preset) ||
            !Enum.IsDefined(preset))
            return false;
        state.Preset = preset;
        return true;
    }

    private bool Begin(Room room, CauldronChaosState state, Player player, DateTime now)
    {
        if (state.Phase != CauldronPhase.Setup || !(player.IsHost || player.IsScreen) ||
            Hands(room).Count < CauldronRules.MinPlayers)
            return false;
        state.LevelsCleared = 0;
        state.Completed = 0;
        state.Missed = 0;
        state.Stability = state.MaxStability = CauldronRules.MaxStability;
        StartLevel(room, state, 1, now);
        return true;
    }

    /// <summary>Deals fresh panels for everyone still here, then hands each player their first order.</summary>
    internal void StartLevel(Room room, CauldronChaosState state, int level, DateTime now)
    {
        var hands = Hands(room);
        state.Seats.RemoveAll(s => !hands.Any(h => h.ConnectionId == s.PlayerId));
        foreach (var hand in hands.Where(h => state.Seats.All(s => s.PlayerId != h.ConnectionId)))
        {
            if (state.Seats.Count >= CauldronRules.MaxPlayers) break;
            state.Seats.Add(new CauldronSeat { PlayerId = hand.ConnectionId });
        }
        foreach (var seat in state.Seats)
        {
            if (state.Preset == CauldronPreset.Readers) seat.ReadsText = true;
            else if (state.Preset == CauldronPreset.Pictures) seat.ReadsText = false;
            seat.Order = null;
        }

        DealPanels(state);
        state.Level = level;
        state.Progress = 0;
        state.Target = CauldronRules.LevelTarget(state.Seats.Count);
        state.LevelUpUntil = null;
        state.Phase = CauldronPhase.Brewing;
        foreach (var seat in state.Seats) IssueOrder(room, state, seat, now);
    }

    private void DealPanels(CauldronChaosState state)
    {
        var hands = state.Seats.Count;
        var picturePlayers = state.Seats.Count(s => !s.ReadsText);
        var readerPictureTiles = CauldronRules.ReaderPictureTiles(hands, hands - picturePlayers, picturePlayers);
        var labels = Shuffle(CauldronContent.Adjectives.SelectMany(a => CauldronContent.Nouns.Select(n => $"{a} {n}")).ToList());
        var pictures = Shuffle(CauldronContent.Pictures.ToList());
        int labelIndex = 0, pictureIndex = 0, colorIndex = 0;

        CauldronControl Picture()
        {
            var (emoji, word) = pictures[pictureIndex++ % pictures.Count];
            return new CauldronControl
            {
                Id = $"c{state.NextId++}", Kind = CauldronControlKind.Picture, Label = word, Emoji = emoji,
                Color = CauldronContent.Colors[colorIndex++ % CauldronContent.Colors.Length]
            };
        }

        foreach (var seat in state.Seats)
        {
            seat.Controls = [];
            if (!seat.ReadsText)
            {
                for (var i = 0; i < CauldronRules.PictureControls(hands); i++) seat.Controls.Add(Picture());
                continue;
            }
            // In a mixed game readers carry picture tiles too, so picture players always have a few orders to call.
            var textCount = CauldronRules.ReaderControls(hands) - readerPictureTiles;
            for (var i = 0; i < textCount; i++)
            {
                var kind = CauldronContent.TextKinds[i % CauldronContent.TextKinds.Length];
                seat.Controls.Add(new CauldronControl
                {
                    Id = $"c{state.NextId++}", Kind = kind, Label = labels[labelIndex++ % labels.Count],
                    Color = CauldronContent.Colors[colorIndex++ % CauldronContent.Colors.Length],
                    Value = kind switch
                    {
                        CauldronControlKind.Switch => _random.Next(2),
                        CauldronControlKind.Dial => _random.Next(CauldronRules.DialMax + 1),
                        _ => 0
                    }
                });
            }
            for (var i = 0; i < readerPictureTiles; i++) seat.Controls.Insert(_random.Next(seat.Controls.Count + 1), Picture());
        }
    }

    /// <summary>
    /// Picks a control on someone else's panel that no other order is using. Picture players only get picture
    /// controls. A lone player, or one with nothing left to call, gets one of their own.
    /// </summary>
    internal void IssueOrder(Room room, CauldronChaosState state, CauldronSeat seat, DateTime now)
    {
        seat.Order = null;
        var busy = state.Seats.Where(s => s.Order != null).Select(s => s.Order!.ControlId).ToHashSet();
        var connected = room.Players.Where(p => p.IsConnected).Select(p => p.ConnectionId).ToHashSet();

        List<(CauldronSeat Owner, CauldronControl Control)> Candidates(bool others) => state.Seats
            .Where(owner => (owner.PlayerId != seat.PlayerId) == others && connected.Contains(owner.PlayerId))
            .SelectMany(owner => owner.Controls.Select(control => (Owner: owner, Control: control)))
            .Where(c => !busy.Contains(c.Control.Id) && (seat.ReadsText || c.Control.Kind == CauldronControlKind.Picture))
            .ToList();

        var candidates = Candidates(others: true);
        if (candidates.Count == 0) candidates = Candidates(others: false);
        if (candidates.Count == 0) return;

        var (owner, control) = candidates[_random.Next(candidates.Count)];
        var target = control.Kind switch
        {
            CauldronControlKind.Switch => 1 - control.Value,
            CauldronControlKind.Dial => Enumerable.Range(0, CauldronRules.DialMax + 1)
                .Where(v => v != control.Value).ElementAt(_random.Next(CauldronRules.DialMax)),
            _ => 0
        };
        var picture = !seat.ReadsText || !owner.ReadsText;
        var seconds = picture ? CauldronRules.PictureSeconds(state.Level) : CauldronRules.ReaderSeconds(state.Level);
        seat.Order = new CauldronOrder
        {
            Id = $"o{state.NextId++}", ControlId = control.Id, OwnerId = owner.PlayerId, Kind = control.Kind,
            Label = control.Label, Emoji = control.Emoji, Color = control.Color, TargetValue = target,
            IsPictureOrder = picture, Seconds = seconds, IssuedAt = now, ExpiresAt = now.AddSeconds(seconds)
        };
    }

    private bool Operate(Room room, CauldronChaosState state, Player player, JsonElement? payload, DateTime now)
    {
        if (state.Phase != CauldronPhase.Brewing || payload is not { ValueKind: JsonValueKind.Object } value ||
            !value.TryGetProperty("controlId", out var idProperty) || idProperty.ValueKind != JsonValueKind.String)
            return false;
        var seat = state.Seats.FirstOrDefault(s => s.PlayerId == player.ConnectionId);
        var control = seat?.Controls.FirstOrDefault(c => c.Id == idProperty.GetString());
        if (control == null) return false;

        var hasValue = TryInt(payload, "value", out var requested);
        switch (control.Kind)
        {
            case CauldronControlKind.Switch:
                var next = hasValue ? requested : 1 - control.Value;
                if (next is not (0 or 1) || next == control.Value) return false;
                control.Value = next;
                break;
            case CauldronControlKind.Dial:
                if (!hasValue || requested is < 0 or > CauldronRules.DialMax || requested == control.Value) return false;
                control.Value = requested;
                break;
        }

        var matched = state.Seats.Where(s => s.Order is { } order && order.ControlId == control.Id &&
            (control.Kind is CauldronControlKind.Button or CauldronControlKind.Picture || control.Value == order.TargetValue)).ToList();
        foreach (var caller in matched)
        {
            state.Progress++;
            state.Completed++;
            caller.Order = null;
        }
        if (state.Progress >= state.Target)
        {
            CompleteLevel(room, state, now);
            return true;
        }
        foreach (var caller in matched) IssueOrder(room, state, caller, now);
        // A switch or dial always moves; a stray button press changes nothing.
        return matched.Count > 0 || control.Kind is CauldronControlKind.Switch or CauldronControlKind.Dial;
    }

    private static void CompleteLevel(Room room, CauldronChaosState state, DateTime now)
    {
        state.LevelsCleared++;
        foreach (var seat in state.Seats) seat.Order = null;
        if (state.Preset != CauldronPreset.Readers && state.LevelsCleared >= CauldronRules.FriendlyLevels)
        {
            Finish(room, state, boiledOver: false);
            return;
        }
        state.Phase = CauldronPhase.LevelUp;
        state.LevelUpUntil = now.AddSeconds(CauldronRules.LevelUpSeconds);
    }

    /// <summary>Expires orders, refills empty ones and ends the level-up break. True when anything changed.</summary>
    internal bool Tick(Room room, CauldronChaosState state, DateTime now)
    {
        if (state.Phase == CauldronPhase.LevelUp)
        {
            if (state.LevelUpUntil is { } until && now < until) return false;
            StartLevel(room, state, state.Level + 1, now);
            return true;
        }
        if (state.Phase != CauldronPhase.Brewing) return false;

        var changed = false;
        foreach (var seat in state.Seats)
        {
            if (seat.Order is { } order && order.ExpiresAt <= now)
            {
                state.Missed++;
                state.Stability = state.Preset == CauldronPreset.Readers ? state.Stability - 1 : Math.Max(1, state.Stability - 1);
                changed = true;
                if (state.Stability <= 0)
                {
                    Finish(room, state, boiledOver: true);
                    return true;
                }
                IssueOrder(room, state, seat, now);
            }
            else if (seat.Order == null)
            {
                IssueOrder(room, state, seat, now);
                changed |= seat.Order != null;
            }
        }
        return changed;
    }

    private static void Finish(Room room, CauldronChaosState state, bool boiledOver)
    {
        state.Phase = CauldronPhase.GameOver;
        state.BoiledOver = boiledOver;
        state.LevelUpUntil = null;
        foreach (var seat in state.Seats) seat.Order = null;
        // Co-op: everyone shares the team's levels.
        foreach (var seat in state.Seats)
        {
            room.RoundScores[seat.PlayerId] = state.LevelsCleared;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == seat.PlayerId);
            if (player != null) player.Score = state.LevelsCleared;
        }
        room.State = GameState.Finished;
        room.RoundEndTime = null;
    }

    private void EnsureTicker(string roomCode)
    {
        if (_serviceProvider == null || !_tickers.TryAdd(roomCode, 0)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (await TickRoomAsync(roomCode)) await Task.Delay(TickInterval);
            }
            finally
            {
                _tickers.TryRemove(roomCode, out _);
            }
        });
    }

    /// <summary>One ticker step under the room lock. False once the game is no longer running, which stops the ticker.</summary>
    internal async Task<bool> TickRoomAsync(string roomCode)
    {
        if (_serviceProvider == null) return false;
        using var scope = _serviceProvider.CreateScope();
        var room = scope.ServiceProvider.GetRequiredService<IRoomService>().GetRoom(roomCode);
        if (room == null) return false;
        var roomService = scope.ServiceProvider.GetRequiredService<IRoomService>();
        var manager = scope.ServiceProvider.GetRequiredService<GameStateManager>();
        Room? historySnapshot = null;
        bool stillPlaying;

        await room.StateLock.WaitAsync();
        try
        {
            if (room.GameType != GameType.CauldronChaos || room.State != GameState.Playing ||
                GetState(room) is not { Phase: CauldronPhase.Brewing or CauldronPhase.LevelUp } state)
                return false;
            if (room.IsPaused) return true;
            if (Tick(room, state, DateTime.UtcNow))
            {
                RoomLifecyclePolicy.Normalize(room);
                // A boil-over or the last level ends the game here, outside RoomService (#238).
                if (GameHistorySnapshot.IsGameOver(room)) historySnapshot = GameHistorySnapshot.Capture(room);
                manager.MarkDirty(room.Code);
            }
            stillPlaying = room.State == GameState.Playing;
        }
        finally
        {
            room.StateLock.Release();
        }

        if (historySnapshot != null) await roomService.RecordGameHistoryAsync(historySnapshot);
        return stillPlaying;
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        foreach (var seat in state.Seats)
        {
            if (seat.PlayerId == oldConnectionId) seat.PlayerId = newConnectionId;
            if (seat.Order?.OwnerId == oldConnectionId) seat.Order.OwnerId = newConnectionId;
        }
        if (room.RoundScores.Remove(oldConnectionId, out var score)) room.RoundScores[newConnectionId] = score;
    }

    private static List<Player> Hands(Room room) => room.Players.Where(p => !p.IsScreen).ToList();

    private List<T> Shuffle<T>(List<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
        return items;
    }

    private static bool TryBool(JsonElement? payload, string name, out bool value)
    {
        value = false;
        if (payload is not { ValueKind: JsonValueKind.Object } element || !element.TryGetProperty(name, out var property) ||
            property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        value = property.GetBoolean();
        return true;
    }

    private static bool TryInt(JsonElement? payload, string name, out int value)
    {
        value = 0;
        return payload is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var property) &&
            property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value);
    }
}

/// <summary>Our own word lists and pictures for Cauldron Chaos panels.</summary>
public static class CauldronContent
{
    public static readonly string[] Adjectives =
    [
        "Bubbling", "Sparkly", "Grumpy", "Wobbly", "Frosty", "Sleepy", "Glowing", "Squeaky", "Fizzy", "Dusty",
        "Twisty", "Giggling", "Soggy", "Crackling", "Velvet", "Hollow", "Minty", "Thunder", "Prickly", "Bouncy"
    ];

    public static readonly string[] Nouns =
    [
        "Newt", "Toadstool", "Moonbeam", "Kettle", "Bellows", "Ladle", "Feather", "Crystal", "Beetle", "Pumpkin",
        "Lantern", "Gizzard", "Thimble", "Spindle", "Acorn", "Cobweb", "Whisker", "Turnip", "Pebble", "Goblet"
    ];

    public static readonly (string Emoji, string Word)[] Pictures =
    [
        ("🐸", "Frog"), ("🍄", "Mushroom"), ("⭐", "Star"), ("🌙", "Moon"), ("🎃", "Pumpkin"), ("🦉", "Owl"),
        ("🍭", "Lollipop"), ("🐞", "Ladybug"), ("🌈", "Rainbow"), ("🍓", "Strawberry"), ("🐙", "Octopus"),
        ("🦄", "Unicorn"), ("🐝", "Bee"), ("🍪", "Cookie"), ("🐱", "Cat"), ("🐶", "Dog"), ("🐟", "Fish"),
        ("🦋", "Butterfly"), ("🍎", "Apple"), ("🌻", "Sunflower"), ("🚀", "Rocket"), ("🐢", "Turtle"),
        ("🦊", "Fox"), ("🐷", "Pig"), ("🍌", "Banana"), ("🎈", "Balloon"), ("🐰", "Bunny"), ("🐘", "Elephant"),
        ("🍕", "Pizza"), ("❄️", "Snowflake"), ("🦁", "Lion"), ("🐧", "Penguin"), ("🍩", "Donut"), ("🌵", "Cactus"),
        ("🐳", "Whale"), ("🦒", "Giraffe"), ("🧁", "Cupcake"), ("🐌", "Snail"), ("🍉", "Watermelon"), ("🔔", "Bell")
    ];

    public static readonly string[] Colors = ["red", "orange", "yellow", "green", "blue", "purple"];

    public static readonly CauldronControlKind[] TextKinds =
        [CauldronControlKind.Button, CauldronControlKind.Switch, CauldronControlKind.Dial, CauldronControlKind.Button, CauldronControlKind.Switch];
}
