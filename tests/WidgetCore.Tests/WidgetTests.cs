using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using WidgetCore;

namespace WidgetCore.Tests;

public class WidgetTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Recipe Tea = new(1, "tea", "Tea", "timer", ["countdown", "controls"], Seconds: 240);
    private static readonly Recipe Sugar = new(1, "sugar", "Blood Sugar", "glucose",
        ["value", "trend", "time", "sparkline"], "Glucose");

    private static WidgetExample Example(Recipe r, string category = "Starter templates") =>
        new(r.Id, r.Title, category, "", JsonSerializer.SerializeToElement(r, Recipe.Json));

    [Fact]
    public void SavedDesignsShareTheirGalleryTileWithoutExposingAConnection()
    {
        var original = ScienceTopic.Find("sky").Create();
        var moved = original with { Title = "Night sky", Location = new("Sydney", -33.86, 151.22, "Australia/Sydney") };
        var shelf = new Shelf();
        shelf.Import(moved);
        shelf.Show(moved.Id);
        var glucose = Recipe.Example("glucose");
        shelf.Import(glucose);
        shelf.Replace(shelf.Find(glucose.Id) with { ProtectedAddress = "local-only" });
        var cards = GalleryCard.Combine([Example(original, "Astronomy"), Example(glucose), Example(Recipe.Example("timer"))], shelf);
        Assert.Equal(3, cards.Length);
        var sky = Assert.Single(cards, c => c.Matches(" SYDNEY ", "Astronomy", savedOnly: true));
        Assert.True(sky.Shown);
        Assert.Equal(moved.Title, sky.Title);
        Assert.Equal(ScienceLocation.Redmond, sky.Example!.Template.Site);
        Assert.True(Assert.Single(cards, c => c.Private).Saved);
        Assert.DoesNotContain("local-only", JsonSerializer.Serialize(cards, Recipe.Json));
        Assert.DoesNotContain(cards, c => c.Matches("timer", null, savedOnly: true));
    }

    [Fact]
    public void OnlySavedWidgetsOffTheDesktopCanBeShownDirectly()
    {
        var map = Recipe.Example("map");
        var template = Example(map);
        var shelf = new Shelf();
        GalleryCard Tile() => Assert.Single(GalleryCard.Combine([template], shelf));
        Assert.False(Tile().CanShowDirectly);

        shelf.Import(map with { Title = "My map" });
        var saved = shelf.Find(map.Id) with { ProtectedAddress = "local-only" };
        shelf.Replace(saved);
        Assert.True(Tile().CanShowDirectly);
        shelf.Show(map.Id);
        Assert.False(Tile().CanShowDirectly);

        shelf.Hide(map.Id);
        var hidden = Tile();
        Assert.True(hidden.CanShowDirectly);
        shelf.Show(hidden.Design.Id);
        Assert.Same(saved, Assert.Single(shelf.Widgets));
        Assert.True(Tile().Shown);
        shelf.Groups.Clear();
        Assert.True(Tile().CanShowDirectly);
    }

    [Fact]
    public void AChangedLayoutDoesNotHideItsTemplateAndVisibleArtComesFirst()
    {
        var note = Recipe.Example("note");
        var body = JsonNode.Parse(note.Card!.Value.GetRawText())!;
        body["body"]!.AsArray().Add(new JsonObject { ["type"] = "Container", ["items"] = new JsonArray(
            new JsonObject { ["type"] = "Image", ["url"] = "https://widgetcanvas.net/art/earth.png" }) });
        var custom = note with { Card = JsonSerializer.SerializeToElement(body) };
        var shelf = new Shelf();
        shelf.Apply(custom);
        var timer = Example(Recipe.Example("timer"));
        var cards = GalleryCard.Combine([timer, Example(note), Example(Recipe.Example("map"))], shelf);
        Assert.Equal(4, cards.Length);
        Assert.Equal("map", cards[0].Design.Kind);
        Assert.True(cards[1].Saved);
        Assert.Null(cards[1].Example);
        Assert.Same(timer, cards[2].Example);
        Assert.False(cards[3].Saved);
        body["body"]![1]!["isVisible"] = false;
        shelf.Apply(custom with { Card = JsonSerializer.SerializeToElement(body) });
        Assert.Same(timer, GalleryCard.Combine([timer], shelf)[0].Example);
    }

    [Fact]
    public void GalleryImagesStayReadableOnDiskAndRenderOfflineOnBothSurfaces()
    {
        const string url = "https://widgetcanvas.net/art/rivian.png";
        var recipe = Recipe.Parse("""
            {"type":"AdaptiveCard","version":"1.5","body":[
                {"type":"Image","url":"https://widgetcanvas.net/art/rivian.png"}]}
            """);
        Assert.Contains(url, recipe.Export());
        foreach (var desktop in new[] { false, true })
        {
            var view = Cards.Render(Entry.New(recipe), new(""), "medium", Now, desktop);
            Assert.Contains("data:image/png;base64,iVBOR", view.Template);
            Assert.DoesNotContain(url, view.Template);
        }
        var map = Recipe.Example("map") with { SampleImage = "https://widgetcanvas.net/art/freeway.png" };
        Assert.InRange(Snapshot.Sample(map, Now).Image!.Length, 8, Cards.MaxImageBytes);
        Assert.Throws<InvalidDataException>(() => (map with { SampleImage = url + "?id=another" }).Validate());
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(recipe.Export().Replace("widgetcanvas.net","widgetcanvas.net.example.org")));
    }

    [Fact]
    public void DesktopClassicsKeepTheirNativeDesignWhenCopiedButPreviewAsOfflineImages()
    {
        var clock = Recipe.Example("classic");
        var shelf = new Shelf();
        foreach (var gadget in DesktopClassic.All)
        {
            var design = Recipe.FromExchange(clock.Export().Replace(clock.Classic!.Image, gadget.Image), "Ignored", out var feed);
            Assert.Null(feed);
            var copy = design with { Id = $"copy-{gadget.Key}", Title = $"My {gadget.Title}" };
            shelf.Import(copy);
            var entry = shelf.Find(copy.Id);
            Assert.Equal(gadget, entry.Recipe.Classic);
            Assert.Equal(gadget.Sample, entry.IsDemo);
            Assert.Contains("data:image/png;base64,", Cards.Render(entry, new(""), "medium", Now, desktop: true).Template);
            Assert.True(Cards.Render(entry, new(""), "medium", Now).Placeholder);
            Assert.DoesNotContain(copy.Id, Cards.Pick(shelf, "").Template);
            Assert.Null((copy with { Kind = "note" }).Current().Classic);
        }
    }

    [Fact]
    public void DesktopClassicsRejectSourcesHiddenArtAndOtherLayouts()
    {
        var clock = Recipe.Example("classic");
        Assert.Throws<InvalidDataException>(() => (clock with { Source = "Sensor" }).Validate());
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(clock.Export().Replace("classic-clock.png", "earth.png")));
        var card = JsonNode.Parse(clock.Card!.Value.GetRawText())!;
        var body = card["body"]!.AsArray();
        void Check() => (clock with { Card = JsonSerializer.SerializeToElement(card) }).Validate();
        body[0]!["isVisible"] = false;
        Assert.Throws<InvalidDataException>(Check);
        body[0]!["isVisible"] = true;
        body.Add(body[0]!.DeepClone());
        Assert.Throws<InvalidDataException>(Check);
        body.RemoveAt(1);
        card["actions"] = JsonNode.Parse("""[{"type":"Action.OpenUrl","title":"Open","url":"https://example.org/"}]""");
        Assert.Throws<InvalidDataException>(Check);
    }

    [Fact]
    public void PicturePuzzleOnlySlidesAdjacentTilesAndCanBeSolvedAndReplayed()
    {
        var puzzle = new PicturePuzzle();
        Assert.False(puzzle.Move(puzzle.Gap));
        Assert.False(puzzle.Move(12)); // Across a row boundary.
        Assert.False(puzzle.Move(-1));
        Assert.False(puzzle.Move(16));
        foreach (int position in new[] { 15, 14, 10, 6, 7, 11, 10, 14, 15 }) Assert.True(puzzle.Move(position));
        Assert.True(puzzle.Solved);
        Assert.Equal(9, puzzle.Moves);
        Assert.False(puzzle.Move(14));
        puzzle.Reset();
        Assert.False(puzzle.Solved);
        Assert.Equal(0, puzzle.Moves);
        Assert.True(puzzle.Move(15));
    }

    [Theory]
    [InlineData("player")]
    [InlineData("modern-player")]
    public void PlayerWindowsFitTheArtworkEvenWithOlderSavedBounds(string key)
    {
        var template = Recipe.Example("classic");
        var design = DesktopClassic.All.Single(c => c.Key == key);
        var player = Recipe.Parse(template.Export().Replace(template.Classic!.Image, design.Image));
        var shelf = new Shelf();
        shelf.Import(player);
        var window = shelf.Show(player.Id);
        Assert.Equal((design.Width, design.Height), (window.Width, window.Height));
        Assert.Equal((design.Width, design.Height), design.Fit(window.Width + 32, window.Height));
        Assert.Equal((design.Width, design.Height), design.Fit(window.Width, window.Height + 76));
        Assert.False(shelf.Find(player.Id).IsDemo);
    }

    [Fact]
    public void RepeatFollowsTheReportedPlaybackRateAndNeverRestartsPausedOrFinishedTracks()
    {
        MediaProgress Reading(double rate, double age) => MediaProgress.At(TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(70), TimeSpan.FromSeconds(66), Now.AddSeconds(-age), Now, rate);
        var nearEnd = Reading(2, 1);
        Assert.Equal(58, nearEnd.Elapsed);
        Assert.Equal(TimeSpan.FromMilliseconds(850), nearEnd.RestartDelay);
        Assert.Null(Reading(1, 1).RestartDelay);
        Assert.Null(Reading(2, 2).RestartDelay);
        Assert.Null(Reading(1, 90).RestartDelay);
        Assert.Null(Reading(0, 30).RestartDelay);
        Assert.Equal(56, Reading(0, 30).Elapsed);
    }

    [Fact]
    public void UnknownDurationOrMissingTimestampCannotTriggerASeek()
    {
        var last = TimeSpan.FromSeconds(59);
        var unknown = MediaProgress.At(TimeSpan.Zero, TimeSpan.Zero, last, Now, Now, 1);
        Assert.Equal(59, unknown.Elapsed);
        Assert.Null(unknown.RestartDelay);
        var stale = MediaProgress.At(TimeSpan.Zero, TimeSpan.FromMinutes(1), last, DateTimeOffset.MinValue, Now, 1);
        Assert.Null(stale.RestartDelay);
    }

    [Fact]
    public void SeparatingAClassicRestoresItsOwnWidthAndHeightInsteadOfTheGroupBounds()
    {
        var shelf = new Shelf();
        var clock = Recipe.Example("classic");
        shelf.Apply(clock);
        shelf.Apply(Tea);
        var original = shelf.Show(clock.Id);
        var size = (original.Width, original.Height);
        shelf.Arrange(clock.Id, "group", "tea");
        shelf.Hide("tea");
        var remaining = Assert.Single(shelf.Groups);
        Assert.Equal(size, (remaining.Width, remaining.Height));
        remaining.Width = 452;
        remaining.Height = 420;
        shelf.Arrange(clock.Id, "group", "tea");
        var restored = JsonSerializer.Deserialize<Shelf>(JsonSerializer.Serialize(shelf, Recipe.Json), Recipe.Json)!;
        restored.Arrange(clock.Id, "detach");
        var detached = restored.Show(clock.Id);
        Assert.Equal((452, 420), (detached.Width, detached.Height));
        Assert.All(restored.Groups, group => Assert.Null(group.CustomWidths));
    }

    [Theory]
    [InlineData(1, 0, 1, 800, 400, 0, 0, 800, 400)]
    [InlineData(2, 0.75, 0.25, 800, 400, 400, 0, 400, 200)]
    [InlineData(2, 0.75, 0.25, 400, 200, 200, 0, 200, 100)]
    [InlineData(1.5, 0, 1, 300, 600, 0, 200, 200, 400)]
    [InlineData(16, 1, 0, 5, 1, 4, 0, 1, 1)]
    public void SnapshotZoomKeepsTheRequestedRegionInsideTheSource(double zoom, double x, double y,
        int width, int height, int left, int top, int cropWidth, int cropHeight)
    {
        var view = new ImageView(zoom, x, y);
        Assert.Equal(new Rectangle(left, top, cropWidth, cropHeight), view.SourceRectangle(width, height));
    }

    [Fact]
    public void EditingTheSnapshotViewKeepsTheConnectionButExportsOnlyTheDesign()
    {
        var map = Recipe.Example("map");
        var shelf = new Shelf();
        shelf.Apply(map);
        shelf.Replace(shelf.Find(map.Id) with { ProtectedAddress = "local-connection" });
        var design = JsonNode.Parse(map.Export())!;
        design["imageView"] = new JsonObject { ["zoom"] = 2 };
        var zoomed = Recipe.Parse(design.ToJsonString());
        shelf.Apply(zoomed);
        Assert.Equal(new Rectangle(100, 50, 200, 100), zoomed.ImageView!.SourceRectangle(400, 200));
        Assert.Equal("local-connection", shelf.Find(map.Id).ProtectedAddress);
        var exported = shelf.Find(map.Id).Recipe.Export();
        Assert.DoesNotContain("local-connection", exported);
        var imported = Recipe.FromExchange(exported, "Ignored");
        Assert.Equal(zoomed.ImageView, imported.ImageView);
        Assert.Equal(map.MapUrl, imported.MapUrl);
        Assert.DoesNotContain("imageView", map.Export());
    }

    [Fact]
    public void ImageViewRequiresABoundedZoomAndAMapImageBinding()
    {
        var map = Recipe.Example("map");
        foreach (var view in new ImageView[] { new(0.5), new(17), new(2, -0.1), new(2, 0.5, 1.1), new(double.NaN) })
            Assert.Throws<InvalidDataException>(() => (map with { ImageView = view }).Validate());
        Assert.Throws<InvalidDataException>(() => (Recipe.Example("note") with { ImageView = new(2) }).Validate());
        var design = JsonNode.Parse(map.Export())!;
        design["imageView"] = new JsonObject { ["zoom"] = 2, ["url"] = "other" };
        Assert.Throws<JsonException>(() => Recipe.Parse(design.ToJsonString()));
        design["imageView"]!.AsObject().Remove("url");
        design["card"]!["body"]!.AsArray().RemoveAt(0);
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(design.ToJsonString()));
    }

    [Fact]
    public void SnapshotZoomAcceptsDetailConditionsButNotHiddenOrTimerOnlyImages()
    {
        var map = Recipe.Example("map") with { ImageView = new(2) };
        var design = JsonNode.Parse(map.Export())!;
        var body = design["card"]!["body"]!.AsArray();
        var group = new JsonObject { ["$when"] = "${showDetails}", ["type"] = "Container",
            ["items"] = new JsonArray(body[0]!.DeepClone()) };
        body[0] = group;
        Recipe.Parse(design.ToJsonString());
        group["isVisible"] = false;
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(design.ToJsonString()));
        group["isVisible"] = true;
        group["items"]![0]!["$when"] = "${canStart}";
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(design.ToJsonString()));
    }

    [Fact]
    public void ZoomRejectsOversizedPreviewPixelsEvenWhenThePngFitsTheByteBudget()
    {
        var map = Recipe.Example("map") with { SampleImage = "https://widgetcanvas.net/art/earth.png" };
        var bytes = Snapshot.Sample(map, Now).Image!;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), 5000);
        var wide = map with { SampleImage = "data:image/png;base64," + Convert.ToBase64String(bytes) };
        wide.Validate();
        Assert.Throws<InvalidDataException>(() => (wide with { ImageView = new(2) }).Validate());
    }

    [Fact]
    public void PcCardDistinguishesMissingGpuFromIdleAndKeepsReadingsAtSmall()
    {
        var cpu = Recipe.Example("system");
        var gpu = cpu with { Chart = "cpu-gpu-ram" };
        var usage = new PcUsage(PcUsage.ProcessorLoad(60, 80, 20), null, 16UL << 30, 4UL << 30);
        var plain = usage.Reading(false, Now, null);
        Assert.Equal("CPU 40% · RAM 75%", plain.Value);
        Assert.DoesNotContain("GPU", plain.Value);
        var reading = usage.Reading(true, Now, [1, 2, 3]);
        var imported = Entry.New(Recipe.FromExchange(gpu.Export(), "Ignored", out var offer));
        Assert.Null(offer);
        Assert.False(imported.IsDemo);
        var small = Cards.Render(imported, reading, "small", Now);
        Assert.Contains("GPU unavailable", small.Data);
        Assert.DoesNotContain("base64", small.Data);
        Assert.Contains("GPU 0%", (usage with { Gpu = 0 }).Reading(true, Now, null).Value);
        Assert.Contains("data:image/png", Cards.Render(imported, reading, "medium", Now).Data);
        Assert.Throws<InvalidDataException>(() => (gpu with { Source = "Remote" }).Validate());
        Assert.Throws<InvalidDataException>(() => (gpu with { Chart = "sparkline" }).Validate());
        Assert.Throws<InvalidDataException>(() => (Recipe.Example("json") with { Chart = gpu.Chart }).Validate());
        Assert.Throws<InvalidDataException>(() => PcUsage.ProcessorLoad(0, 0, 0));
    }

    [Fact]
    public void GpuCombinesProcessesOnOneEngineButNotSeparateAdaptersOrEngines()
    {
        const string first = "pid_11_luid_0x0_0x1_phys_0_eng_0_engtype_3D";
        var result = PcUsage.BusiestGpuEngine([
            (first, 23.5), ("pid_22_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 25),
            ("pid_11_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 19),
            ("pid_11_luid_0x0_0x2_phys_0_eng_0_engtype_3D", 38),
            ("_Total", 95), (first, double.NaN)
        ]);
        Assert.Equal(48.5, result);
        Assert.Null(PcUsage.BusiestGpuEngine([]));
        Assert.Equal(0d, PcUsage.BusiestGpuEngine([(first, 0)]));
        Assert.Equal(100d, PcUsage.BusiestGpuEngine([(first, 100.01)]));
    }

    [Fact]
    public void ChecksKeepRecentObservationsWithoutMixingDemoDataOrConnections()
    {
        var recipe = Recipe.Example("json") with { Chart = "checks", HealthyValue = "OK" };
        var view = new ChartHistory();
        var demo = Entry.New(recipe);
        Assert.Contains(0d, view.Observe(demo, Snapshot.Sample(recipe, Now)));
        var live = demo with { ProtectedAddress = "first" };
        Assert.Equal([1d], view.Observe(live, new("OK")));
        Assert.Empty(view.Observe(live, Snapshot.Failure("Offline")));
        Assert.Equal([1d, -1d, 0d], view.Observe(live, new("Degraded")));
        for (int i = 0; i < 32; i++) view.Observe(live, new("OK"));
        var last = view.Observe(live, new("OK"));
        Assert.Equal(32, last.Length);
        Assert.All(last, n => Assert.Equal(1d, n));
        Assert.Equal([0d], view.Observe(live with { ProtectedAddress = "other" }, new("Degraded")));
    }

    [Fact]
    public void NumericChartsRejectInvalidReadingsAndDoNotBridgeMissingHistory()
    {
        var view = new ChartHistory();
        var live = Entry.New(Recipe.Example("json") with { Chart = "sparkline" }) with { ProtectedAddress = "opaque" };
        Assert.Equal([1.25], view.Observe(live, new("1.25")));
        Assert.Throws<InvalidDataException>(() => view.Observe(live, new("NaN")));
        Assert.Empty(view.Observe(live, Snapshot.Failure("Timeout")));
        Assert.Equal([2d], view.Observe(live, new("2")));
        var battery = live with { Recipe = live.Recipe with { Chart = "battery" } };
        Assert.Equal([0d], view.Observe(battery, new("0")));
        Assert.Throws<InvalidDataException>(() => view.Observe(battery, new("101")));
    }

    [Fact]
    public void ChartImageReachesDesktopAndMediumBoardButNotSmallOrExport()
    {
        var recipe = Recipe.Parse("""
            {"version":2,"id":"charge","title":"Charge","kind":"json","field":"state","source":"Sensor",
             "chart":"battery","card":{"type":"AdaptiveCard","version":"1.5","body":[
                {"type":"TextBlock","text":"${value}% ${time}"},
                {"type":"Image","url":"${image}","$when":"${showImage}"}]}}
            """);
        var entry = Entry.New(recipe);
        var snapshot = new Snapshot("78", Now, Image: [1, 2, 3]);
        Assert.Contains("data:image/png;base64", Cards.Render(entry, snapshot, "large", Now, desktop: true).Template);
        Assert.Contains("data:image/png;base64", Cards.Render(entry, snapshot, "medium", Now).Data);
        Assert.DoesNotContain("base64", Cards.Render(entry, snapshot, "small", Now).Data);
        Assert.DoesNotContain("base64", recipe.Export());
        Assert.Throws<InvalidDataException>(() => (recipe with { Chart = null }).Validate());
        Assert.Throws<InvalidDataException>(() => (recipe with { Chart = "checks" }).Validate());
        Assert.Throws<InvalidDataException>(() => (recipe with { SampleImage = "https://example.org" }).Validate());
    }

    [Theory]
    [InlineData("<rss><channel><title>Channel</title><item><title><![CDATA[First story]]></title></item><item><title>Other</title></item></channel></rss>")]
    [InlineData("<feed xmlns='http://www.w3.org/2005/Atom'><entry><title> First   story </title></entry></feed>")]
    public void HeadlinesReadOnlyTheFirstPlainItemTitle(string xml)
    {
        var snap = Snapshot.Headline(System.Text.Encoding.UTF8.GetBytes(xml), Now);
        Assert.Equal("First story", snap.Value);
        Assert.Equal(Now, snap.At);
        Assert.NotNull(Snapshot.Headline("<rss><item><title>https://example.org</title></item></rss>"u8.ToArray(), Now).Error);
        Assert.Throws<System.Xml.XmlException>(() => Snapshot.Headline("<!DOCTYPE rss><rss/>"u8.ToArray(), Now));
    }

    [Fact]
    public void FileAndClipboardImportShareOneOfflineFormat()
    {
        var timer = Recipe.Example("timer") with { Id = "preview", Seconds = 1500 };
        var pasted = Recipe.FromExchange("```json\r\n" + timer.Export() + "\r\n```", "Ignored");
        Assert.Equal("preview", pasted.Id);
        Assert.Equal(1500, pasted.Seconds);
        Assert.True(CardTemplate.HasAction(pasted, "pause"));
        var card = Recipe.FromExchange("""{"type":"AdaptiveCard","version":"1.5","body":[{"type":"TextBlock","text":"Trip"}]}""", "Train");
        Assert.Equal("Train", card.Title);
        Assert.StartsWith("card-", card.Id);
        Assert.ThrowsAny<JsonException>(() => Recipe.FromExchange("text before " + timer.Export(), "Ignored"));
    }

    [Fact]
    public void WidgetExportDoesNotTransferSourcePermissionOrLiveState()
    {
        var live = new Entry(Recipe.Example("glucose"), new Countdown(31415), "private-address", true);
        var json = live.Recipe.Export();
        Assert.DoesNotContain("private-address", json);
        Assert.DoesNotContain("31415", json);
        var imported = Entry.New(Recipe.FromExchange(json, "Ignored"));
        Assert.True(imported.IsDemo);
        Assert.False(imported.ShareReading);
        Assert.Equal("glucose", imported.Recipe.Kind);
        Assert.True(JsonElement.DeepEquals(live.Recipe.Card!.Value, imported.Recipe.Card!.Value));
        Assert.Throws<JsonException>(() => Recipe.FromExchange(JsonSerializer.Serialize(live, Recipe.Json), "Ignored"));
    }

    [Fact]
    public void TimeWindowUsesSensorTimeAndDoesNotFillMissingSamples()
    {
        var data = JsonSerializer.SerializeToElement(new object[]
        {
            new { sgv = 117, date = Now.AddMinutes(-15).ToUnixTimeMilliseconds(), direction = "Flat" },
            new { sgv = 999, date = Now.ToUnixTimeMilliseconds() },
            new { sgv = 104, dateString = "2026-01-01T10:15:00Z" },
            new { sgv = 105, dateString = "2026-01-01T10:15:00Z" },
            new { sgv = 120, dateString = "2026-01-01T05:59:59Z" },
            new { sgv = 122, dateString = "2026-01-01T12:00:01Z" },
            new { type = "mbg", sgv = 116, date = Now.ToUnixTimeMilliseconds() },
            new { sgv = "bad" }
        });
        var view = Snapshot.Glucose(data, Now, 6);
        Assert.Equal("117 mg/dL", view.Value);
        Assert.Equal([104, 117], view.Series!.Select(r => r.Value));
        Assert.Contains("Flat", view.Trend);
        Assert.Contains("Stale", view.TimeLabel(Now));
        Assert.DoesNotContain("Stale", view.TimeLabel(Now.AddMinutes(-1)));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[null, 1, {}, {\"sgv\": 112, \"date\": -42}]")]
    [InlineData("{\"error\":\"unavailable\"}")]
    public void EmptyAndInvalidLiveDataNeverBecomeFakeReadings(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var view = Snapshot.Glucose(doc.RootElement, Now, 6);
        Assert.NotNull(view.Error);
        Assert.Null(view.Series);
        Assert.DoesNotContain("mg/dL", view.Value);
    }

    [Fact]
    public void NightscoutRequestBoundsTheWindowAndKeepsExistingParameters()
    {
        var uri = Feeds.Query(Sugar, Feeds.Address("https://example.org/entries.json?unit=test"), Now);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("unit=test&", query);
        Assert.Contains($"find[date][$gte]={Now.AddHours(-6).ToUnixTimeMilliseconds()}", query);
        Assert.Contains($"find[date][$lte]={Now.ToUnixTimeMilliseconds()}", query);
        Assert.Contains("count=361", query);
        Assert.Throws<InvalidDataException>(() => Feeds.Address("http://example.org"));
        Assert.Throws<InvalidDataException>(() => Feeds.Address("https://guest@example.org"));
    }

    [Fact]
    public void ConsentControlsTheEntireCardNotJustVisibility()
    {
        var entry = Entry.New(Sugar) with { ProtectedAddress = "opaque-connection" };
        var view = new Snapshot("103 mg/dL", Now, "Flat", [], [1, 2, 3]);
        var shared = Cards.Render(entry with { ShareReading = true }, view, "large", Now);
        Assert.Contains("103 mg/dL", shared.Data);
        Assert.Contains("data:image/png;base64", shared.Data);
        Assert.DoesNotContain("opaque-connection", shared.Template + shared.Data);
        var small = Cards.Render(entry with { ShareReading = true }, view, "small", Now);
        Assert.DoesNotContain("base64", small.Data);
        var revoked = Cards.Render(entry, view, "large", Now);
        Assert.True(revoked.Placeholder);
        foreach (var secret in new[] { "103", "Flat", "base64", "opaque-connection" })
            Assert.DoesNotContain(secret, revoked.Template + revoked.Data);
    }

    [Theory]
    [InlineData("glucose")]
    [InlineData("map")]
    public void MediumBoardIncludesTheBoundImageAndKeepsItsContext(string kind)
    {
        var recipe = Recipe.Example(kind);
        var snapshot = Snapshot.Sample(recipe, Now) with { Image = [1, 2, 3] };
        var medium = Cards.Render(Entry.New(recipe), snapshot, "medium", Now);
        using var template = JsonDocument.Parse(medium.Template);
        using var data = JsonDocument.Parse(medium.Data);
        var body = template.RootElement.GetProperty("body");
        Assert.Equal("data:image/png;base64,AQID", data.RootElement.GetProperty("image").GetString());
        if (kind == "glucose")
        {
            Assert.Contains(body.EnumerateArray(), item => item.TryGetProperty("text", out var text) && text.ValueEquals("${time}"));
            Assert.Contains(body.EnumerateArray(), item => item.TryGetProperty("text", out var text) && text.ValueEquals("${trend}"));
            var plot = body.EnumerateArray().Single(item => item.GetProperty("type").ValueEquals("Container"));
            Assert.Contains(plot.GetProperty("items").EnumerateArray(), item =>
                item.GetProperty("type").ValueEquals("Image") && item.GetProperty("url").ValueEquals("${image}"));
        }
        else
        {
            Assert.Contains(body.EnumerateArray(), item => item.GetProperty("type").ValueEquals("Image")
                && item.GetProperty("url").ValueEquals("${image}"));
            Assert.Contains(body.EnumerateArray(), item => item.TryGetProperty("text", out var text) && text.ValueEquals("${caption}"));
            Assert.Equal("${mapUrl}", template.RootElement.GetProperty("actions")[0].GetProperty("url").GetString());
        }
    }

    [Theory]
    [InlineData("small", 100)]
    [InlineData("medium", 0)]
    [InlineData("medium", 45001)]
    public void BoardOmitsTheImageAndItsBindingTogether(string size, int length)
    {
        var recipe = Recipe.Example("map");
        var card = Cards.Render(Entry.New(recipe), new Snapshot("", Image: new byte[length]), size, Now);
        Assert.DoesNotContain("${image}", card.Template);
        Assert.DoesNotContain("base64", card.Data);
        Assert.Contains("${caption}", card.Template);
        Assert.Contains("Action.OpenUrl", card.Template);
    }

    [Fact]
    public void TimerUsesAbsoluteTimeAndPauseSurvivesRestart()
    {
        var timer = Entry.New(Tea).Timer.Act("start", Tea.Seconds, Now);
        Assert.Equal(0, timer.Left(Now.AddDays(1)));
        var paused = timer.Act("pause", Tea.Seconds, Now.AddSeconds(30));
        var restored = JsonSerializer.Deserialize<Countdown>(JsonSerializer.Serialize(paused))!;
        Assert.Equal(210, restored.Left(Now.AddDays(1)));
        var resumed = restored.Act("start", Tea.Seconds, Now.AddDays(1));
        Assert.Equal(150, resumed.Left(Now.AddDays(1).AddMinutes(1)));
        var card = Cards.Render(new Entry(Tea, resumed), new(""), "medium", Now.AddDays(1));
        Assert.Contains("Ends", card.Data);
        Assert.Contains("pause", card.Template);
        Assert.Contains("isUserContextAuthenticated", card.Template);
    }

    [Fact]
    public void GroupEditAndDetachPreserveSharedStateAndCopiesAreIndependent()
    {
        var shelf = new Shelf();
        shelf.Apply(Tea);
        shelf.Apply(Sugar);
        shelf.Apply(Tea with { Id = "coffee" });
        shelf.Arrange("tea", "group", "sugar");
        shelf.Arrange("tea", "up");
        shelf.Arrange("tea", "lock");
        shelf.Arrange("sugar", "behind");
        var group = Assert.Single(shelf.Groups);
        Assert.Equal(["tea", "sugar"], group.Items);
        Assert.True(group.Locked);
        Assert.Equal("behind", group.Mode);
        shelf.TimerAction("tea", "start");
        var deadline = shelf.Find("tea").Timer.Deadline;
        shelf.Apply(Tea with { Title = "Earl Grey" });
        shelf.Arrange("tea", "detach");
        Assert.NotNull(deadline);
        Assert.Equal(deadline, shelf.Find("tea").Timer.Deadline);
        Assert.Null(shelf.Find("coffee").Timer.Deadline);
        Assert.Equal(2, shelf.Groups.Count);
        shelf.Arrange("tea", "hide");
        Assert.Single(shelf.Groups);
        Assert.Equal(deadline, shelf.Find("tea").Timer.Deadline);
    }

    [Fact]
    public void NewBindingDoesNotInheritConsent()
    {
        var shelf = new Shelf();
        shelf.Apply(Sugar);
        shelf.Replace(shelf.Find("sugar") with { ProtectedAddress = "opaque", ShareReading = true });
        shelf.Apply(Sugar with { Grid = false });
        Assert.True(shelf.Find("sugar").ShareReading);
        shelf.Apply(Sugar with { Source = "Different source" });
        Assert.Null(shelf.Find("sugar").ProtectedAddress);
        Assert.False(shelf.Find("sugar").ShareReading);
    }

    [Fact]
    public void FailedEditingLeavesExistingFileUntouched()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new Store(dir.FullName);
            store.Change(s => s.Apply(Tea));
            var before = File.ReadAllText(store.FileName);
            Assert.Throws<InvalidDataException>(() => store.Change(s =>
            {
                s.Show("tea");
                s.Apply(Tea with { Blocks = ["countdown", "execute"] });
            }));
            Assert.Equal(before, File.ReadAllText(store.FileName));
            Assert.Throws<JsonException>(() => Recipe.Parse("""{"version":1,"script":"untrusted"}"""));
            Assert.Throws<InvalidDataException>(() => (Sugar with { Source = "https://example.org" }).Validate());
            Assert.Throws<InvalidDataException>(() => (Sugar with { Blocks = ["value"] }).Validate());
        }
        finally { File.Delete(Path.Combine(dir.FullName, "shelf.json")); dir.Delete(); }
    }

    [Fact]
    public void UngroupRestoresBothCustomHeightsAcrossSavesAndReordering()
    {
        var shelf = new Shelf();
        shelf.Apply(Tea);
        shelf.Apply(Sugar);
        shelf.Show("tea").Height = 275;
        var original = shelf.Show("sugar");
        original.Height = 465;
        original.Width = 490;
        original.Locked = true;

        foreach (var detach in new[] { "tea", "sugar" })
        {
            shelf.Arrange("tea", "group", "sugar");
            shelf.Arrange("tea", "up");
            Assert.Equal(740, Assert.Single(shelf.Groups).Height);
            shelf = JsonSerializer.Deserialize<Shelf>(JsonSerializer.Serialize(shelf, Recipe.Json), Recipe.Json)!;
            shelf.Arrange(detach, "detach");
            Assert.Equal(2, shelf.Groups.Count);
            Assert.Equal(275, shelf.Show("tea").Height);
            Assert.Equal(465, shelf.Show("sugar").Height);
            var remaining = shelf.Groups.Single(g => g.Key == original.Key);
            Assert.Equal(490, remaining.Width);
            Assert.True(remaining.Locked);
        }
    }

    [Fact]
    public void MovingOneWidgetBetweenGroupsTransfersOnlyItsOwnHeight()
    {
        var shelf = new Shelf();
        shelf.Apply(Tea);
        shelf.Apply(Sugar);
        shelf.Apply(Recipe.Example("map"));
        shelf.Apply(Tea with { Id = "coffee" });
        shelf.Show("tea").Height = 300;
        shelf.Show("sugar").Height = 700;
        shelf.Arrange("tea", "group", "sugar");
        shelf.Arrange("coffee", "group", "sugar");
        Assert.Equal(1200, shelf.Show("sugar").Height);
        shelf.Arrange("tea", "group", "map");
        Assert.Equal(924, shelf.Show("sugar").Height);
        Assert.Equal(660, shelf.Show("map").Height);
        shelf.Hide("coffee");
        Assert.Equal(700, shelf.Show("sugar").Height);
        shelf.Arrange("tea", "detach");
        Assert.Equal(300, shelf.Show("tea").Height);
        Assert.Equal(360, shelf.Show("map").Height);
    }

    [Fact]
    public void OlderGroupsWithoutIndividualHeightsShrinkToRecipeDefaults()
    {
        var shelf = new Shelf();
        shelf.Apply(Tea);
        shelf.Apply(Sugar);
        shelf.Groups.Add(new Group { Items = ["sugar", "tea"], Height = 1092 });
        for (int i = 0; i < 3; i++)
        {
            shelf.Arrange("tea", "detach");
            Assert.Equal(420, shelf.Show("sugar").Height);
            Assert.Equal(224, shelf.Show("tea").Height);
            shelf.Arrange("tea", "group", "sugar");
            Assert.Equal(644, shelf.Show("sugar").Height);
        }
    }

    [Fact]
    public void JsonMetricOnlyReadsTheSelectedScalar()
    {
        var data = JsonSerializer.SerializeToElement(new { current = new { temperature = 17.5, other = "hidden" } });
        Assert.Equal("17.5", Snapshot.Metric(data, "current.temperature", Now).Value);
        Assert.NotNull(Snapshot.Metric(data, "current", Now).Error);
        Assert.NotNull(Snapshot.Metric(data, "missing.field", Now).Error);
    }

    [Theory]
    [InlineData("""{"state":{"open":false}}""", "False")]
    [InlineData("""{"state":{"open":true}}""", "True")]
    [InlineData("""{"state":{"open":0}}""", "0")]
    [InlineData("""{"state":{"open":null}}""", null)]
    [InlineData("""{"state":{}}""", null)]
    public void PublicFeedDistinguishesFalseAndZeroFromUnavailable(string json, string? expected)
    {
        using var data = JsonDocument.Parse(json);
        var reading = Snapshot.Metric(data.RootElement, "state.open", Now);
        if (expected == null) Assert.NotNull(reading.Error);
        else
        {
            Assert.Null(reading.Error);
            Assert.Equal(expected, reading.Value);
        }
    }

    [Fact]
    public void FeedFailuresNeverBecomeSuccessOrClickableData()
    {
        var data = JsonSerializer.SerializeToElement(new { title = new string('a', 81) });
        Assert.NotNull(Snapshot.Metric(data, "title", Now).Error);
        Assert.Throws<System.Xml.XmlException>(() => Snapshot.Headline("<feed><entry>"u8.ToArray(), Now));
        var card = Cards.Render(Entry.New(Recipe.Example("json")), Snapshot.Failure("HTTP 429"), "small", Now);
        Assert.Contains("HTTP 429", card.Data);
        Assert.DoesNotContain("base64", card.Data);
        Assert.DoesNotContain("Action.OpenUrl", card.Template);
    }

    [Fact]
    public void StandaloneCardsKeepCustomLayoutsAndCannotOverwriteSavedWidgets()
    {
        const string text = """
            {"type":"AdaptiveCard","version":"1.5","body":[
              {"type":"ColumnSet","columns":[
                {"type":"Column","width":2,"items":[{"type":"TextBlock","text":"Platform"}]},
                {"type":"Column","width":"auto","items":[{"type":"TextBlock","text":"4","weight":"Bolder"}]}
              ]},
              {"type":"FactSet","facts":[{"title":"Train","value":"Northbound"}]}
            ]}
            """;
        var standalone = Recipe.Parse(text, "train", "Departure");
        var shelf = new Shelf();
        shelf.Import(standalone);
        Assert.Throws<InvalidOperationException>(() => shelf.Import(standalone with { Title = "Oops" }));
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(text, allowPreview: false));
        var entry = shelf.Find("train");
        Assert.Equal("Departure", entry.Recipe.Title);
        var desktop = Cards.Render(entry, new(""), "large", Now, desktop: true);
        var board = Cards.Render(entry, new(""), "large", Now);
        using var original = JsonDocument.Parse(text);
        using var native = JsonDocument.Parse(desktop.Template);
        using var pin = JsonDocument.Parse(board.Template);
        Assert.True(JsonElement.DeepEquals(original.RootElement, native.RootElement));
        Assert.True(JsonElement.DeepEquals(native.RootElement.GetProperty("body")[0], pin.RootElement.GetProperty("body")[1]));
    }

    [Fact]
    public void OldLibraryUpgradesWithoutLosingConnectionsPlacementOrTimer()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new Store(dir.FullName);
            store.Change(s =>
            {
                s.Widgets.Add(new(Sugar with { Blocks = ["time", "value", "sparkline"] }, new(0), "protected", true));
                s.Widgets.Add(new(Tea, new(77)));
                s.Arrange("tea", "group", "sugar");
            });
            var first = store.Read();
            var glucose = first.Find("sugar");
            Assert.Equal("protected", glucose.ProtectedAddress);
            Assert.True(glucose.ShareReading);
            Assert.Equal("time", glucose.Recipe.Card!.Value.GetProperty("body")[0].GetProperty("id").GetString());
            Assert.Null(glucose.Recipe.Blocks);
            store.Change(s => s.Apply(s.Find("tea").Recipe with { Title = "Breakfast" }));
            var second = store.Read();
            Assert.Equal(77, second.Find("tea").Timer.Remaining);
            Assert.Equal(["sugar", "tea"], Assert.Single(second.Groups).Items);
            Assert.DoesNotContain("\"blocks\"", File.ReadAllText(store.FileName));
        }
        finally { File.Delete(Path.Combine(dir.FullName, "shelf.json")); dir.Delete(); }
    }

    [Fact]
    public void SameTimerTemplateProducesLocalTicksAndAuthenticatedBoardActions()
    {
        var entry = new Entry(Recipe.Example("timer"), new Countdown(0, Now.AddSeconds(70)));
        var native = Cards.Render(entry, new(""), "large", Now, desktop: true);
        var pin = Cards.Render(entry, new(""), "small", Now);
        Assert.Contains("01:10", native.Template);
        Assert.DoesNotContain("${", native.Template);
        Assert.Contains("pause", native.Template);
        Assert.DoesNotContain("\"start\"", native.Template);
        Assert.Contains("Ends", pin.Data);
        Assert.Contains("isUserContextAuthenticated", pin.Template);
        Assert.DoesNotContain("reset", pin.Template);
    }

    [Theory]
    [InlineData("""{"type":"Image","url":"https://example.org/image.png"}""")]
    [InlineData("""{"type":"Container","items":[],"backgroundImage":"https://example.org/remote"}""")]
    [InlineData("""{"type":"TextBlock","text":"${unrecognized}"}""")]
    [InlineData("""{"type":"TextBlock","text":"${if(x,y,z)}"}""")]
    [InlineData("""{"type":"TextBlock","text":"ok","selectAction":{"type":"Action.Execute","verb":"save"}}""")]
    [InlineData("""{"type":"TextBlock","text":"ok","wrap":"sometimes"}""")]
    [InlineData("""{"type":"ColumnSet","columns":[{"type":"Column","items":[{"type":"Media"}]}]}""")]
    public void ImportRejectsUnsupportedContentEvenWhenNested(string element)
    {
        string document = """{"type":"AdaptiveCard","version":"1.5","body":[""" + element + "]}";
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(document));
    }

    [Theory]
    [InlineData("""{"type":"Action.Execute","title":"Save","verb":"save"}""")]
    [InlineData("""{"type":"Action.Execute","title":"Start","verb":"start"}""")]
    [InlineData("""{"type":"Action.OpenUrl","title":"Open","url":"file:///private"}""")]
    [InlineData("""{"type":"Action.OpenUrl","title":"Open","url":"https://example.org/?value=${title}"}""")]
    public void StaticCardCannotInvokeRuntimeOperationsOrDynamicLinks(string action)
    {
        string document = """{"type":"AdaptiveCard","version":"1.5","body":[],"actions":[""" + action + "]}";
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(document));
    }

    [Fact]
    public void DesktopCanRenderAPrivateReadingWhileBoardGetsNoData()
    {
        var entry = Entry.New(Recipe.Example("glucose")) with { ProtectedAddress = "private-endpoint" };
        var snapshot = new Snapshot("110 mg/dL", Now, "Flat", [new Reading(Now, 110, "Flat")], [1, 2, 3]);
        var desktop = Cards.Render(entry, snapshot, "large", Now, desktop: true);
        Assert.Contains("110 mg/dL", desktop.Template);
        Assert.Contains("data:image/png;base64", desktop.Template);
        Assert.DoesNotContain("private-endpoint", desktop.Template);
        var pin = Cards.Render(entry, snapshot, "large", Now);
        Assert.True(pin.Placeholder);
        Assert.DoesNotContain("110", pin.Template + pin.Data);
        Assert.DoesNotContain("base64", pin.Template + pin.Data);
    }
}
