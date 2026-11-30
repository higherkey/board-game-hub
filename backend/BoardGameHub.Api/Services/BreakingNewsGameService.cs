using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services.Games;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BoardGameHub.Api.Services;

/// <summary>
/// Breaking News: a party game of live sabotage. Each story, one player anchors and everyone else writes.
/// Writers secretly fill the blanks of the anchor's script and may write one surprise bulletin.
/// The anchor reads the finished script live, one line at a time, seeing it for the first time,
/// and any writer can interrupt once with their bulletin. Then everyone votes for the best saboteur,
/// and writers say whether the anchor kept a straight face. The host's Rounds setting is the number
/// of stories; the timer is the writing time for each one.
/// The room timer is the writing clock. Screens send TICK so the server can close writing on time,
/// because the platform has no server-side timers. RoomService owns the state lock.
/// </summary>
public partial class BreakingNewsGameService : BaseGameService<BreakingNewsState>
{
    public const int MaxWordLength = 40;
    public const int MaxBulletinLength = 100;
    public const int PointsPerVote = 100;
    public const int PointsPerStraightFace = 50;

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
        changed |= CloseWritingIfTimeIsUp(room, state);
        var payload = action.Payload;
        changed |= action.Type switch
        {
            "SUBMIT_SLOT" => SubmitSlot(state, connectionId, payload),
            "SUBMIT_BULLETIN" => SubmitBulletin(state, connectionId, payload),
            "DONE" => MarkDone(room, state, connectionId, payload),
            "GO_LIVE" => CanDirect(room, state, connectionId) && GoLive(room, state),
            "NEXT_LINE" => CanDirect(room, state, connectionId) && NextLine(state),
            "INTERRUPT" => Interrupt(state, connectionId),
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
        state.ScriptIcon = script.Icon;
        state.ScriptLines = script.Lines.ToList();
        state.Slots = script.Blanks.Select((blank, i) => new ScriptSlot { Id = i, Type = blank.Prompt }).ToList();
        state.Writers = state.PlayerOrder.Where(id => id != anchorId && IsPresentHand(room, id)).ToList();
        state.DoneWriters.Clear();
        state.Bulletins.Clear();
        state.BulletinsPlayed.Clear();
        state.Broadcast.Clear();
        state.CurrentLine = 0;
        state.Votes.Clear();
        state.StraightFace.Clear();
        state.StoryPoints.Clear();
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

    private static bool SubmitBulletin(BreakingNewsState state, string connectionId, JsonElement? payload)
    {
        if (state.Phase != BreakingNewsPhase.Writing || !state.Writers.Contains(connectionId) || payload is not { } body || body.ValueKind != JsonValueKind.Object) return false;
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
        // Writing is over, so the room clock stops; reading the script has no clock.
        room.RoundEndTime = null;
        return true;
    }

    private static BroadcastLine BuildLine(string line, BreakingNewsState state, string anchorName)
    {
        var result = new BroadcastLine();
        var at = 0;
        foreach (Match match in PlaceholderPattern().Matches(line))
        {
            if (match.Index > at) result.Segments.Add(new BroadcastSegment { Text = line[at..match.Index] });
            var key = match.Groups[1].Value;
            if (key == "anchor")
            {
                result.Segments.Add(new BroadcastSegment { Text = anchorName });
            }
            else
            {
                var slot = state.Slots.FirstOrDefault(s => s.Id == int.Parse(key, System.Globalization.CultureInfo.InvariantCulture));
                result.Segments.Add(new BroadcastSegment
                {
                    Text = slot?.CurrentValue ?? "something",
                    AuthorId = slot is { IsFallback: false } ? slot.OwnerId : string.Empty,
                    IsBlank = true
                });
            }
            at = match.Index + match.Length;
        }
        if (at < line.Length) result.Segments.Add(new BroadcastSegment { Text = line[at..] });
        return result;
    }

    // ---------- Broadcast ----------

    private static bool NextLine(BreakingNewsState state)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast) return false;
        if (state.CurrentLine < state.Broadcast.Count - 1)
        {
            state.CurrentLine++;
            return true;
        }
        // That was the sign-off: on to the votes.
        state.Phase = BreakingNewsPhase.Voting;
        return true;
    }

    /// <summary>A writer drops their bulletin in straight after the line being read, once per story.</summary>
    private static bool Interrupt(BreakingNewsState state, string connectionId)
    {
        if (state.Phase != BreakingNewsPhase.Broadcast || state.BulletinsPlayed.Contains(connectionId)) return false;
        if (!state.Bulletins.TryGetValue(connectionId, out var text) || string.IsNullOrWhiteSpace(text)) return false;
        // After the current line and any bulletins already waiting, so interruptions air in the order they came.
        var at = state.CurrentLine + 1;
        while (at < state.Broadcast.Count && !string.IsNullOrEmpty(state.Broadcast[at].BulletinBy)) at++;
        state.Broadcast.Insert(Math.Min(at, state.Broadcast.Count), new BroadcastLine
        {
            BulletinBy = connectionId,
            Segments = { new BroadcastSegment { Text = text, AuthorId = connectionId, IsBlank = true } }
        });
        state.BulletinsPlayed.Add(connectionId);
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
        state.Points.RebindKey(oldConnectionId, newConnectionId);
        foreach (var slot in state.Slots.Where(s => s.OwnerId == oldConnectionId)) slot.OwnerId = newConnectionId;
        foreach (var line in state.Broadcast)
        {
            if (line.BulletinBy == oldConnectionId) line.BulletinBy = newConnectionId;
            foreach (var segment in line.Segments.Where(s => s.AuthorId == oldConnectionId)) segment.AuthorId = newConnectionId;
        }
        room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
    }
}
