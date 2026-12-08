using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services.Games;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Breaking News: a party game of live sabotage. Each story, one player anchors and everyone else writes.
/// Writers secretly fill the blanks of the anchor's script (and may draft a bulletin), then the story goes live:
/// the teleprompter scrolls by itself and writers swap words in lines the anchor hasn't reached yet.
/// Everyone but the anchor can laugh at the line on air, which scores the writers whose words are in it,
/// and two laughs earn a writer one Breaking News interrupt that cuts in after the current line.
/// Then everyone votes for the best saboteur, and writers say whether the anchor kept a straight face.
/// The host's Rounds setting is the number of stories; the timer is the writing time for each one.
/// The room timer is the writing clock, then the broadcast clock (see BreakingNewsState for the timing).
/// Screens send TICK so the server moves on at the right time, because the platform has no server-side timers.
/// RoomService owns the state lock.
/// </summary>
public partial class BreakingNewsGameService : BaseGameService<BreakingNewsState>
{
    public const int MaxWordLength = 40;
    public const int MaxBulletinLength = 100;
    public const int PointsPerVote = 100;
    public const int PointsPerStraightFace = 50;
    public const int PointsPerLaugh = 10;
    /// <summary>Live word swaps each writer gets per story.</summary>
    public const int EditsPerStory = 4;
    /// <summary>Laughs at a writer's words that earn them a Breaking News interrupt.</summary>
    public const int LaughsForBreaking = 2;
    /// <summary>Shortest time on screen for a line, so short lines can still be read.</summary>
    public const int MinLineMs = 2500;
    /// <summary>Countdown before the first line rolls.</summary>
    public const int LeadInMs = 3000;
    /// <summary>Lines past the one being read that are already locked, so a word never changes as it's spoken.</summary>
    public const int LockedAhead = 1;
    /// <summary>Speed up: the teleprompter runs at 1.5x for a window (technical difficulties on air).</summary>
    public const double SpeedFast = 1.5;
    /// <summary>Slow down: the teleprompter runs at 0.6x for a window, so the anchor must fill time.</summary>
    public const double SpeedSlow = 0.6;
    /// <summary>How long a speed window lasts, in game time.</summary>
    public const int SpeedWindowMs = 10_000;
    /// <summary>What a speed window costs from the shared sabotage meter.</summary>
    public const double SpeedCost = 50;
    public const double SabotageMeterMax = 100;
    /// <summary>Meter points that come back per real second.</summary>
    public const double SabotageRefillPerSecond = 5;

    private readonly ILogger<BreakingNewsGameService> _logger;
    private readonly Func<DateTime> _now;
    private readonly Random _random;
    private readonly IReadOnlyList<NewsScript> _scripts;

    public override GameType GameType => GameType.BreakingNews;

    public BreakingNewsGameService(ILogger<BreakingNewsGameService> logger)
        : this(logger, () => DateTime.UtcNow, Random.Shared, BreakingNewsScripts.All) { }

    internal BreakingNewsGameService(ILogger<BreakingNewsGameService> logger, Func<DateTime> now, Random random, IReadOnlyList<NewsScript>? scripts = null)
    {
        _logger = logger;
        _now = now;
        _random = random;
        _scripts = scripts is { Count: > 0 } ? scripts : BreakingNewsScripts.All;
    }

    [GeneratedRegex(@"\{(\d+|anchor)\}")]
    private static partial Regex PlaceholderPattern();

