using System.Buffers.Text;
using System.Text.Json;

namespace WidgetCore;

// An offer in a file, never a saved connection or permission.
public sealed class PublicFeed
{
    private static readonly HashSet<(string Kind, string Address)> Approved =
        LoadCatalog("PublicFeeds.json").Concat(LoadCatalog("WindowsGallery.json")).ToHashSet();
    private readonly Recipe recipe;
    public Uri Address { get; }

    private PublicFeed(Recipe recipe, string address)
    {
        this.recipe = recipe;
        Address = Feeds.Address(address);
    }

    private static IEnumerable<(string, string)> LoadCatalog(string resource)
    {
        using var stream = typeof(PublicFeed).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException("The packaged feed catalog is missing.");
        using var ideas = JsonDocument.Parse(stream);
        foreach (var idea in ideas.RootElement.EnumerateArray())
            if (idea.TryGetProperty("portable", out var flag) && flag.ValueKind == JsonValueKind.True)
                yield return (idea.GetProperty("kind").GetString()!, idea.GetProperty("feed").GetString()!);
    }

    private static bool Supported(Recipe recipe) =>
        recipe.Version == 2 && recipe.Plan == null && recipe.Kind is "json" or "map" or "rss" or "status";

    internal static PublicFeed? Match(Recipe recipe, string address) =>
        Supported(recipe) && Approved.Contains((recipe.Kind, address)) ? new(recipe, address) : null;

    public static async Task<PublicFeed?> ForExport(Entry entry, Func<string, Task<string>> unprotect)
    {
        // Only the existing untagged, address-only Windows envelope is eligible.
        if (!Supported(entry.Recipe) || entry.IsPrivate || entry.ShareReading ||
            entry.ProtectedAddress is not { Length: > 0 } value || !Base64.IsValid(value)) return null;
        return Match(entry.Recipe, await unprotect(value));
    }

    public string Export()
    {
        var file = JsonSerializer.SerializeToNode(recipe.Current(), Recipe.Json)!.AsObject();
        file["publicFeed"] = Address.AbsoluteUri;
        return Recipe.WriteExchange(file);
    }
}
