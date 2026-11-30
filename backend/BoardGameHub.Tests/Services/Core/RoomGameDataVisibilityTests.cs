using System.Text.Json;
using System.Text.Json.Nodes;
using BoardGameHub.Api.Models;
using BoardGameHub.Api.Services;
using Xunit;

namespace BoardGameHub.Tests.Services.Core;

public class RoomGameDataVisibilityTests
{
    [Theory]
    [InlineData("artist", "Penguin", "", "ai")]
    [InlineData("ai", "", "ai", "artist")]
    [InlineData("late-joiner", "", "", null)]
    [InlineData(null, "", "", null)]
    public void DeepfakeOnlyExposesEachViewersSecretsDuringVoting(
        string? viewer, string prompt, string aiId, string? ownVote)
    {
        var state = new DeepfakeState
        {
            Phase = DeepfakePhase.Voting,
            Prompt = "Penguin",
            AiConnectionId = "ai",
            PreviousAiId = "previous-ai",
            PlayerOrder = ["artist", "ai", "artist-2"],
            Votes = new() { ["artist"] = "ai", ["ai"] = "artist" }
        };
        var source = Serialize(state);

        var view = RoomGameDataVisibility.Project(GameType.Deepfake, source, viewer)!.AsObject();

        Assert.Equal(prompt, view["prompt"]!.GetValue<string>());
        Assert.Equal(aiId, view["aiConnectionId"]!.GetValue<string>());
        Assert.False(view.ContainsKey("previousAiId"));
        Assert.Equal(new[] { "artist", "ai" }, view["votedIds"]!.AsArray().Select(id => id!.GetValue<string>()));
        var votes = view["votes"]!.AsObject();
        if (ownVote == null) Assert.Empty(votes);
        else Assert.Equal(ownVote, Assert.Single(votes).Value!.GetValue<string>());
        Assert.Equal("Penguin", source["prompt"]!.GetValue<string>());
        Assert.Equal(2, source["votes"]!.AsObject().Count);
    }

    [Fact]
    public void DeepfakeRevealsCaughtAiBeforeRevealingTheWordToEveryone()
    {
        var state = new DeepfakeState
        {
            Phase = DeepfakePhase.Guessing,
            Prompt = "Penguin",
            AiConnectionId = "ai",
            PlayerOrder = ["artist", "ai"],
            Votes = new() { ["artist"] = "ai", ["ai"] = "artist" }
        };

        var guessing = RoomGameDataVisibility.Project(GameType.Deepfake, Serialize(state), null)!;
        Assert.Equal("ai", guessing["aiConnectionId"]!.GetValue<string>());
        Assert.Equal(string.Empty, guessing["prompt"]!.GetValue<string>());

        state.Phase = DeepfakePhase.Results;
        var results = RoomGameDataVisibility.Project(GameType.Deepfake, Serialize(state), "ai")!;
        Assert.Equal("Penguin", results["prompt"]!.GetValue<string>());
        Assert.Equal(2, results["votes"]!.AsObject().Count);
    }

    [Theory]
    [InlineData("red-spy", true)]
    [InlineData("blue-spy", true)]
    [InlineData("agent", false)]
    [InlineData(null, false)]
    public void NomDeCodeOnlyExposesUnrevealedTypesToSpymasters(string? viewer, bool seesKey)
    {
        var state = new NomDeCodeState
        {
            Phase = NomDeCodePhase.Guessing,
            RedSpymasterId = "red-spy",
            BlueSpymasterId = "blue-spy",
            Grid = [new() { Word = "Map", Type = "Assassin" }, new() { Word = "Compass", Type = "Red", IsRevealed = true }]
        };
        var source = Serialize(state);

        var view = RoomGameDataVisibility.Project(GameType.NomDeCode, source, viewer)!;

        Assert.Equal("Map", view["grid"]![0]!["word"]!.GetValue<string>());
        Assert.Equal(seesKey ? "Assassin" : null, view["grid"]![0]!["type"]?.GetValue<string>());
        Assert.Equal("Red", view["grid"]![1]!["type"]!.GetValue<string>());
        Assert.Equal("Assassin", source["grid"]![0]!["type"]!.GetValue<string>());

        state.Phase = NomDeCodePhase.GameOver;
        var results = RoomGameDataVisibility.Project(GameType.NomDeCode, Serialize(state), viewer)!;
        Assert.Equal("Assassin", results["grid"]![0]!["type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("ada", true)]
    [InlineData("late-joiner", false)]
    [InlineData(null, false)]
    public void GreatMindsExposesEachViewersHandAndPublicCardCounts(string? viewer, bool seesHand)
    {
        var source = Serialize(new GreatMindsGameState
        {
            PlayerHands = new() { ["ada"] = [34, 71], ["sam"] = [26] },
            LastSync = new() { ["sam"] = 20 }
        });
        source["deck"] = new JsonArray(41, 53);

        var view = RoomGameDataVisibility.Project(GameType.GreatMinds, source, viewer)!;

        var hands = view["playerHands"]!.AsObject();
        Assert.Equal(seesHand ? 1 : 0, hands.Count);
        Assert.False(hands.ContainsKey("sam"));
        Assert.Null(view["deck"]);
        if (seesHand) Assert.Equal(34, hands["ada"]![0]!.GetValue<int>());
        Assert.Equal(2, view["playerHandCounts"]!["ada"]!.GetValue<int>());
        Assert.Equal(1, view["playerHandCounts"]!["sam"]!.GetValue<int>());
        Assert.Equal(20, view["lastSync"]!["sam"]!.GetValue<int>());
        Assert.Equal(26, source["playerHands"]!["sam"]![0]!.GetValue<int>());
    }

    private static JsonNode Serialize<T>(T state) => JsonSerializer.SerializeToNode(state, RoomStateSerializer.GameOptions)!;
}
