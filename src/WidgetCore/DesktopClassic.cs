using System.Text.Json;

namespace WidgetCore;

public sealed record DesktopClassic(string Key, string Title, string Icon, int Width, int Height,
    string Alt, string Note, bool Sample = false)
{
    public bool IsPlayer => Key is "player" or "modern-player";
    public int ToolWidth => IsPlayer ? 0 : 32;
    public int WindowWidth => Width + ToolWidth;

    public (int Width, int Height) Fit(int width, int height)
    {
        // Older saved players included an extra strip for the hover controls.
        double factor = Math.Min((width - ToolWidth) / (double)Width, height / (double)Height);
        return ((int)Math.Round(Width * factor) + ToolWidth, (int)Math.Round(Height * factor));
    }

    public static IReadOnlyList<DesktopClassic> All { get; } = Load();
    public string Image => $"{CardTemplate.ArtRoot}classic-{Key}.png";

    private static DesktopClassic[] Load()
    {
        using var file = typeof(DesktopClassic).Assembly.GetManifestResourceStream("Classics.json")
            ?? throw new InvalidDataException("Missing Desktop Classics catalog.");
        return JsonSerializer.Deserialize<DesktopClassic[]>(file, Recipe.Json)
            ?? throw new InvalidDataException("Empty Desktop Classics catalog.");
    }

    // Only an explicit classic recipe upgrades a packaged still to native controls.
    // Changing the title or saving a copy with a different ID must not change the gadget.
    internal static DesktopClassic FromCard(JsonElement card)
    {
        var body = card.GetProperty("body");
        if (body.GetArrayLength() == 1 && (!card.TryGetProperty("actions", out var actions) || actions.GetArrayLength() == 0))
        {
            var image = body[0];
            if (image.GetProperty("type").ValueEquals("Image") && !image.TryGetProperty("$when", out _) &&
                (!image.TryGetProperty("isVisible", out var visible) || visible.GetBoolean()) &&
                All.FirstOrDefault(c => image.GetProperty("url").ValueEquals(c.Image)) is { } classic)
                return classic;
        }
        throw new InvalidDataException("Use one visible, packaged Desktop Classics image without actions. Use note for a static custom layout.");
    }
}