    public override Task StartRound(Room room, GameSettings settings)
    {
        _logger.LogInformation("Starting Breaking News in room {Code}", room.Code);
        var state = new BreakingNewsState
        {
            // The room's Rounds setting is the number of stories; its timer is each story's writing time.
            TotalStories = Math.Clamp(settings.TotalRounds, GameSettings.MinTotalRounds, GameSettings.MaxTotalRounds),
            WritingSeconds = Math.Max(0, settings.TimerDurationSeconds)
        };
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            state.PlayerOrder.Add(player.ConnectionId);
            state.Names[player.ConnectionId] = player.Name;
            state.Points[player.ConnectionId] = 0;
            player.Score = 0;
        }
        // The shared sabotage meter starts full, and carries over between stories.
        state.SabotageMeter = SabotageMeterMax;
        state.SabotageMeterUpdatedAt = _now();
        room.GameData = state;
        room.RoundScores.Clear();
        var firstAnchor = state.PlayerOrder.FirstOrDefault(id => IsConnectedHand(room, id)) ?? state.PlayerOrder.FirstOrDefault();
        StartStory(room, state, firstAnchor ?? string.Empty);
        SyncScores(room, state);
        // RoomService starts the room timer from the settings right after this, which times the first story.
        return Task.CompletedTask;
    }

    public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
    {
        var state = GetState(room);
        if (state == null || action == null || room.State != GameState.Playing || room.IsPaused || state.Phase == BreakingNewsPhase.GameOver)
            return Task.FromResult(false);

        var changed = Reconcile(room, state);
        var now = _now();
        RefillSabotageMeter(state, now);
        changed |= CloseWritingIfTimeIsUp(room, state);
        changed |= AdvanceBroadcast(room, state);
        var payload = action.Payload;
        changed |= action.Type switch
        {
            "SUBMIT_SLOT" => SubmitSlot(state, connectionId, payload),
            "SUBMIT_BULLETIN" => SubmitBulletin(state, connectionId, payload),
            "DONE" => MarkDone(room, state, connectionId, payload),
            "GO_LIVE" => CanDirect(room, state, connectionId) && GoLive(room, state),
            "EDIT_WORD" => EditWord(room, state, connectionId, payload),
            "LAUGH" => Laugh(state, connectionId, payload),
            "INTERRUPT" => Interrupt(room, state, connectionId, payload),
            "SPEED_UP" => StartSpeedWindow(room, state, connectionId, SpeedFast, now),
            "SLOW_DOWN" => StartSpeedWindow(room, state, connectionId, SpeedSlow, now),
            "VOTE" => Vote(room, state, connectionId, payload),
            "CLOSE_VOTING" => CanDirect(room, state, connectionId) && state.Phase == BreakingNewsPhase.Voting && Tally(room, state),
            "NEXT_STORY" => CanDirect(room, state, connectionId) && NextStory(room, state),
            _ => false
        };
        return Task.FromResult(changed);
    }

    /// <summary>The anchor runs the show. The host and a Table can too, so nobody gets stuck if the anchor drops out.</summary>
    private static bool CanDirect(Room room, BreakingNewsState state, string connectionId)
    {
        if (connectionId == state.AnchorConnectionId) return true;
        var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
        return player != null && (player.IsHost || player.IsScreen);
    }

    // ---------- Stories ----------

    private void StartStory(Room room, BreakingNewsState state, string anchorId)
    {
        var scriptIndex = PickScript(state);
        var script = _scripts[scriptIndex];
        state.Phase = BreakingNewsPhase.Writing;
        state.AnchorConnectionId = anchorId;
        state.ScriptIndex = scriptIndex;
        state.ScriptTitle = script.Title;
        state.ScriptIcon = script.LegacyIcon ?? string.Empty;
        state.ScriptIconClass = script.Icon;
        state.ScriptLines = script.Lines.ToList();
        state.Slots = script.Blanks.Select((blank, i) => new ScriptSlot { Id = i, Type = blank.Prompt }).ToList();
        state.Writers = state.PlayerOrder.Where(id => id != anchorId && IsPresentHand(room, id)).ToList();
        state.DoneWriters.Clear();
        state.Bulletins.Clear();
        state.BulletinsPlayed.Clear();
        state.Broadcast.Clear();
        state.CurrentLine = 0;
        state.NextLineId = 0;
        state.EditsLeft.Clear();
        state.Laughs.Clear();
        state.LaughsEarned.Clear();
        state.BreakingEarned.Clear();
        state.Votes.Clear();
        state.StraightFace.Clear();
        state.StoryPoints.Clear();
        state.SpeedSegments.Clear();
        state.BroadcastGameMs = 0;
        DealSlots(state);
    }

    private int PickScript(BreakingNewsState state)
    {
        var unused = Enumerable.Range(0, _scripts.Count).Where(i => !state.UsedScripts.Contains(i)).ToList();
        if (unused.Count == 0)
        {
            // Every script has aired: start the pile again, but not with the one that just aired.
            var last = state.UsedScripts.LastOrDefault(-1);
            state.UsedScripts.Clear();
            unused = Enumerable.Range(0, _scripts.Count).Where(i => i != last || _scripts.Count == 1).ToList();
        }
        var pick = unused[_random.Next(unused.Count)];
        state.UsedScripts.Add(pick);
        return pick;
    }

    /// <summary>Deal the blanks round the writers from a random start, so nobody always gets the first one.</summary>
    private void DealSlots(BreakingNewsState state)
    {
        if (state.Writers.Count == 0) return;
        var writers = state.Writers.OrderBy(_ => _random.Next()).ToList();
        for (var i = 0; i < state.Slots.Count; i++)
            state.Slots[i].OwnerId = writers[i % writers.Count];
    }

    private bool NextStory(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Results) return false;
        state.StoryNumber++;
        StartStory(room, state, NextAnchor(room, state));
        var now = _now();
        room.RoundStartTime = now;
        room.RoundEndTime = state.WritingSeconds > 0 ? now.AddSeconds(state.WritingSeconds) : null;
        return true;
    }

    /// <summary>The next connected Hand after the last anchor, so everyone takes a turn at the desk.</summary>
    private static string NextAnchor(Room room, BreakingNewsState state)
    {
        var order = state.PlayerOrder;
        if (order.Count == 0) return string.Empty;
        var start = order.IndexOf(state.AnchorConnectionId);
        for (var step = 1; step <= order.Count; step++)
        {
            var candidate = order[(start + step + order.Count) % order.Count];
            if (IsConnectedHand(room, candidate)) return candidate;
        }
        return order[(start + 1 + order.Count) % order.Count];
    }

    // ---------- Writing ----------

    private static bool SubmitSlot(BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Writing || payload is not { } body || body.ValueKind != JsonValueKind.Object) return false;
        if (!body.TryGetProperty("slotId", out var idProp) || !idProp.TryGetInt32(out var slotId)) return false;
        var slot = state.Slots.FirstOrDefault(s => s.Id == slotId);
        if (slot == null || slot.OwnerId != connectionId) return false;
        var value = Clean(body.TryGetProperty("value", out var valueProp) && valueProp.ValueKind == JsonValueKind.String ? valueProp.GetString() : null, MaxWordLength);
        if (slot.CurrentValue == value) return false;
        slot.CurrentValue = value;
        slot.IsFallback = false;
        return true;
    }

    /// <summary>Bulletins can be drafted while writing and rewritten on air, until they're used.</summary>
    private static bool SubmitBulletin(BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase is not (BreakingNewsPhase.Writing or BreakingNewsPhase.Broadcast) || state.BulletinsPlayed.Contains(connectionId)) return false;
        if (!state.Writers.Contains(connectionId) || payload is not { } body || body.ValueKind != JsonValueKind.Object) return false;
        var text = Clean(body.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String ? textProp.GetString() : null, MaxBulletinLength);
        if (text.Length == 0) return state.Bulletins.Remove(connectionId);
        if (state.Bulletins.GetValueOrDefault(connectionId) == text) return false;
        state.Bulletins[connectionId] = text;
        return true;
    }

    private bool MarkDone(Room room, BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Writing || !state.Writers.Contains(connectionId)) return false;
        var done = payload is not { ValueKind: JsonValueKind.Object } body || !body.TryGetProperty("done", out var doneProp) || doneProp.ValueKind != JsonValueKind.False;
        bool changed;
        if (done)
        {
            changed = !state.DoneWriters.Contains(connectionId);
            if (changed) state.DoneWriters.Add(connectionId);
        }
        else
        {
            changed = state.DoneWriters.Remove(connectionId);
        }
        // Everyone still here is done: no need to wait for the clock.
        if (done && AllConnectedWritersDone(room, state)) GoLive(room, state);
        return changed;
    }

    private static bool AllConnectedWritersDone(Room room, BreakingNewsState state)
    {
        var connected = state.Writers.Where(id => IsConnectedHand(room, id)).ToList();
        return connected.Count > 0 && connected.All(state.DoneWriters.Contains);
    }

    private bool CloseWritingIfTimeIsUp(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Writing || room.RoundEndTime is not { } ends || _now() < ends) return false;
        return GoLive(room, state);
    }

    /// <summary>Stop writing and put the story on air. Empty blanks get the newsroom's spare word.</summary>
    private bool GoLive(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Writing) return false;
        var script = _scripts[Math.Clamp(state.ScriptIndex, 0, _scripts.Count - 1)];
        foreach (var slot in state.Slots.Where(s => string.IsNullOrWhiteSpace(s.CurrentValue)))
        {
            slot.CurrentValue = slot.Id >= 0 && slot.Id < script.Blanks.Length ? script.Blanks[slot.Id].Fallback : "something";
            slot.IsFallback = true;
        }
        var anchorName = state.Names.GetValueOrDefault(state.AnchorConnectionId, "your anchor");
        state.Broadcast = state.ScriptLines.Select(line => BuildLine(line, state, anchorName)).ToList();
        state.CurrentLine = 0;
        state.Phase = BreakingNewsPhase.Broadcast;
        foreach (var writer in state.Writers) state.EditsLeft[writer] = EditsPerStory;
        // The room clock becomes the broadcast clock: a short countdown, then the script rolls.
        var now = _now();
        room.IsPaused = false;
        room.TimeRemainingWhenPaused = null;
        room.RoundStartTime = now;
        state.SpeedSegments.Clear();
        state.BroadcastGameMs = TotalMs(state);
        room.RoundEndTime = now.AddMilliseconds(LeadInMs + state.BroadcastGameMs);
        return true;
    }

    private static BroadcastLine BuildLine(string line, BreakingNewsState state, string anchorName)
    {
        var result = new BroadcastLine { Id = state.NextLineId++ };
        var at = 0;
        var spaceNext = false;
        foreach (Match match in PlaceholderPattern().Matches(line))
        {
            if (match.Index > at) spaceNext = AddWords(result, line[at..match.Index], spaceNext);
            var key = match.Groups[1].Value;
            if (key == "anchor")
            {
                result.Segments.Add(new BroadcastSegment { Text = anchorName, SpaceBefore = spaceNext });
            }
            else
            {
                var slot = state.Slots.FirstOrDefault(s => s.Id == int.Parse(key, System.Globalization.CultureInfo.InvariantCulture));
                result.Segments.Add(new BroadcastSegment
                {
                    Text = slot?.CurrentValue ?? "something",
                    AuthorId = slot is { IsFallback: false } ? slot.OwnerId : string.Empty,
                    IsBlank = true,
                    SpaceBefore = spaceNext
                });
            }
            spaceNext = false;
            at = match.Index + match.Length;
        }
        if (at < line.Length) AddWords(result, line[at..], spaceNext);
        if (result.Segments.Count > 0) result.Segments[0].SpaceBefore = false;
        return result;
    }

    /// <summary>
    /// Splits the script's own text into words, so writers can swap any of them. Returns whether the text ended
    /// in a space, which is whether the next piece (a blank) has a space before it.
    /// </summary>
    private static bool AddWords(BroadcastLine line, string text, bool spaceBeforeFirst)
    {
        foreach (Match word in WordPattern().Matches(text))
        {
            var spaceBefore = word.Index == 0 ? spaceBeforeFirst : char.IsWhiteSpace(text[word.Index - 1]);
            line.Segments.Add(new BroadcastSegment { Text = word.Value, SpaceBefore = spaceBefore });
        }
        return text.Length > 0 && char.IsWhiteSpace(text[^1]);
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex WordPattern();

    // ---------- Broadcast timing ----------

    /// <summary>How long a line stays on the teleprompter.</summary>
    internal static int LineMs(BreakingNewsState state, BroadcastLine line)
    {
        var words = line.Segments.Sum(s => s.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        return Math.Max(MinLineMs, words * state.MsPerWord);
    }

    internal static long TotalMs(BreakingNewsState state) => state.Broadcast.Sum(line => (long)LineMs(state, line));

    /// <summary>
    /// The line on the teleprompter at this moment. Game time comes from the room's clock (the end is when the
    /// broadcast's game time runs out, and while paused the clock stands still), and speed windows turn game time
    /// into how far the script has moved. Returns Broadcast.Count once it's over.
    /// </summary>
    internal int LineAt(Room room, BreakingNewsState state)
    {
        if (room.RoundEndTime is null) return state.CurrentLine;
        var moved = NormalMsAt(state, GameMsAt(room, state, _now()));
        if (moved < 0) return 0;
        double at = 0;
        for (var i = 0; i < state.Broadcast.Count; i++)
        {
            at += LineMs(state, state.Broadcast[i]);
            if (moved < at) return i;
        }
        return state.Broadcast.Count;
    }

    /// <summary>Game time into the broadcast (negative during the lead-in), from the room's clock.</summary>
    internal static double GameMsAt(Room room, BreakingNewsState state, DateTime now)
    {
        var remaining = room.IsPaused && room.TimeRemainingWhenPaused is { } left
            ? left.TotalMilliseconds
            : room.RoundEndTime is { } ends ? (ends - now).TotalMilliseconds : 0;
        return state.BroadcastGameMs - remaining;
    }

    /// <summary>How far the script has moved, at normal speed, after this much game time. Speed windows change the rate.</summary>
    internal static double NormalMsAt(BreakingNewsState state, double gameMs)
    {
        if (gameMs <= 0) return gameMs;
        double moved = 0, cursor = 0;
        foreach (var seg in state.SpeedSegments.OrderBy(s => s.StartMs))
        {
            if (seg.StartMs > cursor)
            {
                var gap = Math.Min(gameMs, seg.StartMs) - cursor;
                moved += gap;
                cursor += gap;
            }
            if (cursor >= gameMs) break;
            var span = Math.Min(gameMs, seg.EndMs) - cursor;
            if (span > 0)
            {
                moved += span * seg.Speed;
                cursor += span;
            }
            if (cursor >= gameMs) break;
        }
        return moved + (gameMs - cursor);
    }

    /// <summary>The game time it takes for the script to move normalMs, starting at fromGameMs.</summary>
    internal static double GameMsToMove(BreakingNewsState state, double fromGameMs, double normalMs)
    {
        var cursor = fromGameMs;
        var left = normalMs;
        while (left > 1e-9)
        {
            var speed = 1.0;
            double next = double.PositiveInfinity;
            foreach (var seg in state.SpeedSegments)
            {
                if (seg.StartMs <= cursor && cursor < seg.EndMs) speed = seg.Speed;
                if (seg.StartMs > cursor) next = Math.Min(next, seg.StartMs);
                if (seg.EndMs > cursor) next = Math.Min(next, seg.EndMs);
            }
            var span = next - cursor;
            if (left <= span * speed) return cursor + left / speed - fromGameMs;
            left -= span * speed;
            cursor = next;
        }
        return cursor - fromGameMs;
    }

    /// <summary>
    /// Re-times the end after a change ahead (a speed window, a longer line, an interrupt). The script keeps the
    /// place it has reached; only the rest of the broadcast is moved, so lines already read never change.
    /// </summary>
    internal static void RescheduleBroadcast(Room room, BreakingNewsState state, DateTime now)
    {
        if (room.RoundEndTime is null && room.TimeRemainingWhenPaused is null) return;
        var at = GameMsAt(room, state, now);
        var from = Math.Max(0, at);
        var normalLeft = Math.Max(0, TotalMs(state) - NormalMsAt(state, from));
        state.BroadcastGameMs = from + GameMsToMove(state, from, normalLeft);
        var remaining = TimeSpan.FromMilliseconds(state.BroadcastGameMs - at);
        if (room.IsPaused && room.TimeRemainingWhenPaused is not null) room.TimeRemainingWhenPaused = remaining;
        else room.RoundEndTime = now + remaining;
    }

    /// <summary>The sabotage meter comes back over real time, up to its maximum.</summary>
    internal static void RefillSabotageMeter(BreakingNewsState state, DateTime now)
    {
        if (state.SabotageMeterUpdatedAt is { } last && now > last)
            state.SabotageMeter = Math.Min(SabotageMeterMax, state.SabotageMeter + (now - last).TotalSeconds * SabotageRefillPerSecond);
        state.SabotageMeterUpdatedAt = now;
    }

    /// <summary>Catches the server up with the teleprompter, and opens the vote once the last line has played.</summary>
    private bool AdvanceBroadcast(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast) return false;
        var line = LineAt(room, state);
        if (line >= state.Broadcast.Count) return FinishBroadcast(room, state);
        if (line == state.CurrentLine) return false;
        state.CurrentLine = line;
        return true;
    }

    private static bool FinishBroadcast(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast) return false;
        state.CurrentLine = Math.Max(0, state.Broadcast.Count - 1);
        state.Phase = BreakingNewsPhase.Voting;
        room.RoundEndTime = null;
        room.TimeRemainingWhenPaused = null;
        return true;
    }

    // ---------- Broadcast: live sabotage ----------

    /// <summary>A writer swaps one word in a line the anchor hasn't reached yet.</summary>
    private bool EditWord(Room room, BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast || !state.Writers.Contains(connectionId)) return false;
        if (state.EditsLeft.GetValueOrDefault(connectionId) <= 0 || payload is not { ValueKind: JsonValueKind.Object } body) return false;
        if (!body.TryGetProperty("lineId", out var lineProp) || !lineProp.TryGetInt32(out var lineId)) return false;
        if (!body.TryGetProperty("index", out var indexProp) || !indexProp.TryGetInt32(out var index)) return false;
        var text = Clean(body.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String ? textProp.GetString() : null, MaxWordLength);
        if (text.Length == 0) return false;

        var at = state.Broadcast.FindIndex(l => l.Id == lineId);
        if (at <= state.CurrentLine + LockedAhead) return false;
        var line = state.Broadcast[at];
        if (index < 0 || index >= line.Segments.Count) return false;
        var segment = line.Segments[index];
        if (segment.Text == text) return false;

        if (string.IsNullOrEmpty(segment.EditedBy)) segment.Original = segment.Text;
        segment.Text = text;
        segment.EditedBy = connectionId;
        segment.AuthorId = connectionId;
        segment.IsBlank = true;
        state.EditsLeft[connectionId] = state.EditsLeft.GetValueOrDefault(connectionId) - 1;
        RescheduleBroadcast(room, state, _now());
        return true;
    }

    /// <summary>
    /// Anyone but the anchor laughs at the line on air (or the one just read), once per line. Each writer with
    /// words in it gets the laugh, and their second laugh earns them a Breaking News interrupt.
    /// </summary>
    private static bool Laugh(BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast || connectionId == state.AnchorConnectionId || !state.PlayerOrder.Contains(connectionId)) return false;
        if (payload is not { ValueKind: JsonValueKind.Object } body || !body.TryGetProperty("lineId", out var lineProp) || !lineProp.TryGetInt32(out var lineId)) return false;
        var at = state.Broadcast.FindIndex(l => l.Id == lineId);
        if (at < 0 || at > state.CurrentLine || at < state.CurrentLine - 1) return false;
        var key = $"{lineId}:{connectionId}";
        if (state.Laughs.Contains(key)) return false;
        state.Laughs.Add(key);
        var authors = state.Broadcast[at].Segments.Select(s => s.AuthorId)
            .Where(id => !string.IsNullOrEmpty(id) && id != connectionId).Distinct();
        foreach (var author in authors)
        {
            var laughs = state.LaughsEarned[author] = state.LaughsEarned.GetValueOrDefault(author) + 1;
            if (laughs >= LaughsForBreaking && !state.BreakingEarned.Contains(author) && !state.BulletinsPlayed.Contains(author))
                state.BreakingEarned.Add(author);
        }
        return true;
    }

    /// <summary>A writer who earned it cuts in with Breaking News right after the line being read, once per story.</summary>
    private bool Interrupt(Room room, BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast || !state.BreakingEarned.Contains(connectionId) || state.BulletinsPlayed.Contains(connectionId)) return false;
        var typed = payload is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String
            ? Clean(textProp.GetString(), MaxBulletinLength) : string.Empty;
        var text = typed.Length > 0 ? typed : state.Bulletins.GetValueOrDefault(connectionId, string.Empty);
        if (string.IsNullOrWhiteSpace(text)) return false;
        state.Bulletins[connectionId] = text;

        // After the current line and any bulletins already waiting, so interruptions air in the order they came.
        var at = state.CurrentLine + 1;
        while (at < state.Broadcast.Count && !string.IsNullOrEmpty(state.Broadcast[at].BulletinBy)) at++;
        var line = new BroadcastLine { Id = state.NextLineId++, BulletinBy = connectionId };
        AddWords(line, text, false);
        foreach (var segment in line.Segments)
        {
            segment.AuthorId = connectionId;
            segment.IsBlank = true;
        }
        state.Broadcast.Insert(Math.Min(at, state.Broadcast.Count), line);
        state.BulletinsPlayed.Add(connectionId);
        RescheduleBroadcast(room, state, _now());
        return true;
    }

    /// <summary>
    /// A writer speeds up or slows down the script for one window, paid for from the shared sabotage meter. A new
    /// window replaces any planned from here on, and the broadcast is re-timed around it.
    /// </summary>
    private bool StartSpeedWindow(Room room, BreakingNewsState state, string connectionId, double speed, DateTime now)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast || connectionId == state.AnchorConnectionId || !state.Writers.Contains(connectionId)) return false;
        if (state.SabotageMeter < SpeedCost) return false;
        var at = GameMsAt(room, state, now);
        if (at < 0 || at >= state.BroadcastGameMs) return false;

        state.SpeedSegments.RemoveAll(s => s.StartMs >= at);
        foreach (var seg in state.SpeedSegments.Where(s => s.EndMs > at)) seg.EndMs = at;
        state.SpeedSegments.Add(new SpeedSegment { StartMs = at, EndMs = at + SpeedWindowMs, Speed = speed });
        state.SpeedSegments = state.SpeedSegments.OrderBy(s => s.StartMs).ToList();
        state.SabotageMeter -= SpeedCost;
        RescheduleBroadcast(room, state, now);
        return true;
    }

    // ---------- Voting ----------

    private bool Vote(Room room, BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Voting || !state.PlayerOrder.Contains(connectionId)) return false;
        if (payload is not { ValueKind: JsonValueKind.Object } body) return false;
        if (!body.TryGetProperty("writerId", out var writerProp) || writerProp.ValueKind != JsonValueKind.String) return false;
        var writerId = writerProp.GetString() ?? string.Empty;
        if (writerId == connectionId || !state.Writers.Contains(writerId)) return false;

        state.Votes[connectionId] = writerId;
        if (state.Writers.Contains(connectionId) && body.TryGetProperty("straightFace", out var faceProp)
            && faceProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            state.StraightFace[connectionId] = faceProp.GetBoolean();
        }
        if (EveryVoterHasVoted(room, state)) Tally(room, state);
        return true;
    }

    /// <summary>Everyone still here who has someone to vote for has voted.</summary>
    private static bool EveryVoterHasVoted(Room room, BreakingNewsState state) =>
        state.PlayerOrder
            .Where(id => IsConnectedHand(room, id))
            .Where(id => state.Writers.Any(w => w != id))
            .All(state.Votes.ContainsKey);

    private static bool Tally(Room room, BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Voting) return false;
        state.StoryPoints.Clear();
        foreach (var id in state.PlayerOrder) state.StoryPoints[id] = 0;
        foreach (var writerId in state.Votes.Values)
            state.StoryPoints[writerId] = state.StoryPoints.GetValueOrDefault(writerId) + PointsPerVote;
        foreach (var (writerId, laughs) in state.LaughsEarned)
            state.StoryPoints[writerId] = state.StoryPoints.GetValueOrDefault(writerId) + laughs * PointsPerLaugh;
        var keptItTogether = state.StraightFace.Count(kv => kv.Value && state.Writers.Contains(kv.Key));
        if (!string.IsNullOrEmpty(state.AnchorConnectionId))
            state.StoryPoints[state.AnchorConnectionId] = state.StoryPoints.GetValueOrDefault(state.AnchorConnectionId) + keptItTogether * PointsPerStraightFace;
        foreach (var (id, points) in state.StoryPoints)
            state.Points[id] = state.Points.GetValueOrDefault(id) + points;
        SyncScores(room, state);

        if (state.StoryNumber >= state.TotalStories)
        {
            state.Phase = BreakingNewsPhase.GameOver;
            var best = state.PlayerOrder.Count == 0 ? 0 : state.PlayerOrder.Max(id => state.Points.GetValueOrDefault(id));
            state.WinnerIds = state.PlayerOrder.Where(id => state.Points.GetValueOrDefault(id) == best).ToList();
            // The stories, not the room's round count, decide when the game is over.
            room.State = GameState.Finished;
            room.ResultPhase = ResultPhase.GameOver;
            room.RoundEndTime = null;
            return true;
        }
        state.Phase = BreakingNewsPhase.Results;
        return true;
    }

    // ---------- Players ----------

    /// <summary>Seat Hands that joined mid-game (they write from the next story) and keep names current.</summary>
    private static bool Reconcile(Room room, BreakingNewsState state)
    {
        var changed = false;
        foreach (var player in room.Players.Where(p => !p.IsScreen))
        {
            if (!state.PlayerOrder.Contains(player.ConnectionId))
            {
                state.PlayerOrder.Add(player.ConnectionId);
                state.Points.TryAdd(player.ConnectionId, 0);
                changed = true;
            }
            if (state.Names.GetValueOrDefault(player.ConnectionId) != player.Name)
            {
                state.Names[player.ConnectionId] = player.Name;
                changed = true;
            }
        }
        if (changed) SyncScores(room, state);
        return changed;
    }

    private static bool IsPresentHand(Room room, string connectionId) =>
        room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen);

    private static bool IsConnectedHand(Room room, string connectionId) =>
        !string.IsNullOrEmpty(connectionId) &&
        room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

    private static string Clean(string? text, int maxLength)
    {
        var value = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return value.Length > maxLength ? value[..maxLength].TrimEnd() : value;
    }

    private static void SyncScores(Room room, BreakingNewsState state)
    {
        foreach (var id in state.PlayerOrder)
        {
            var points = state.Points.GetValueOrDefault(id);
            room.RoundScores[id] = points;
            var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
            if (player != null) player.Score = points;
        }
    }

    public override Task CalculateScores(Room room)
    {
        var state = GetState(room);
        if (state != null) SyncScores(room, state);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The host's End Round, or the room timer running out: close whatever the newsroom is waiting on.
    /// Writing goes live, voting is counted. The stories, not this, decide when the game ends.
    /// </summary>
    public override Task EndRound(Room room)
    {
        var state = GetState(room);
        if (state == null) return Task.CompletedTask;
        if (state.Phase == BreakingNewsPhase.Writing) GoLive(room, state);
        else if (state.Phase == BreakingNewsPhase.Broadcast) FinishBroadcast(room, state);
        else if (state.Phase == BreakingNewsPhase.Voting) Tally(room, state);
        SyncScores(room, state);
        return Task.CompletedTask;
    }

    public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
    {
        var state = GetState(room);
        if (state == null) return;
        if (state.AnchorConnectionId == oldConnectionId) state.AnchorConnectionId = newConnectionId;
        state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
        state.Writers.RebindItems(oldConnectionId, newConnectionId);
        state.DoneWriters.RebindItems(oldConnectionId, newConnectionId);
        state.BulletinsPlayed.RebindItems(oldConnectionId, newConnectionId);
        state.WinnerIds.RebindItems(oldConnectionId, newConnectionId);
        state.Names.RebindKey(oldConnectionId, newConnectionId);
        state.Bulletins.RebindKey(oldConnectionId, newConnectionId);
        state.Votes.RebindKey(oldConnectionId, newConnectionId);
        state.Votes.RebindValues(oldConnectionId, newConnectionId);
        state.StraightFace.RebindKey(oldConnectionId, newConnectionId);
        state.StoryPoints.RebindKey(oldConnectionId, newConnectionId);
        state.EditsLeft.RebindKey(oldConnectionId, newConnectionId);
        state.LaughsEarned.RebindKey(oldConnectionId, newConnectionId);
        state.BreakingEarned.RebindItems(oldConnectionId, newConnectionId);
        for (var i = 0; i < state.Laughs.Count; i++)
            if (state.Laughs[i].EndsWith(":" + oldConnectionId, StringComparison.Ordinal))
                state.Laughs[i] = state.Laughs[i][..^oldConnectionId.Length] + newConnectionId;
        state.Points.RebindKey(oldConnectionId, newConnectionId);
        foreach (var slot in state.Slots.Where(s => s.OwnerId == oldConnectionId)) slot.OwnerId = newConnectionId;
        foreach (var line in state.Broadcast)
        {
            if (line.BulletinBy == oldConnectionId) line.BulletinBy = newConnectionId;
            foreach (var segment in line.Segments)
            {
                if (segment.AuthorId == oldConnectionId) segment.AuthorId = newConnectionId;
                if (segment.EditedBy == oldConnectionId) segment.EditedBy = newConnectionId;
            }
        }
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}
