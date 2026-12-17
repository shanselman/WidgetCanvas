using System.Net;
using System.Text.Json;
using static WidgetCore.EverydayPlan;

namespace WidgetCore.Tests;

public class EverydayTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 16, 18, 0, TimeSpan.Zero);
    private static readonly Recipe Template = Recipe.Example("everyday");
    private static Recipe Report(EverydayPlan plan, string field) => (Template with
    {
        Kind = "json", Source = "Report", Field = field, Plan = plan, Format = plan is Print ? "arrivalTime" : null
    }).Current();

    [Fact]
    public void OverlapUsesActualInstantsAcrossDifferentDstTransitionsAndOvernight()
    {
        var plan = Assert.IsType<Call>(Template.Plan);
        Assert.Equal("42 min of overlap left", Everyday.Calculate(plan, Now).Value);
        // US daylight time has started, but London is still on GMT.
        Assert.Equal("102 min of overlap left", Everyday.Calculate(plan, Now.AddDays(-85)).Value);
        var night = new Hours("Night", "America/New_York", "22:00", "04:00");
        var spring = new DateTimeOffset(2026, 3, 8, 6, 30, 0, TimeSpan.Zero);
        Assert.Equal("90 min of overlap left", Everyday.Calculate(new Call(night, night), spring).Value);
    }

    [Fact]
    public void LaundryComparesWholeCyclesAcrossMidnightAndChoosesFirstTie()
    {
        var plan = new Laundry(90, [new("00:00", 5), new("01:00", 20), new("16:00", 1), new("16:30", 40), new("23:30", 5)]);
        var result = Everyday.Calculate(plan, Now, TimeZoneInfo.Utc);
        Assert.Equal("Start 23:30", result.Value);
        Assert.Contains("01:00", result.Detail);
        Assert.Contains("5¢", result.Footer);
        Assert.Equal("Start now", Everyday.Calculate(plan, Now.AddMinutes(432), TimeZoneInfo.Utc).Value);
    }

    [Fact]
    public void DinnerWorksBackwardsAndPoolReportsNextChangeNotOccupancy()
    {
        var dinner = new Dinner("18:30", [new("Peas", 7), new("Potatoes", 55)]);
        Assert.Equal("Potatoes · 17:35", Everyday.Calculate(dinner, Now, TimeZoneInfo.Utc).Value);
        Assert.Equal("Peas · 18:23", Everyday.Calculate(dinner, Now.AddMinutes(80), TimeZoneInfo.Utc).Value);
        var pool = new Pool(6, [new("00:00", 0), new("12:00", 3), new("18:00", 1)]);
        var result = Everyday.Calculate(pool, Now, TimeZoneInfo.Utc);
        Assert.Contains("3 lap lanes until 18:00", result.Value);
        Assert.Contains("not occupancy", result.Footer);
        Assert.Equal(1, Assert.IsType<EverydayPlot.Lanes>(result.Diagram).Next);
    }

    [Fact]
    public void DeskExposureUsesSiteAndCompassRatherThanPcTime()
    {
        var sun = new Sun(ScienceLocation.Redmond, 245, 20);
        var result = Everyday.Calculate(sun, Now, TimeZoneInfo.Utc);
        var plot = Assert.IsType<EverydayPlot.Sunlight>(result.Diagram);
        Assert.Contains(true, plot.Exposed);
        Assert.All(plot.Altitudes.Where((_, i) => plot.Exposed[i]), altitude => Assert.True(altitude > 0));
        Assert.DoesNotContain(true, Assert.IsType<EverydayPlot.Sunlight>(
            Everyday.Calculate(sun with { Bearing = 359, HalfAngle = 5 }, Now).Diagram).Exposed);
    }

    [Fact]
    public void RunwayUsesDecimalBitsAndClampsTheReserve()
    {
        var plan = new Runway("C", 20, 5);
        Assert.Contains("2 h 14 min", Everyday.Recording(plan, 25_100_000_000, Now).Value);
        Assert.Contains("No space", Everyday.Recording(plan, 4_000_000_000, Now).Value);
    }

    [Fact]
    public void RejectsBadSettingsAndPreservesAConfiguredGalleryTile()
    {
        foreach (var plan in new EverydayPlan[] { new Runway(@"\\server", 20, 5), new Laundry(90, [new("03:00", 5)]),
            new Pool(5, [new("00:00", 8)]), new Dinner("8pm", []), new Sun(ScienceLocation.Redmond, 360, 15) })
            Assert.Throws<InvalidDataException>(() => (Template with { Plan = plan }).Validate());
        var original = Template with { Plan = new Dinner("18:30", [new("Peas", 5)]) };
        var shelf = new Shelf();
        shelf.Apply(Recipe.Parse(original.Export().Replace("18:30", "19:00")));
        var example = new WidgetExample(original.Id, original.Title, "Everyday", "", JsonSerializer.SerializeToElement(original, Recipe.Json));
        Assert.True(Assert.Single(GalleryCard.Combine([example], shelf)).Saved);
    }

    [Fact]
    public void MouseIsActionOnlyAndExcludedFromBoardEvenForExistingPins()
    {
        var mouse = Template with { Plan = new Mouse() };
        Assert.Throws<InvalidDataException>(() => mouse.Validate());
        var card = JsonSerializer.SerializeToElement(new
        {
            type = "AdaptiveCard", version = "1.5", body = Template.Card!.Value.GetProperty("body"),
            actions = new[] { new { type = "Action.Execute", verb = "refresh", title = "Locate" } }
        });
        var shelf = new Shelf();
        shelf.Apply(mouse with { Card = card });
        var entry = Assert.Single(shelf.Widgets);
        Assert.DoesNotContain(mouse.Id, Cards.Pick(shelf, "").Template);
        var location = new Snapshot("Left portrait display");
        Assert.DoesNotContain("portrait", Cards.Render(entry, location, "medium", Now).Data);
        Assert.Contains("portrait", Cards.Render(entry, location, "medium", Now, desktop: true).Template);
    }

    [Fact]
    public void PrinterUsesOffsetQualifiedProviderTimeAndBuildKeepsSignedMargin()
    {
        var print = Report(new Print(), "printer.finishAt");
        Snapshot Finish(string time) => EverydayReport.Read(print, JsonSerializer.SerializeToElement(new { printer = new { finishAt = time } }), Now);
        Assert.NotNull(Finish("2026-06-10T19:42:00").Error);
        Assert.NotNull(Finish("2026-06-10T12:00:00Z").Error);
        var reading = Finish("2026-06-10T19:42:00-07:00");
        Assert.Equal(Now, reading.At);
        Assert.Equal(new DateTimeOffset(2026, 6, 11, 2, 42, 0, TimeSpan.Zero), Assert.IsType<EverydayPlot.Finish>(reading.Diagram).Estimate);
        var build = Report(new Build(100), "marginMB");
        Assert.Contains("over", EverydayReport.Read(build, JsonSerializer.SerializeToElement(new { marginMB = -8.2 }), Now).Value);
        Assert.NotNull(EverydayReport.Read(build, JsonSerializer.SerializeToElement(new { marginMB = 125 }), Now).Error);
    }

    [Fact]
    public async Task StructuredReportsUseAuthorizedGetAndNeverCountTheSameRunTwice()
    {
        var design = Report(new Flakes("Checkout"), "runs");
        var entry = Entry.New(design) with { ProtectedAddress = "bearer:opaque" };
        var envelope = await Feeds.ProtectJson(entry, "https://example.invalid/report", "synthetic", Task.FromResult);
        var fixture = new Fixture();
        using var client = new HttpClient(fixture);
        Task<Snapshot> Load(Entry item) => Feeds.Load(item, envelope[Feeds.BearerPrefix.Length..], default, client);
        var result = await Load(entry);
        Assert.Equal("Checkout · 4 retries", result.Value);
        Assert.Contains("3m 8s lost", result.Detail);
        Assert.True(entry.IsPrivate);
        Assert.Equal(result.Value, (await Load(entry)).Value);
        Assert.NotNull((await Load(entry with { Recipe = design with { Plan = new Flakes("Other") } })).Error);
        Assert.Equal(2, fixture.Count);
        fixture.Duplicate = true;
        Assert.NotNull((await Load(entry)).Error);
    }

    private sealed class Fixture : HttpMessageHandler
    {
        public bool Duplicate;
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer synthetic", request.Headers.Authorization?.ToString());
            var body = new { runs = new[] { new { id = "a", test = "Checkout", retries = 1, lostSeconds = 47 },
                new { id = Duplicate ? "a" : "b", test = "Checkout", retries = 3, lostSeconds = 141 } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
        }
    }

    [Fact]
    public void BikeReportsRequireFreshMatchingStationDataAndSeparateDisabledDocks()
    {
        var recipe = Report(new Docks("library", "Library"), "station");
        Snapshot ReportAt(int minutes = 0, string id = "library", bool returning = true, int free = 6) =>
            EverydayReport.Read(recipe, JsonSerializer.SerializeToElement(new { station = new
            {
                id, reportedAt = Now.AddMinutes(minutes), returning, capacity = 18, free, occupied = 10, disabled = 2
            }}), Now);
        Assert.Equal("Library · 6 free docks", ReportAt(-2).Value);
        Assert.Contains("2 out of service", ReportAt().Detail);
        Assert.Contains("closed", ReportAt(returning: false).Value);
        Assert.Contains("Stale", ReportAt(-11).Error);
        Assert.NotNull(ReportAt(1).Error);
        Assert.NotNull(ReportAt(free: 8).Error);
        Assert.NotNull(ReportAt(id: "other").Error);
    }
}
