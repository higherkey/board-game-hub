using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BoardGameHub.Api.Models;
using Microsoft.Extensions.Logging;

namespace BoardGameHub.Api.Services
{
    /// <summary>
    /// Great Minds: a cooperative, silent card game. Every level each Hand gets that many cards from 1 to 100,
    /// and the team must lay them all on one stack in rising order with no turns and no talking.
    /// A card played while someone holds a lower one costs a life and throws the lower cards away.
    /// A Sync, once everyone agrees, lays each Hand's lowest card face up.
    /// Table devices watch and hold no cards. RoomService owns the state lock.
    /// </summary>
    public class GreatMindsGameService : BaseGameService<GreatMindsGameState>
    {
        public const int HighestCard = 100;
        public const int StartingSyncTokens = 1;
        private const int MinHands = 2;
        private const int MaxHands = 4;

        private readonly ILogger<GreatMindsGameService> _logger;
        private readonly Random _random;

        public override GameType GameType => GameType.GreatMinds;

        public GreatMindsGameService(ILogger<GreatMindsGameService> logger) : this(logger, Random.Shared) { }

        internal GreatMindsGameService(ILogger<GreatMindsGameService> logger, Random random)
        {
            _logger = logger;
            _random = random;
        }

        public override Task StartRound(Room room, GameSettings settings)
        {
            _logger.LogInformation("Starting Great Minds in room {Code}", room.Code);
            var hands = ConnectedHands(room).ToList();
            var state = new GreatMindsGameState
            {
                // One life per player keeps a bigger team, with more cards in play, about as forgiving as a small one.
                Lives = Math.Max(1, hands.Count),
                SyncTokens = StartingSyncTokens,
                TargetLevel = hands.Count switch { 3 => 10, 4 => 8, _ => GreatMindsGameState.FinalLevel }
            };
            foreach (var player in room.Players.Where(p => !p.IsScreen)) player.Score = 0;
            room.GameData = state;
            room.RoundScores.Clear();
            // Time is the only signal in this game, so the room shows no clock.
            settings.TimerDurationSeconds = 0;
            Deal(room, state);
            SyncScores(room, state);
            return Task.CompletedTask;
        }

        public override Task<bool> HandleAction(Room room, GameAction action, string connectionId)
        {
            var state = GetState(room);
            if (state == null || room.IsPaused || state.IsGameOver) return Task.FromResult(false);

            var changed = Reconcile(room, state);
            if (state.IsGameOver) return Task.FromResult(changed);

            changed |= action.Type switch
            {
                "READY" => Ready(room, state, connectionId),
                "PLAY_CARD" => TryReadCard(action, out var card) && PlayCard(room, state, connectionId, card),
                "PROPOSE_SYNC" or "SYNC_TOKEN" => ProposeSync(room, state, connectionId),
                "AGREE_SYNC" => AgreeSync(room, state, connectionId),
                "DECLINE_SYNC" => DeclineSync(state, connectionId),
                _ => false
            };
            return Task.FromResult(changed);
        }

        private static bool TryReadCard(GameAction action, out int card)
        {
            card = 0;
            return action.Payload.HasValue
                && action.Payload.Value.TryGetProperty("cardValue", out var prop)
                && prop.ValueKind == System.Text.Json.JsonValueKind.Number
                && prop.TryGetInt32(out card);
        }

        /// <summary>A Hand says it is focused. Play opens once every connected Hand at the table has said so.</summary>
        internal bool Ready(Room room, GreatMindsGameState state, string connectionId)
        {
            if (state.Phase != GreatMindsPhase.Focus || !state.PlayerOrder.Contains(connectionId)) return false;
            if (!state.ReadyIds.Contains(connectionId)) state.ReadyIds.Add(connectionId);
            if (state.PlayerOrder.Where(id => IsConnectedHand(room, id)).All(state.ReadyIds.Contains))
            {
                state.Phase = GreatMindsPhase.Playing;
                state.ReadyIds.Clear();
                state.LastMiss = null;
                state.LastSync = null;
                state.RewardForLevel = null;
                state.Mark(GreatMindsMoment.LevelStart);
            }
            return true;
        }

