using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WidgetCore;

// The two hosts share a deliberately small, offline-safe Adaptive Cards 1.5 profile.
public static class CardTemplate
{
    internal const string ArtRoot = "https://widgetcanvas.net/art/";
    private const string PngPrefix = "data:image/png;base64,";
    private static readonly Dictionary<string, string> Gallery = typeof(CardTemplate).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith("Gallery.", StringComparison.Ordinal))
        .ToDictionary(name => ArtRoot + name["Gallery.".Length..], name => name, StringComparer.Ordinal);
    private static readonly Regex Binding = new(@"\$\{([a-zA-Z]+)\}", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> DisplayProperties = [
        "type", "id", "size", "weight", "color", "fontType", "spacing", "style", "width", "height",
        "minHeight", "horizontalAlignment", "verticalContentAlignment", "lang", "fallbackText", "backgroundColor"
    ];

    internal static bool IsAllowedImage(string? url)
    {
        return url != null && (Gallery.ContainsKey(url) || url.StartsWith(PngPrefix + "iVBORw0KGgo", StringComparison.Ordinal)
            && Convert.TryFromBase64String(url[PngPrefix.Length..], new byte[Cards.MaxImageBytes], out int length) && length >= 8);
    }

    // Both Windows surfaces resolve known gallery URLs offline. A file cannot trigger an arbitrary web request.
    internal static byte[] ReadImage(string url)
    {
        if (!Gallery.TryGetValue(url, out var name)) return Convert.FromBase64String(url[PngPrefix.Length..]);
        using var stream = typeof(CardTemplate).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException("Missing gallery image.");
        if (stream.Length > Cards.MaxImageBytes) throw new InvalidDataException("Gallery image exceeds the widget limit.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public static bool HasAction(Recipe recipe, string verb) => recipe.Card is { } card &&
        card.TryGetProperty("actions", out var actions) && actions.EnumerateArray()
            .Any(a => a.TryGetProperty("verb", out var v) && v.ValueEquals(verb));

    public static bool ShowsImage(Entry entry, bool includeArtwork = false)
    {
        bool ContainsImage(JsonElement element)
        {
            if (element.TryGetProperty("isVisible", out var visible) && !visible.GetBoolean()) return false;
            if (element.TryGetProperty("$when", out var when) &&
                (when.GetString() is "${canStart}" or "${running}" || when.ValueEquals("${canRefresh}") && entry.IsDemo)) return false;
            if (element.TryGetProperty("url", out var url) &&
                (url.ValueEquals("${image}") || includeArtwork && element.GetProperty("type").ValueEquals("Image"))) return true;
            return element.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Array &&
                p.Value.EnumerateArray().Any(ContainsImage));
        }
        return entry.Recipe.Card is { } card && ContainsImage(card);
    }

    public static void Validate(Recipe recipe)
    {
        var card = recipe.Card!.Value;
        var fields = new HashSet<string>();
        int count = 0;
        Check(card, "root");
        if (recipe.Kind == "classic") DesktopClassic.FromCard(card);
        if (recipe.Kind == "glucose" && (!fields.Contains("time") || !fields.Contains("value")))
            throw new InvalidDataException("Glucose requires visible ${value} and ${time} text.");
        if (recipe.Kind == "timer" && !fields.Contains("remaining"))
            throw new InvalidDataException("Timer cards require ${remaining} text.");
        if (recipe.Kind == "map" && (!fields.Contains("caption") || !fields.Contains("mapUrl")))
            throw new InvalidDataException("Maps require ${caption} attribution and an OpenUrl with ${mapUrl}.");
        if (recipe.Kind == "science" && !(fields.Contains("value") && fields.Contains("detail") && fields.Contains("time")))
            throw new InvalidDataException("Science widgets require visible ${value}, ${detail} and ${time} text.");
        if (recipe.Plan != null && (!fields.Contains("value") || !fields.Contains("time") ||
            recipe.Plan is EverydayPlan.Mouse && !HasAction(recipe, "refresh")))
            throw new InvalidDataException("Keep the everyday answer and time visible, and the mouse Locate action enabled.");
        if ((recipe.Format != null || recipe.Chart != null || recipe.Kind == "rss") && (!fields.Contains("value") || !fields.Contains("time")))
            throw new InvalidDataException("Route times, charts and headlines require visible ${value} and ${time} text.");
        if ((recipe.Chart != null || recipe.ImageView != null) && !fields.Contains("image"))
            throw new InvalidDataException("Charts and imageView require an Image with the ${image} binding.");

        void Check(JsonElement node, string parent, bool visible = true, bool canShowSnapshot = true)
        {
            if (++count > 128 || node.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Expected at most 128 Adaptive Card elements.");
            string? Get(string name) => node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() : null;
            var type = Get("type");
            bool shown = !node.TryGetProperty("isVisible", out var show) || show.ValueKind == JsonValueKind.True;
            visible = visible && shown && !node.TryGetProperty("$when", out _);
            canShowSnapshot = canShowSnapshot && shown && Get("$when") is not ("${canStart}" or "${running}");
            string? children = null;
            switch (parent, type)
            {
                case ("root", "AdaptiveCard"):
                    if (Get("version") is not ("1.0" or "1.1" or "1.2" or "1.3" or "1.4" or "1.5"))
                        throw new InvalidDataException("Use an Adaptive Card version from 1.0 to 1.5.");
                    children = "body";
                    break;
                case ("body" or "items", "TextBlock") when Get("text") != null: break;
                case ("body" or "items", "Container"): children = "items"; break;
                case ("body" or "items", "ColumnSet"): children = "columns"; break;
                case ("columns", "Column"): children = "items"; break;
                case ("body" or "items", "FactSet"): children = "facts"; break;
                case ("facts", null) when Get("title") != null && Get("value") != null: break;
                case ("body" or "items", "Image"):
                    var url = Get("url");
                    if (url == "${image}" && (recipe.Kind is "glucose" or "map" or "science" || recipe.Chart != null || recipe.Plan != null))
                    {
                        if (recipe.ImageView == null || canShowSnapshot) fields.Add("image");
                        break;
                    }
                    if (!IsAllowedImage(url))
                        throw new InvalidDataException("Use a Widget Canvas gallery image, a small inline PNG or the approved ${image} binding.");
                    break;
                case ("actions", "Action.OpenUrl") when Get("title") != null:
                    if (Get("url") == "${mapUrl}" && recipe.Kind == "map" && visible) fields.Add("mapUrl");
                    else
                    {
                        var link = Get("url") ?? "";
                        if (link.Contains("${")) throw new InvalidDataException("OpenUrl requires a fixed, public HTTPS link.");
                        Feeds.Address(link);
                    }
                    break;
                case ("actions", "Action.Execute") when Get("title") != null:
                    if (Get("verb") switch
                        {
                            "start" or "pause" or "reset" => recipe.Kind == "timer",
                            "refresh" => recipe.Kind is not ("timer" or "note" or "classic" or "copilot"),
                            _ => false
                        }) break;
                    throw new InvalidDataException("Unsupported action verb for this source.");
                default: throw new InvalidDataException($"Unsupported or incomplete Adaptive Card element in {parent}.");
            }
            if (children != null && !node.TryGetProperty(children, out _))
                throw new InvalidDataException($"Missing {children} array.");
            foreach (var property in node.EnumerateObject())
            {
                string name = property.Name;
                var value = property.Value;
                if (name == children || (name == "actions" && parent == "root"))
                {
                    if (value.ValueKind != JsonValueKind.Array || (name == "actions" && value.GetArrayLength() > 5))
                        throw new InvalidDataException($"Invalid {name} array.");
                    foreach (var item in value.EnumerateArray()) Check(item, name, visible, canShowSnapshot);
                    continue;
                }
                if (name == "$when" && parent != "root" && Get(name) is
                    "${showDetails}" or "${showImage}" or "${canStart}" or "${running}" or "${canRefresh}") continue;
                if (name is "title" or "text" or "value" or "altText" && Get(name) is { } text)
                {
                    if (text.Contains("](") || text.Contains("://") || text.Contains('<'))
                        throw new InvalidDataException("Use Action.OpenUrl for links, not embedded markup.");
                    string remaining = Binding.Replace(text, match =>
                    {
                        var field = match.Groups[1].Value;
                        bool valid = field switch
                        {
                            "title" => true,
                            "caption" => recipe.Caption != null,
                            "time" or "value" => recipe.Kind is "glucose" or "status" or "json" or "rss" or "science" or "system" or "everyday",
                            "detail" => recipe.Kind == "science" || recipe.Plan != null,
                            "range" or "trend" => recipe.Kind == "glucose",
                            "remaining" or "startLabel" => recipe.Kind == "timer",
                            _ => false
                        };
                        if (!valid) throw new InvalidDataException($"Unsupported binding: {field}.");
                        if (name == "text" && type == "TextBlock" && visible) fields.Add(field);
                        return "";
                    });
                    if (remaining.Contains("${")) throw new InvalidDataException("Only named Adaptive Card bindings are supported.");
                    continue;
                }
                if (name == "url" && type is "Image" or "Action.OpenUrl") continue;
                if (name == "verb" && type == "Action.Execute") continue;
                if (parent == "root" && name is "$schema" or "version" && Get(name) is { } info && !info.Contains("${")) continue;
                if (name is "isSubtle" or "wrap" or "separator" or "bleed" or "rtl" or "isVisible" &&
                    value.ValueKind is JsonValueKind.True or JsonValueKind.False) continue;
                if (name is "width" or "maxLines" && value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt32(out int n) && n is >= 0 and <= 4096) continue;
                if (DisplayProperties.Contains(name) && Get(name) is { } literal && !literal.Contains("${")) continue;
                throw new InvalidDataException($"Unsupported card property or value: {name}.");
            }
        }
    }

    public static JsonObject Bind(Recipe recipe, Dictionary<string, string> data, HashSet<string> enabled, bool desktop)
    {
        var card = JsonNode.Parse(recipe.Card!.Value.GetRawText())!.AsObject();
        Visit(card);
        return card;

        void Visit(JsonObject node)
        {
            foreach (var (name, child) in node.ToArray())
            {
                if (child is JsonArray items)
                {
                    for (int i = items.Count - 1; i >= 0; i--)
                    {
                        var item = items[i]!.AsObject();
                        if ((item.Remove("$when", out var condition) && !enabled.Contains(condition!.GetValue<string>())) ||
                            (item["url"]?.ToString() == "${image}" && !enabled.Contains("${showImage}")))
                        {
                            items.RemoveAt(i);
                            continue;
                        }
                        Visit(item);
                        if (!desktop && item["type"]?.ToString() == "Action.Execute")
                            item["$when"] = "${$host.isUserContextAuthenticated == true}";
                    }
                }
                else if (name == "url" && node["type"]?.ToString() == "Image" && child?.ToString() is { } url && Gallery.ContainsKey(url))
                    node[name] = PngPrefix + Convert.ToBase64String(ReadImage(url));
                else if (desktop && child is JsonValue value && value.TryGetValue<string>(out var text) && text.Contains("${"))
                    node[name] = Binding.Replace(text, match => data[match.Groups[1].Value]);
            }
        }
    }
}
