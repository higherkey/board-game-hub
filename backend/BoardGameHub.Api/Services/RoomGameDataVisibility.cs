using System.Text.Json.Nodes;
using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services;

internal static class RoomGameDataVisibility
{
    internal static bool RequiresProjection(GameType gameType) =>
        gameType is GameType.Deepfake or GameType.NomDeCode or GameType.GreatMinds;

    internal static JsonNode? Project(GameType gameType, JsonNode? gameData, string? viewerConnectionId)
    {
        if (!RequiresProjection(gameType)) return gameData?.DeepClone();
        if (gameData?.DeepClone() is not JsonObject view) return null;

        switch (gameType)
        {
            case GameType.Deepfake:
                ProjectDeepfake(view, viewerConnectionId);
                break;
            case GameType.NomDeCode:
                ProjectNomDeCode(view, viewerConnectionId);
                break;
            case GameType.GreatMinds:
                ProjectGreatMinds(view, viewerConnectionId);
                break;
        }

        return view;
    }

    private static void ProjectDeepfake(JsonObject view, string? viewerId)
    {
        view.Remove("previousAiId");
        if (view["phase"]?.GetValue<string>() == nameof(DeepfakePhase.Results)) return;

        var isSeated = !string.IsNullOrEmpty(viewerId) && view["playerOrder"] is JsonArray seats
            && seats.Any(seat => seat?.GetValue<string>() == viewerId);
        var isAi = isSeated && view["aiConnectionId"]?.GetValue<string>() == viewerId;

        if (!isSeated || isAi) view["prompt"] = string.Empty;
        if (!isAi && view["phase"]?.GetValue<string>() != nameof(DeepfakePhase.Guessing))
            view["aiConnectionId"] = string.Empty;

        if (view["votes"] is not JsonObject votes) return;

        var votedIds = new JsonArray(votes.Select(vote => JsonValue.Create(vote.Key)).ToArray());
        var ownVote = viewerId == null ? null : votes[viewerId]?.DeepClone();
        view["votedIds"] = votedIds;
        view["votes"] = ownVote == null ? new JsonObject() : new JsonObject { [viewerId!] = ownVote };
    }

    private static void ProjectNomDeCode(JsonObject view, string? viewerId)
    {
        if (view["phase"]?.GetValue<string>() == nameof(NomDeCodePhase.GameOver)) return;
        var hasKey = !string.IsNullOrEmpty(viewerId) &&
            (view["redSpymasterId"]?.GetValue<string>() == viewerId || view["blueSpymasterId"]?.GetValue<string>() == viewerId);
        if (hasKey || view["grid"] is not JsonArray grid) return;

        foreach (var card in grid.OfType<JsonObject>())
        {
            if (card["isRevealed"]?.GetValue<bool>() != true) card["type"] = null;
        }
    }

    private static void ProjectGreatMinds(JsonObject view, string? viewerId)
    {
        view.Remove("deck"); // Older persisted states included the undealt cards.
        var counts = new JsonObject();
        var ownHand = new JsonObject();
        if (view["playerHands"] is JsonObject hands)
        {
            foreach (var (id, hand) in hands)
            {
                if (hand is not JsonArray cards) continue;
                counts[id] = cards.Count;
                if (id == viewerId) ownHand[id] = cards.DeepClone();
            }
        }

        view["playerHandCounts"] = counts;
        view["playerHands"] = ownHand;
    }
}