        internal bool PlayCard(Room room, GreatMindsGameState state, string connectionId, int cardValue)
        {
            // A Sync vote pauses play, so nobody plays into a vote they have not answered.
            if (state.Phase != GreatMindsPhase.Playing || state.SyncProposal != null) return false;
            if (!state.PlayerHands.TryGetValue(connectionId, out var hand) || hand.Count == 0) return false;
            // Only your lowest card can be played: playing a higher one first could never help the team.
            if (hand[0] != cardValue) return false;

            hand.RemoveAt(0);
            state.TopCard = cardValue;
            state.PlayedCards.Add(cardValue);

            var lower = new Dictionary<string, List<int>>();
            foreach (var (id, cards) in state.PlayerHands)
            {
                var missed = cards.Where(c => c < cardValue).ToList();
                if (missed.Count == 0) continue;
                lower[id] = missed;
                cards.RemoveAll(c => c < cardValue);
            }

            if (lower.Count == 0)
            {
                state.Mark(GreatMindsMoment.Played, connectionId);
            }
            else
            {
                state.Lives = Math.Max(0, state.Lives - 1);
                state.LastMiss = new GreatMindsMiss { PlayedBy = connectionId, PlayedCard = cardValue, Discarded = lower };
                state.LastSync = null;
                if (state.Lives == 0)
                {
                    EndGame(room, state, won: false);
                    return true;
                }
                state.Mark(GreatMindsMoment.Miss, connectionId);
            }

            if (state.IsLevelComplete)
            {
                ClearLevel(room, state);
            }
            else if (lower.Count > 0)
            {
                // After a miss the team stops, looks at what went wrong, and refocuses together.
                state.Phase = GreatMindsPhase.Focus;
                state.ReadyIds.Clear();
            }
            return true;
        }

        internal bool ProposeSync(Room room, GreatMindsGameState state, string connectionId)
        {
            if (state.Phase != GreatMindsPhase.Playing || state.SyncTokens <= 0 || state.SyncProposal != null) return false;
            if (!state.PlayerOrder.Contains(connectionId)) return false;
            state.SyncProposal = new GreatMindsSyncProposal { ProposedBy = connectionId, Agreed = { connectionId } };
            state.Mark(GreatMindsMoment.SyncProposed, connectionId);
            ResolveSync(room, state);
            return true;
        }

        internal bool AgreeSync(Room room, GreatMindsGameState state, string connectionId)
        {
            if (state.SyncProposal is not { } proposal || !state.PlayerOrder.Contains(connectionId)) return false;
            if (!proposal.Agreed.Contains(connectionId)) proposal.Agreed.Add(connectionId);
            ResolveSync(room, state);
            return true;
        }

        /// <summary>Any one player can say no, and the proposer can take it back. The token is kept.</summary>
        internal static bool DeclineSync(GreatMindsGameState state, string connectionId)
        {
            if (state.SyncProposal == null || !state.PlayerOrder.Contains(connectionId)) return false;
            state.SyncProposal = null;
            state.Mark(GreatMindsMoment.SyncDeclined, connectionId);
            return true;
        }

        /// <summary>Runs the Sync once everyone who still holds cards, and is connected, has agreed.</summary>
        private void ResolveSync(Room room, GreatMindsGameState state)
        {
            if (state.SyncProposal is not { } proposal) return;
            var needed = state.PlayerOrder.Where(id => IsConnectedHand(room, id) && state.PlayerHands.GetValueOrDefault(id)?.Count > 0);
            if (!needed.All(proposal.Agreed.Contains)) return;

            state.SyncProposal = null;
            state.SyncTokens--;
            var laid = new Dictionary<string, int>();
            foreach (var (id, cards) in state.PlayerHands)
            {
                if (cards.Count == 0) continue;
                laid[id] = cards[0];
                cards.RemoveAt(0);
            }
            state.LastSync = laid;
            state.LastMiss = null;
            state.Mark(GreatMindsMoment.Synced, proposal.ProposedBy);
            if (state.IsLevelComplete) ClearLevel(room, state);
        }

        private void ClearLevel(Room room, GreatMindsGameState state)
        {
            state.LevelsCleared = Math.Max(state.LevelsCleared, state.CurrentLevel);
            state.SyncProposal = null;
            if (state.CurrentLevel >= state.TargetLevel)
            {
                EndGame(room, state, won: true);
                return;
            }

            state.RewardForLevel = null;
            if (GreatMindsGameState.RewardLevels.Contains(state.CurrentLevel))
            {
                state.Lives++;
                state.SyncTokens++;
                state.RewardForLevel = state.CurrentLevel;
            }
            state.CurrentLevel++;
            Deal(room, state);
            state.Mark(GreatMindsMoment.LevelCleared);
            SyncScores(room, state);
        }

