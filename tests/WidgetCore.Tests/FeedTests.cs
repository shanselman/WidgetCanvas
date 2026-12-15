using System.Net;
using System.Text.Json;
using WidgetCore;

namespace WidgetCore.Tests;

public class FeedTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly Recipe Sensor = Recipe.Example("json") with { Source = "Home Assistant", Field = "state" };
    private const string Endpoint = "https://example.invalid/api/states/sensor.rivian_battery";
    private const string SyntheticToken = "synthetic-test-only";

    [Theory]
    [InlineData("2030-07-12T17:30:00-07:00")]
    [InlineData("2030-07-13T00:30:00Z")]
    [InlineData("2030-07-13T06:00:00.000+05:30")]
    public void ProviderEtaPreservesTheInstantAndUsesThisComputersLocalDay(string timestamp)
    {
        var recipe = Recipe.Parse((Sensor with { Field = "routes.0.summary.arrivalTime", Format = "arrivalTime" }).Export());
        var data = JsonSerializer.SerializeToElement(new { routes = new[] { new { summary = new { arrivalTime = timestamp } } } });
        var instant = new DateTimeOffset(2030, 7, 13, 0, 30, 0, TimeSpan.Zero);
        var sameDay = Snapshot.Metric(data, recipe.Field!, instant, recipe.Format);
        Assert.Equal(instant.ToLocalTime().ToString("t"), sameDay.Value);
        var previousDay = Snapshot.Metric(data, recipe.Field!, instant.AddHours(-26), recipe.Format);
        Assert.Equal(instant.ToLocalTime().ToString("g"), previousDay.Value);
        Assert.Equal(instant.AddHours(-26), previousDay.At);
        Assert.Throws<InvalidDataException>(() => (recipe with { Card = Recipe.Example("note").Card }).Validate());
    }

    [Theory]
    [InlineData("2030-07-13T00:30:00")]
    [InlineData("2030-07-13")]
    [InlineData("2030-07-13T00:30:00+25:00")]
    [InlineData("1969-12-31T23:59:59Z")]
    [InlineData("unknown")]
    [InlineData("   ")]
    public void InvalidOrPastProviderTimesDoNotBecomeEtas(string timestamp)
    {
        var data = JsonSerializer.SerializeToElement(new { timestamp });
        var result = Snapshot.Metric(data, "timestamp", Now, "arrivalTime");
        Assert.NotNull(result.Error);
        Assert.Null(result.At);
    }

    [Fact]
    public void ArrayProjectionCanSelectNestedListsWithoutTakingTheWrongRoute()
    {
        using var doc = JsonDocument.Parse("""
            {"routes":[{"name":"other","legs":[{"seconds":15}]},
                       {"name":"home","legs":[{"seconds":55},{"seconds":1410}]}]}
            """);
        var result = Snapshot.Metric(doc.RootElement, "routes.[name=home].legs.1.seconds", Now, "durationSeconds");
        Assert.Equal("24 min", result.Value);
        Assert.NotNull(Snapshot.Metric(doc.RootElement, "routes.0.legs.0.seconds", DateTimeOffset.MaxValue, "arrivalFromSeconds").Error);
        var atLimit = JsonSerializer.SerializeToElement(Enumerable.Range(0, 1024));
        Assert.Equal("1023", Snapshot.Metric(atLimit, "1023", Now).Value);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("unavailable")]
    public async Task MissingHomeAssistantStateDoesNotLookLikeAnObservation(string state)
    {
        var entry = Entry.New(Sensor) with { ProtectedAddress = "bearer:opaque" };
        var envelope = await Feeds.ProtectJson(entry, Endpoint, SyntheticToken, Task.FromResult);
        using var client = new HttpClient(new Fixture(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { entity_id = "sensor.test", state }))
        }));
        var snapshot = await Feeds.Load(entry, envelope[Feeds.BearerPrefix.Length..], default, client);
        Assert.Equal("The sensor has no current reading.", snapshot.Error);
        Assert.Null(snapshot.At);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task AuthErrorsExplainTheNextStepWithoutEchoingTheBody(HttpStatusCode code)
    {
        var entry = Entry.New(Sensor) with { ProtectedAddress = "bearer:opaque" };
        var envelope = await Feeds.ProtectJson(entry, Endpoint, SyntheticToken, Task.FromResult);
        using var client = new HttpClient(new Fixture(_ => new(code) { Content = new StringContent(SyntheticToken) }));
        var result = await Feeds.Load(entry, envelope[Feeds.BearerPrefix.Length..], default, client);
        Assert.Contains($"HTTP {(int)code}", result.Error);
        Assert.Contains("Source", result.Error);
        Assert.DoesNotContain(SyntheticToken, result.ToString());
    }

    [Fact]
    public void EstimatedArrivalUsesCheckTimeAndIncludesTheDateAcrossMidnight()
    {
        var start = new DateTimeOffset(new DateTime(2026, 1, 5, 23, 55, 0, DateTimeKind.Local));
        var recipe = Recipe.Parse((Sensor with { Format = "arrivalFromSeconds", Field = "routes.0.seconds" }).Export());
        var data = JsonSerializer.SerializeToElement(new { routes = new[] { new { seconds = 900 } } });
        var eta = Snapshot.Metric(data, recipe.Field!, start.ToUniversalTime(), recipe.Format);
        Assert.Equal(start.AddMinutes(15).ToString("g"), eta.Value);
        Assert.Equal(start, eta.At);
        var noon = start.AddHours(-12);
        Assert.Equal(noon.AddMinutes(15).ToString("t"), Snapshot.Metric(data, recipe.Field!, noon, recipe.Format).Value);
    }

    [Fact]
    public void RouteDurationUsesTheFirstRouteNotAnArrivalClock()
    {
        var recipe = Recipe.Parse((Sensor with
        {
            Field = "routes.0.summary.travelTimeInSeconds", Format = "durationSeconds"
        }).Export());
        using var response = JsonDocument.Parse("""
            {"routes":[{"summary":{"travelTimeInSeconds":1401}},{"summary":{"travelTimeInSeconds":3600}}]}
            """);
        var snapshot = Snapshot.Metric(response.RootElement, recipe.Field!, Now, recipe.Format);
        Assert.Equal("24 min", snapshot.Value);
        Assert.Equal(Now, snapshot.At);
        Assert.Contains("24 min", Cards.Render(Entry.New(recipe), snapshot, "small", Now).Data);
        Assert.Throws<InvalidDataException>(() => (recipe with { Chart = "sparkline" }).Validate());
        Assert.Throws<InvalidDataException>(() => (recipe with { Format = "eta" }).Validate());
        Assert.Throws<InvalidDataException>(() => (Recipe.Example("timer") with { Format = recipe.Format }).Validate());
    }

    [Theory]
    [InlineData("0", "0 min")]
    [InlineData("1", "1 min")]
    [InlineData("3600", "1 h 0 min")]
    [InlineData("3661", "1 h 2 min")]
    [InlineData("-1", null)]
    [InlineData("2.5", null)]
    [InlineData("unknown", null)]
    [InlineData("2147483648", null)]
    public void DurationRoundsUpWholeSecondsAndRejectsInvalidInput(string value, string? expected)
    {
        var data = JsonSerializer.SerializeToElement(new { seconds = value });
        var result = Snapshot.Metric(data, "seconds", Now, "durationSeconds");
        if (expected == null) Assert.NotNull(result.Error);
        else Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void ExactSensorSelectionHandlesDottedValuesAndRetainsNumericObjectKeys()
    {
        var recipe = Recipe.Parse((Sensor with { Field = "[entity_id=sensor.rivian_battery].state" }).Export());
        using var data = JsonDocument.Parse("""
            [{"entity_id":"sensor.Rivian_battery","state":"91"},{"entity_id":"sensor.rivian_battery","state":"78"}]
            """);
        Assert.Equal("78", Snapshot.Metric(data.RootElement, recipe.Field!, Now).Value);
        Assert.Equal("91", Snapshot.Metric(data.RootElement, "0.state", Now).Value);
        using var storm = JsonDocument.Parse("""{"0":{"G":{"Scale":0}}}""");
        Assert.Equal("0", Snapshot.Metric(storm.RootElement, "0.G.Scale", Now).Value);
    }

    [Theory]
    [InlineData("""[]""", "0")]
    [InlineData("""[1]""", "-1")]
    [InlineData("""[1]""", "00")]
    [InlineData("""[1]""", "2147483648")]
    [InlineData("""[{"id":"a"}]""", "[id=b].id")]
    [InlineData("""[{"id":"a"},{"id":"a"}]""", "[id=a].id")]
    [InlineData("""[{"id":"b","id":"a"}]""", "[id=a].id")]
    [InlineData("""[{"id":"a"},{}]""", "[id=a].id")]
    [InlineData("""[{"id":1}]""", "[id=1].id")]
    [InlineData("""{"state":1,"state":2}""", "state")]
    [InlineData("""{"state":"\uD800"}""", "state")]
    [InlineData("""{"state":[1]}""", "state")]
    public void BadProjectionsNeverReturnPartialOrAmbiguousData(string json, string field)
    {
        using var data = JsonDocument.Parse(json);
        Assert.NotNull(Snapshot.Metric(data.RootElement, field, Now).Error);
    }

    [Fact]
    public void ArrayAndFieldWorkAreBounded()
    {
        var data = JsonSerializer.SerializeToElement(Enumerable.Range(0, 1025).Select(id => new { id = id.ToString() }));
        Assert.NotNull(Snapshot.Metric(data, "[id=0].id", Now).Error);
        Assert.NotNull(Snapshot.Metric(data, "0.id", Now).Error);
        foreach (string field in new[] { "a.b.c.d.e.f.g.h.i", "rows.[id=].value", "rows.*", "[id=x][id=y]", "a..b", new string('a', 101) })
            Assert.Throws<InvalidDataException>(() => (Sensor with { Field = field }).Validate());
    }

    [Fact]
    public async Task BearerIsRequestScopedAndOnlyTheReadingReachesTheDesktop()
    {
        var entry = Entry.New(Sensor);
        string payload = "";
        string encrypted = await Feeds.ProtectJson(entry, Endpoint, SyntheticToken, text =>
        {
            payload = text;
            return Task.FromResult("opaque");
        });
        var live = entry with { ProtectedAddress = encrypted, ShareReading = true };
        Assert.True(live.IsAuthenticated);
        Assert.True(live.IsPrivate);
        Assert.False(live.IsDemo);
        int requests = 0;
        using var client = new HttpClient(new Fixture(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(Endpoint, request.RequestUri!.AbsoluteUri);
            if (++requests == 1)
            {
                Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
                Assert.Equal(SyntheticToken, request.Headers.Authorization.Parameter);
            }
            else Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"state":"78","attributes":{"other":"hidden"}}""") };
        }));
        var snapshot = await Feeds.Load(live, payload, default, client);
        Assert.Equal("78", snapshot.Value);
        Assert.Equal([78d], new ChartHistory().Observe(live with { Recipe = Sensor with { Chart = "battery" } }, snapshot));
        var desktop = Cards.Render(live, snapshot, "large", Now, desktop: true);
        var board = Cards.Render(live, snapshot, "large", Now);
        Assert.Contains("78", desktop.Template);
        Assert.True(board.Placeholder);
        Assert.DoesNotContain("78", board.Data);
        string output = live.Recipe.Export() + JsonSerializer.Serialize(live, Recipe.Json) + desktop + board;
        Assert.DoesNotContain(SyntheticToken, output);
        Assert.DoesNotContain(Endpoint, output);
        Assert.DoesNotContain("hidden", output);
        Assert.DoesNotContain("opaque", live.Recipe.Export());
        Assert.True(Entry.New(Recipe.Parse(live.Recipe.Export())).IsDemo);
        await Feeds.Load(entry with { ProtectedAddress = "ordinary" }, Endpoint, default, client);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ReplacingASourceCannotReuseOrSilentlyDowngradeCredentials()
    {
        var old = Entry.New(Sensor) with { ProtectedAddress = "bearer:opaque" };
        static Task<string> Protect(string text) => Task.FromResult(text);
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(old, "", null, Protect));
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(old, Endpoint, "", Protect));
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(old, "", SyntheticToken, Protect));
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(old, Endpoint, "bad\r\ninput", Protect));
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(old, "http://example.invalid", SyntheticToken, Protect));
        await Assert.ThrowsAsync<InvalidDataException>(() => Feeds.ProtectJson(Entry.New(Recipe.Example("status")), Endpoint, SyntheticToken, Protect));
        Assert.Equal(Endpoint, await Feeds.ProtectJson(old, Endpoint, null, Protect));
        var protectedText = await Feeds.ProtectJson(old, Endpoint, SyntheticToken, Protect);
        var payload = protectedText[Feeds.BearerPrefix.Length..];
        using var client = new HttpClient(new Fixture(_ => throw new InvalidOperationException("Unexpected request")));
        foreach (var other in new[] { Sensor with { Id = "another" }, Sensor with { Field = "other" },
            Sensor with { Source = "Other" }, Recipe.Example("status") })
            Assert.NotNull((await Feeds.Load(old with { Recipe = other }, payload, default, client)).Error);
        Assert.NotNull((await Feeds.Load(old, Endpoint, default, client)).Error);
        var shelf = new Shelf { Widgets = { old } };
        shelf.Apply(Sensor with { Field = "other" });
        Assert.True(shelf.Find(Sensor.Id).IsDemo);
    }

    [Fact]
    public async Task AuthenticatedFailuresAndEchoesNeverExposeSecrets()
    {
        var entry = Entry.New(Sensor) with { ProtectedAddress = "bearer:opaque" };
        var text = await Feeds.ProtectJson(entry, Endpoint, SyntheticToken, Task.FromResult);
        foreach (var status in new[] { HttpStatusCode.Redirect, HttpStatusCode.Unauthorized, HttpStatusCode.OK })
        {
            using var client = new HttpClient(new Fixture(_ => new(status)
            {
                Headers = { Location = new Uri("https://elsewhere.invalid/") },
                Content = new StringContent(JsonSerializer.Serialize(new { state = "Bearer " + SyntheticToken }))
            }));
            var result = await Feeds.Load(entry, text[Feeds.BearerPrefix.Length..], default, client);
            Assert.NotNull(result.Error);
            Assert.DoesNotContain(SyntheticToken, result.ToString());
        }
    }

    private sealed class Fixture(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
