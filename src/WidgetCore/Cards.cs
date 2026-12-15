using System.Text.Json;
using System.Text.Json.Nodes;

namespace WidgetCore;

public record Card(string Template, string Data, bool Placeholder = false);

public static class Cards
{
    public const int MaxImageBytes = 45000;
    private const string CanExecute = "${$host.isUserContextAuthenticated == true}";

    private static object Button(string verb, string label) => new Dictionary<string, string>
    {
        ["type"] = "Action.Execute", ["verb"] = verb, ["title"] = label, ["$when"] = CanExecute
    };

    private static Card Build(List<object> body, List<object> actions, object data, bool placeholder = false) =>
        new(JsonSerializer.Serialize(new { type = "AdaptiveCard", version = "1.5", body, actions }),
            JsonSerializer.Serialize(data), placeholder);

    public static string PinCode(string id) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)))[..8];

    public static Card Pick(Shelf shelf, string current, string pinId) => Build([
        new Dictionary<string, object>
        {
            ["type"] = "Input.ChoiceSet", ["id"] = "recipe", ["style"] = "compact", ["value"] = current,
            ["label"] = "Choose a saved widget", ["$when"] = CanExecute,
            ["choices"] = shelf.Widgets.Select(w => new { title = $"{w.Recipe.Title} ({w.Recipe.Id})", value = w.Recipe.Id })
        },
        // Older hosts can omit the context flag entirely. Never gate these instructions on it.
        new { type = "TextBlock", text = $"No Save button? Open Widget Canvas > Set up Win+W and select pin {PinCode(pinId)}.",
            size = "Small", wrap = true }
    ], [Button("save", "Save"), Button("cancel", "Cancel")], new { });

    public static Card Message(string text) => Build(
        [new { type = "TextBlock", text = "${message}", wrap = true }], [], new { message = text }, true);

    public static Card PrivateSource(Entry entry) => Message(entry.IsAuthenticated
        ? "Private source. View this widget on your desktop." : "Private reading. Enable sharing in Widget Canvas.");

    public static Card Render(Entry entry, Snapshot snapshot, string size, DateTimeOffset now, bool desktop = false)
    {
        if (!desktop && entry.IsPrivate) return PrivateSource(entry);
        var r = entry.Recipe.Version == 1 ? entry.Recipe.Current() : entry.Recipe;
        var enabled = new HashSet<string>();
        if (size != "small") enabled.Add("${showDetails}");
        if (size != "small" && !entry.IsDemo) enabled.Add("${canRefresh}");
        var data = new Dictionary<string, string> { ["title"] = r.Title };
        if (r.Caption != null) data["caption"] = r.Caption;
        if (r.Kind == "map") data["mapUrl"] = r.MapUrl;
        if (r.Kind is "status" or "glucose" or "json" or "rss")
        {
            data["value"] = snapshot.Value;
            data["time"] = snapshot.TimeLabel(now);
        }
        if (r.Kind == "glucose")
        {
            data["trend"] = snapshot.Trend ?? "Trend unavailable";
            data["range"] = $"Last {r.Hours} hours";
            if (snapshot.Series is { Length: > 0 } readings)
                data["range"] += $" · {readings.Min(p => p.Value)} – {readings.Max(p => p.Value)} mg/dL";
        }
        if (snapshot.Image is { Length: > 0 } bytes && size is "medium" or "large" && (desktop || bytes.Length <= MaxImageBytes))
        {
            enabled.Add("${showImage}");
            data["image"] = "data:image/png;base64," + Convert.ToBase64String(bytes);
        }
        if (r.Kind == "timer")
        {
            int left = entry.Timer.Left(now);
            bool running = entry.Timer.Deadline != null && left > 0;
            enabled.Add(running ? "${running}" : "${canStart}");
            data["remaining"] = running && !desktop ? $"Ends {entry.Timer.Deadline!.Value.ToLocalTime():g}" :
                left == 0 ? "Time's up" : Duration(left);
            data["startLabel"] = left > 0 && left < r.Seconds ? "Resume" : "Start";
        }
        var card = CardTemplate.Bind(r, data, enabled, desktop);
        var body = card["body"]!.AsArray();
        if (snapshot.Error != null)
        {
            body.Clear();
            data["error"] = snapshot.Error;
            body.Add(new JsonObject { ["type"] = "TextBlock", ["wrap"] = true,
                ["text"] = desktop ? snapshot.Error : "${error}" });
        }
        if (!desktop)
        {
            if (size == "medium" && data.ContainsKey("image"))
            {
                foreach (var item in body.OfType<JsonObject>())
                {
                    if (item["spacing"]?.ToString() != "None") item["spacing"] = "Small";
                    if (item["type"]?.ToString() != "TextBlock") continue;
                    if (item["size"]?.ToString() == "ExtraLarge") item["size"] = "Large";
                    if (item["text"]?.ToString() is "${time}" or "${caption}") item["size"] = "Small";
                }
            }
            data["header"] = (entry.IsDemo ? "Sample · " : "") + r.Title;
            body.Insert(0, new JsonObject { ["type"] = "TextBlock", ["size"] = "Small", ["text"] = "${header}" });
            if (size == "small")
                foreach (var item in body.OfType<JsonObject>().Where(item =>
                    item["type"]?.ToString() == "TextBlock" && item["size"]?.ToString() == "ExtraLarge"))
                    item["size"] = "Medium";
        }
        return new(card.ToJsonString(), desktop ? "{}" : JsonSerializer.Serialize(data));
    }

    public static string Duration(int seconds) => seconds >= 3600
        ? $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60:00}:{seconds % 60:00}";
}
