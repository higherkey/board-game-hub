using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace BoardGameHub.Api.Services
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GreatMindsPhase
    {
        /// <summary>Cards are dealt and play waits until every Hand says it is ready.</summary>
        Focus,
        /// <summary>No turns: anyone may play their lowest card at any moment.</summary>
        Playing,
        GameOver
    }

    /// <summary>What happened last, so screens animate it once and late joiners can read it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GreatMindsMoment
    {
        None,
        LevelStart,
        Played,
        Miss,
        SyncProposed,
        SyncDeclined,
        Synced,
        LevelCleared,
        Won,
        Lost
    }

    /// <summary>A card played too early, and the lower cards it cost the team.</summary>
    public class GreatMindsMiss
    {
        public string PlayedBy { get; set; } = string.Empty;
        public int PlayedCard { get; set; }
        /// <summary>Every card that was lower than the played card, by who held it.</summary>
        public Dictionary<string, List<int>> Discarded { get; set; } = new();
    }

    /// <summary>A Sync waiting on the team's agreement. Play pauses until it is settled.</summary>
    public class GreatMindsSyncProposal
    {
        public string ProposedBy { get; set; } = string.Empty;
        public List<string> Agreed { get; set; } = new();
    }

    public class GreatMindsGameState
    {
        public const int FinalLevel = 12;
        public static readonly int[] RewardLevels = { 3, 6, 9 };

        public GreatMindsPhase Phase { get; set; } = GreatMindsPhase.Focus;
        public int CurrentLevel { get; set; } = 1;
        /// <summary>The final level for the starting team size. Older matches retain their original goal.</summary>
        public int TargetLevel { get; set; } = FinalLevel;
        public int Lives { get; set; }
        public int SyncTokens { get; set; }
        /// <summary>The highest level the team has cleared. It is every player's score, since the game is cooperative.</summary>
        public int LevelsCleared { get; set; }
        public bool Won { get; set; }

        /// <summary>Hands seated for this level, in room order. Hands that join mid-level sit in from the next deal.</summary>
        public List<string> PlayerOrder { get; set; } = new();
        public Dictionary<string, string> Names { get; set; } = new();
        /// <summary>Each seated Hand's cards, lowest first.</summary>
        public Dictionary<string, List<int>> PlayerHands { get; set; } = new();
        public List<string> ReadyIds { get; set; } = new();

        public int TopCard { get; set; }
        /// <summary>Cards on the stack this level, in the order they landed (misplays included).</summary>
        public List<int> PlayedCards { get; set; } = new();

        public GreatMindsSyncProposal? SyncProposal { get; set; }
        public GreatMindsMiss? LastMiss { get; set; }
        /// <summary>The cards the last Sync laid face up, by who held them.</summary>
        public Dictionary<string, int>? LastSync { get; set; }
        /// <summary>The level whose clear earned a life and a Sync, while the team is still focusing on the next one.</summary>
        public int? RewardForLevel { get; set; }

        public GreatMindsMoment LastMoment { get; set; } = GreatMindsMoment.None;
        /// <summary>Who caused the last moment (the player, the proposer), if anyone.</summary>
        public string? LastMomentBy { get; set; }
        /// <summary>Rises with every moment, so a screen plays each animation and sound once.</summary>
        public int MomentId { get; set; }

        [JsonIgnore] public bool IsLevelComplete => PlayerHands.Values.All(hand => hand.Count == 0);
        [JsonIgnore] public bool IsGameOver => Phase == GreatMindsPhase.GameOver;

        public void Mark(GreatMindsMoment moment, string? by = null)
        {
            LastMoment = moment;
            LastMomentBy = by;
            MomentId++;
        }
    }
}
