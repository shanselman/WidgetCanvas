using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WidgetCore;

public sealed record Recipe(int Version, string Id, string Title, string Kind, string[]? Blocks = null,
    string? Source = null, string? Caption = null, int Seconds = 0, int Hours = 6,
    bool Grid = true, double? Latitude = null, double? Longitude = null, string? Field = null, JsonElement? Card = null,
    string? Chart = null, string? HealthyValue = null, string? SampleImage = null, string? Format = null,
    ImageView? ImageView = null, string? Topic = null, ScienceLocation? Location = null)
{
    public EverydayPlan? Plan { get; init; }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static Recipe Example(string kind)
    {
        using var stream = typeof(Recipe).Assembly.GetManifestResourceStream($"Examples.{kind}.json")
            ?? throw new InvalidDataException("No built-in template for this widget.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static Recipe Parse(string text, string? importId = null, string? importTitle = null, bool allowPreview = true)
        => ParseDocument(text, importId, importTitle, allowPreview, standaloneOnly: importId != null, out _);

    private static Recipe ParseDocument(string text, string? importId, string? importTitle, bool allowPreview, bool standaloneOnly,
        out PublicFeed? publicFeed)
    {
        publicFeed = null;
        if (text.Length > 65536) throw new InvalidDataException("Widget exceeds 64K characters.");
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 24 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a JSON object.");
        if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.ValueEquals("AdaptiveCard"))
        {
            if (!allowPreview && importId == null)
                throw new InvalidDataException("For standalone Adaptive Cards use Import with a new -Id.");
            return new Recipe(2, importId ?? "preview", importTitle ?? "Adaptive Card", "note", Card: root.Clone()).Current();
        }
        if (standaloneOnly) throw new InvalidDataException("Import expects a standalone AdaptiveCard. Use Apply for widget files.");
        if (root.TryGetProperty("publicFeed", out var address))
        {
            var design = JsonObject.Create(root)!;
            design.Remove("publicFeed");
            var widget = design.Deserialize<Recipe>(Json) ?? throw new InvalidDataException("Empty widget.");
            if (address.ValueKind != JsonValueKind.String || (publicFeed = PublicFeed.Match(widget, address.GetString()!)) == null)
                throw new InvalidDataException("Use an approved public gallery feed for this widget kind or remove publicFeed.");
            return widget.Current();
        }
        var recipe = root.Deserialize<Recipe>(Json) ?? throw new InvalidDataException("Empty widget.");
        return recipe.Current();
    }

    public static Recipe FromExchange(string text, string defaultTitle)
        => FromExchange(text, defaultTitle, out _);

    public static Recipe FromExchange(string text, string defaultTitle, out PublicFeed? publicFeed)
    {
        text = text.Trim();
        int newline = text.IndexOf('\n');
        if (text.StartsWith("```", StringComparison.Ordinal) && text.EndsWith("```", StringComparison.Ordinal)
            && newline >= 3 && newline < text.Length - 3
            && text[..newline].Trim().ToLowerInvariant() is "```" or "```json")
            text = text[(newline + 1)..^3].Trim();
        return ParseDocument(text, $"card-{Guid.NewGuid():N}", defaultTitle, allowPreview: false, standaloneOnly: false, out publicFeed);
    }

    public string Export() => WriteExchange(Current());

    public string ExportCard() => WriteExchange(Current().Card!.Value);

    internal static string WriteExchange<T>(T payload)
    {
        var text = JsonSerializer.Serialize(payload, Json);
        if (text.Length > 65536) text = JsonSerializer.Serialize(payload, new JsonSerializerOptions(Json) { WriteIndented = false });
        if (text.Length > 65536) throw new InvalidDataException("This widget is too large to share. Shorten it first.");
        return text;
    }

    public Recipe Current()
    {
        Validate();
        if (Version == 2) return this;

        // Translate old shelf entries once, retaining their configured order and optional actions.
        var template = JsonNode.Parse(Example(Kind).Card!.Value.GetRawText())!.AsObject();
        var original = template["body"]!.AsArray();
        var body = new JsonArray();
        var actions = new JsonArray();
        foreach (var name in Blocks!)
        {
            if (name == "controls" || name == "openMap")
            {
                foreach (var action in template["actions"]!.AsArray()) actions.Add(action!.DeepClone());
            }
            else if (name == "refresh")
                actions.Add(new JsonObject { ["type"] = "Action.Execute", ["title"] = "Refresh",
                    ["verb"] = "refresh", ["$when"] = "${canRefresh}" });
            else if (name == "caption")
                body.Add(new JsonObject { ["type"] = "TextBlock", ["text"] = "${caption}", ["wrap"] = true });
            else
                body.Add(original.Single(n => n!["id"]?.GetValue<string>() == name)!.DeepClone());
        }
        template["body"] = body;
        template["actions"] = actions;
        var upgraded = this with { Version = 2, Blocks = null, Card = JsonSerializer.SerializeToElement(template) };
        upgraded.Validate();
        return upgraded;
    }

    public void Validate()
    {
        if (Version is not (1 or 2) || !Regex.IsMatch(Id ?? "", @"\A[a-z][a-z0-9-]{0,47}\z"))
            throw new InvalidDataException("Use version 2 and a short lowercase ID with letters, digits and hyphens.");
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 64 || Caption?.Length > 160 ||
            (Caption != null && string.IsNullOrWhiteSpace(Caption)) ||
            (Source != null && (string.IsNullOrWhiteSpace(Source) || Source.Length > 48)) ||
            new[] { Title, Source, Caption }.Any(s => s != null && (s.Contains("://") || s.Any(char.IsControl))))
            throw new InvalidDataException("Use a short title and plain text. Enter addresses only in local source settings.");
        if (Hours is < 1 or > 24 || Seconds is < 0 or > 86400 || Latitude is < -90 or > 90 ||
            Longitude is < -180 or > 180)
            throw new InvalidDataException("Invalid time range or map coordinates.");

        if (Kind is not ("timer" or "note" or "glucose" or "map" or "status" or "json" or "rss" or "science" or "system" or "everyday" or "classic" or "copilot"))
            throw new InvalidDataException("Unknown data source kind.");
        if (Kind == "copilot" && (Version != 2 || Source != null || Field != null || Latitude != null || Longitude != null))
            throw new InvalidDataException("Copilot widgets use version 2 without a source, field or location.");
        if (Kind == "classic" && (Version != 2 || Source != null || Field != null || Latitude != null || Longitude != null))
            throw new InvalidDataException("Desktop Classics use version 2 without a source, field or location.");
        if (Kind == "everyday" && Plan == null) throw new InvalidDataException("Choose an everyday plan.");
        Plan?.Validate(this);
        if (Kind == "system" && (Version != 2 || Chart is not ("cpu-ram" or "cpu-gpu-ram") ||
            Source != null || Field != null || Latitude != null || Longitude != null))
            throw new InvalidDataException("System widgets use cpu-ram or cpu-gpu-ram without a source or location.");
        if (Kind == "science")
        {
            if (Version != 2 || Source != null || Latitude != null || Longitude != null || Field != null)
                throw new InvalidDataException("Use a version 2 science topic and optional location, not a source or field.");
            ScienceTopic.Find(Topic);
            Site.Validate(Topic!);
        }
        else if (Topic != null || Location != null)
            throw new InvalidDataException("Only science widgets use topic and location.");
        if (Version != 2 && (Kind == "rss" || Chart != null || SampleImage != null))
            throw new InvalidDataException("Charts, map previews and RSS require version 2.");
        if (SampleImage != null && (Kind != "map" || !CardTemplate.IsAllowedImage(SampleImage)))
            throw new InvalidDataException("Use a gallery image or small inline PNG for the map preview.");
        if (ImageView != null)
        {
            if (Version != 2 || Kind != "map")
                throw new InvalidDataException("Use imageView only on version 2 map snapshots.");
            ImageView.Validate();
            if (ImageView.Zoom > 1 && SampleImage != null)
                ImageView.ValidateSample(CardTemplate.ReadImage(SampleImage));
        }
        if (Chart != null && Kind != "system" && !(Kind == "json" && Chart is "sparkline" or "checks" or "battery" or "aqi" or "storm"
            || Kind == "status" && Chart == "checks"))
            throw new InvalidDataException("Choose a JSON chart or use checks with a status widget.");
        if (Kind == "json" && Chart == "checks"
            ? string.IsNullOrWhiteSpace(HealthyValue) || HealthyValue.Length > 80 || HealthyValue.Contains("://") || HealthyValue.Any(char.IsControl)
            : HealthyValue != null)
            throw new InvalidDataException("Only JSON checks require a short, plain healthyValue.");
        if (Kind is not ("timer" or "note" or "science" or "system" or "everyday" or "classic" or "copilot") && string.IsNullOrWhiteSpace(Source))
            throw new InvalidDataException("Give the local connection a short source name, not a URL.");
        if (Kind == "timer" && Seconds < 1) throw new InvalidDataException("Set the timer duration in seconds.");
        if (Kind == "map" && (Latitude == null || Longitude == null || Caption == null))
            throw new InvalidDataException("Maps require coordinates and attribution.");
        if ((Kind == "json" || Field != null) && JsonField.Parse(Field) == null)
            throw new InvalidDataException("Use up to eight JSON field segments, e.g. current.temperature or routes.0.time.");
        if (Format != null && (Version != 2 || Kind != "json" || Format is not ("durationSeconds" or "arrivalFromSeconds" or "arrivalTime") || Chart != null))
            throw new InvalidDataException("Choose a supported route format on a JSON widget without a chart.");
        if (Version == 2)
        {
            if (Blocks != null || Card == null) throw new InvalidDataException("Version 2 requires an Adaptive Card, not blocks.");
            CardTemplate.Validate(this);
            return;
        }
        if (Card != null) throw new InvalidDataException("Use version 2 with an Adaptive Card.");
        string[] allowed = Kind switch
        {
            "timer" => ["countdown", "controls"],
            "glucose" => ["value", "trend", "time", "sparkline", "refresh"],
            "status" => ["status", "time", "refresh"],
            "map" => ["snapshot", "openMap", "refresh"],
            "json" => ["value", "time", "refresh"],
            "note" => [],
            _ => throw new InvalidDataException("Unknown kind. Use timer, glucose, status, map, json or note.")
        };
        if (Blocks is not { Length: > 0 and <= 6 } || Blocks.Distinct().Count() != Blocks.Length ||
            Blocks.Any(b => b != "caption" && !allowed.Contains(b)) ||
            (Blocks.Contains("caption") && string.IsNullOrWhiteSpace(Caption)))
            throw new InvalidDataException("Use distinct blocks for this kind, and supply text for a caption block.");
        if (Kind == "timer" && !Blocks.Contains("countdown"))
            throw new InvalidDataException("Timers require a countdown.");
        if (Kind == "glucose" && (!Blocks.Contains("time") || !Blocks.Contains("value")))
            throw new InvalidDataException("Glucose requires value and time.");
        if (Kind == "map" && (!Blocks.Contains("caption") || !Blocks.Contains("openMap")))
            throw new InvalidDataException("Maps require a caption and openMap.");
    }

    [JsonIgnore]
    public string MapUrl => FormattableString.Invariant($"https://www.bing.com/maps?cp={Latitude}~{Longitude}&lvl=16");

    [JsonIgnore]
    public ScienceLocation Site => Location ?? ScienceTopic.Find(Topic).Location ?? ScienceLocation.Redmond;

    [JsonIgnore]
    public DesktopClassic? Classic => Kind == "classic" ? DesktopClassic.FromCard(Card!.Value) : null;

    [JsonIgnore]
    public bool DesktopOnly => Kind is "classic" or "copilot" || Plan?.DesktopOnly == true;
}

