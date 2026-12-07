using System.Text.Json;

namespace BoardGameHub.Api.Services.Games;

/// <summary>One blank in a script: what writers are asked for, and the newsroom's spare word if nobody fills it.</summary>
public sealed record NewsBlank(string Prompt, string Fallback);

/// <summary>An original news script. Icon is a Bootstrap Icons class, and LegacyIcon supports older clients.</summary>
public sealed record NewsScript(string Title, string Icon, string[] Lines, NewsBlank[] Blanks, string? LegacyIcon = null);

/// <summary>
/// The scripts writers sabotage. All original and family-friendly. They live in Data/BreakingNewsScripts.json,
/// embedded in the assembly, so adding one needs no code change.
/// </summary>
public static class BreakingNewsScripts
{
    private const string ResourceName = "BoardGameHub.Api.Data.BreakingNewsScripts.json";
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static readonly Lazy<IReadOnlyList<NewsScript>> Loaded = new(Load);

    public static IReadOnlyList<NewsScript> All => Loaded.Value;

    private static IReadOnlyList<NewsScript> Load()
    {
        using var stream = typeof(BreakingNewsScripts).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        return JsonSerializer.Deserialize<NewsScript[]>(stream, Options)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is empty.");
    }
}