        /// <summary>Seats every connected Hand and deals the level, one card per level number each.</summary>
        private void Deal(Room room, GreatMindsGameState state)
        {
            state.Phase = GreatMindsPhase.Focus;
            state.ReadyIds.Clear();
            state.TopCard = 0;
            state.PlayedCards.Clear();
            state.PlayerHands.Clear();
            state.PlayerOrder.Clear();

            var hands = ConnectedHands(room).Take(MaxHands).ToList();
            if (hands.Count == 0) hands = room.Players.Where(p => !p.IsScreen).Take(MaxHands).ToList();
            var deck = Enumerable.Range(1, HighestCard).OrderBy(_ => _random.Next()).ToList();
            // The catalogue caps the table at 4 Hands, so 12 cards each always fit. Guard a bigger table anyway.
            var perHand = Math.Min(state.CurrentLevel, hands.Count == 0 ? 0 : HighestCard / hands.Count);
            var next = 0;
            foreach (var player in hands)
            {
                state.PlayerOrder.Add(player.ConnectionId);
                state.Names[player.ConnectionId] = player.Name;
                state.PlayerHands[player.ConnectionId] = deck.Skip(next).Take(perHand).OrderBy(c => c).ToList();
                next += perHand;
            }
        }

        /// <summary>Drops Hands that left the room (their cards go with them) and keeps names current.</summary>
        private bool Reconcile(Room room, GreatMindsGameState state)
        {
            var changed = false;
            foreach (var id in state.PlayerOrder.ToList())
            {
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == id && !p.IsScreen);
                if (player == null)
                {
                    state.PlayerOrder.Remove(id);
                    state.PlayerHands.Remove(id);
                    state.ReadyIds.Remove(id);
                    state.SyncProposal?.Agreed.Remove(id);
                    changed = true;
                    continue;
                }
                if (state.Names.GetValueOrDefault(id) != player.Name)
                {
                    state.Names[id] = player.Name;
                    changed = true;
                }
            }
            if (!changed) return false;

            if (state.PlayerOrder.Count == 0) return true;
            if (state.Phase == GreatMindsPhase.Playing && state.IsLevelComplete) ClearLevel(room, state);
            else if (state.SyncProposal != null) ResolveSync(room, state);
            return true;
        }

        private static void EndGame(Room room, GreatMindsGameState state, bool won)
        {
            state.Phase = GreatMindsPhase.GameOver;
            state.Won = won;
            state.SyncProposal = null;
            state.ReadyIds.Clear();
            state.Mark(won ? GreatMindsMoment.Won : GreatMindsMoment.Lost);
            SyncScores(room, state);
            // The cards, not a timer or round count, decide when the game is over.
            room.State = GameState.Finished;
            room.ResultPhase = ResultPhase.GameOver;
            room.RoundEndTime = null;
        }

        /// <summary>The team shares one score: the highest level it cleared.</summary>
        private static void SyncScores(Room room, GreatMindsGameState state)
        {
            foreach (var id in state.PlayerOrder.Concat(room.RoundScores.Keys.ToList()).Distinct())
            {
                room.RoundScores[id] = state.LevelsCleared;
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == id);
                if (player != null) player.Score = state.LevelsCleared;
            }
        }

        private static IEnumerable<Player> ConnectedHands(Room room) => room.Players.Where(p => !p.IsScreen && p.IsConnected);

        internal static bool HasSupportedTeam(Room room) => ConnectedHands(room).Count() is >= MinHands and <= MaxHands;

        private static bool IsConnectedHand(Room room, string connectionId) =>
            room.Players.Any(p => p.ConnectionId == connectionId && !p.IsScreen && p.IsConnected);

        public override Task CalculateScores(Room room)
        {
            var state = GetState(room);
            if (state != null) SyncScores(room, state);
            return Task.CompletedTask;
        }

        // The cards, not a generic end-round request, decide when the game is over.
        public override Task EndRound(Room room) => CalculateScores(room);

        public override void RebindPlayer(Room room, string oldConnectionId, string newConnectionId)
        {
            var state = GetState(room);
            if (state == null) return;
            state.PlayerOrder.RebindItems(oldConnectionId, newConnectionId);
            state.ReadyIds.RebindItems(oldConnectionId, newConnectionId);
            state.Names.RebindKey(oldConnectionId, newConnectionId);
            state.PlayerHands.RebindKey(oldConnectionId, newConnectionId);
            if (state.SyncProposal is { } proposal)
            {
                proposal.Agreed.RebindItems(oldConnectionId, newConnectionId);
                if (proposal.ProposedBy == oldConnectionId) proposal.ProposedBy = newConnectionId;
            }
            if (state.LastMiss is { } miss)
            {
                miss.Discarded.RebindKey(oldConnectionId, newConnectionId);
                if (miss.PlayedBy == oldConnectionId) miss.PlayedBy = newConnectionId;
            }
            state.LastSync?.RebindKey(oldConnectionId, newConnectionId);
            if (state.LastMomentBy == oldConnectionId) state.LastMomentBy = newConnectionId;
            room.RoundScores.RebindKey(oldConnectionId, newConnectionId);
        }
    }
}