public sealed record Countdown(int Remaining, DateTimeOffset? Deadline = null)
{
    public int Left(DateTimeOffset now) => Deadline is { } end
        ? Math.Max(0, (int)Math.Ceiling((end - now).TotalSeconds)) : Remaining;

    public Countdown Act(string verb, int duration, DateTimeOffset now) => verb switch
    {
        "start" when Deadline == null || Left(now) == 0 =>
            new(0, now.AddSeconds(Left(now) > 0 ? Left(now) : duration)),
        "pause" when Deadline != null => new(Left(now)),
        "reset" => new(duration),
        _ => throw new InvalidOperationException("Timer action is no longer available.")
    };
}

public sealed record Entry(Recipe Recipe, Countdown Timer, string? ProtectedAddress = null, bool ShareReading = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ScienceOnline = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? ProjectColors = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CopilotFilter? SessionFilter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, bool>? Folds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Hidden = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Compact = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Palette = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Dark = null)
{
    public static Entry New(Recipe recipe) => new(recipe, new(recipe.Seconds));

    [JsonIgnore]
    public bool IsDemo => Recipe.Kind switch
    {
        "science" => ScienceTopic.Find(Recipe.Topic).Provider != null && !ScienceOnline,
        "classic" => Recipe.Classic!.Sample,
        "timer" or "note" or "system" or "everyday" or "copilot" => false,
        _ => ProtectedAddress == null
    };
    [JsonIgnore]
    public bool IsAuthenticated => ProtectedAddress?.StartsWith(Feeds.BearerPrefix, StringComparison.Ordinal) == true;
    [JsonIgnore]
    public bool IsPrivate => Recipe.DesktopOnly || IsAuthenticated || Recipe.Kind == "glucose" && !IsDemo && !ShareReading;
}
