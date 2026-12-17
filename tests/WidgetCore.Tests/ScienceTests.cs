using System.Globalization;
using System.Net;
using System.Text.Json;
using WidgetCore;

namespace WidgetCore.Tests;

public class ScienceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 8, 20, 0, TimeSpan.Zero);
    private static readonly ScienceLocation Sydney = new("Sydney", -33.86, 151.22, "Australia/Sydney");

    [Fact]
    public void FeaturedExamplesOpenAsOfflineDesignsAndDoNotRequireSetup()
    {
        var featured = ScienceTopic.All.Where(t => t.Featured).ToArray();
        Assert.NotEmpty(featured);
        foreach (var topic in featured)
        {
            var imported = Recipe.FromExchange(topic.Create().Export(), topic.Title, out var offer);
            var entry = Entry.New(imported);
            Assert.Null(offer);
            Assert.False(entry.IsDemo);
            Assert.True(CardTemplate.ShowsImage(entry));
        }
    }

    [Fact]
    public async Task EveryTopicImportsOfflineAndAnswersAtSmallWithoutAnImage()
    {
        using var client = new HttpClient(new Fixture(_ => throw new Xunit.Sdk.XunitException("Unexpected request")));
        var science = new ScienceData(client);
        var ids = new HashSet<string>();
        foreach (var topic in ScienceTopic.All)
        {
            var recipe = Recipe.FromExchange(topic.Create().Export(), "Ignored");
            Assert.True(ids.Add(recipe.Id));
            var entry = Entry.New(recipe);
            Assert.Equal(topic.Provider != null, entry.IsDemo);
            var result = await science.Read(entry, Now, default);
            Assert.False(string.IsNullOrWhiteSpace(result.Value));
            Assert.False(string.IsNullOrWhiteSpace(result.Detail));
            var snapshot = new Snapshot(result.Value, Now, Image: [1, 2, 3], Detail: result.Detail, Footer: "Example");
            var small = Cards.Render(entry, snapshot, "small", Now);
            Assert.DoesNotContain("${image}", small.Template);
            using var data = JsonDocument.Parse(small.Data);
            Assert.Equal(result.Value, data.RootElement.GetProperty("value").GetString());
            Assert.Equal(result.Detail, data.RootElement.GetProperty("detail").GetString());
            Assert.Equal(entry.IsDemo, data.RootElement.GetProperty("header").GetString()!.StartsWith("Sample · "));
            var large = Cards.Render(entry, snapshot, "large", Now, desktop: true);
            Assert.Contains("data:image/png;base64,AQID", large.Template);
            Assert.DoesNotContain("${", large.Template);
        }
    }

    [Fact]
    public void LocationAndTopicRoundTripButNeverAuthorizeAProvider()
    {
        var recipe = ScienceTopic.Find("currents").Create() with { Location = Sydney };
        var entry = Entry.New(recipe) with { ScienceOnline = true };
        var exported = entry.Recipe.Export();
        var copy = Entry.New(Recipe.Parse(exported));
        Assert.Equal(Sydney, copy.Recipe.Site);
        Assert.True(copy.IsDemo);
        Assert.Throws<JsonException>(() => Recipe.Parse(exported.Insert(1, "\"scienceOnline\":true,")));
        var shelf = new Shelf { Widgets = { entry } };
        shelf.Apply(recipe with { Title = "Current direction" });
        Assert.True(shelf.Find(recipe.Id).ScienceOnline);
        shelf.Apply(recipe with { Location = ScienceLocation.Redmond });
        Assert.True(shelf.Find(recipe.Id).IsDemo);
        shelf.Replace(entry);
        shelf.Apply(recipe with { Topic = "rainfall" });
        Assert.True(shelf.Find(recipe.Id).IsDemo);
    }

    [Fact]
    public void RejectsUnknownTopicsPartialCoordinatesAndUnsupportedSources()
    {
        var r = Recipe.Example("science");
        Assert.Throws<InvalidDataException>(() => (r with { Topic = "other" }).Validate());
        Assert.Throws<InvalidDataException>(() => (r with { Source = "Override" }).Validate());
        Assert.Throws<InvalidDataException>(() => (r with { Card = Recipe.Example("note").Card }).Validate());
        Assert.Throws<InvalidDataException>(() => (Recipe.Example("note") with { Topic = "moon" }).Validate());
        foreach (var location in new[] { Sydney with { Latitude = 91 }, Sydney with { Longitude = double.NaN },
            Sydney with { TimeZone = "Not/APlace" }, Sydney with { Station = "9447130" }, Sydney with { Name = "${value}" } })
            Assert.Throws<InvalidDataException>(() => (r with { Location = location }).Validate());
        Assert.Throws<InvalidDataException>(() => (r with { Topic = "tides", Location = Sydney with { Station = "123&abc" } }).Validate());
        Assert.Throws<JsonException>(() => Recipe.Parse(r.Export().Insert(1,
            """ "location":{"name":"London","latitude":51,"timeZone":"Europe/London"}, """)));
    }

    [Theory]
    [InlineData("2024-04-08T18:21:00Z", "New moon", 0)]
    [InlineData("2026-12-17T05:42:00Z", "First quarter", 0.5)]
    [InlineData("2026-12-24T01:28:00Z", "Full moon", 1)]
    [InlineData("2026-12-30T18:59:00Z", "Last quarter", 0.5)]
    public void LunarDiskMatchesNavalObservatoryPhaseTimes(string instant, string name, double fraction)
    {
        var utc = DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);
        var reading = Ephemeris.Calculate("moon", ScienceLocation.Redmond, utc);
        Assert.StartsWith(name, reading.Value);
        var moon = Assert.IsType<SciencePlot.Moon>(reading.Plot);
        Assert.InRange(Math.Abs(moon.Fraction - fraction), 0, 0.004);
        Assert.Equal(moon, Ephemeris.Calculate("moon", Sydney, utc.ToOffset(TimeSpan.FromHours(11))).Plot);
    }

    [Fact]
    public void TheSameFullMoonFallsOnDifferentLocalDates()
    {
        var west = Ephemeris.Calculate("moon", ScienceLocation.Redmond, Now);
        var east = Ephemeris.Calculate("moon", Sydney, Now);
        Assert.Contains("17:28", west.Detail);
        Assert.Contains("12:28", east.Detail);
        Assert.Equal(west.Plot, east.Plot);
        Assert.NotEqual(Ephemeris.Calculate("sky", ScienceLocation.Redmond, Now).Value, Ephemeris.Calculate("sky", Sydney, Now).Value);
    }

    [Fact]
    public void SolarArcsRespectMidnightSunAndDaylightSavingTransitions()
    {
        var tromso = new ScienceLocation("Tromso", 69.65, 18.96, "Europe/Oslo");
        var summer = Ephemeris.Calculate("sun-path", tromso, new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero));
        Assert.All(Assert.IsType<SciencePlot.Curve>(summer.Plot).Values, altitude => Assert.True(altitude > 0));
        Assert.Contains("Rise none", summer.Detail);
        var spring = new DateTimeOffset(2026, 3, 8, 19, 0, 0, TimeSpan.Zero);
        var noon = Ephemeris.Calculate("sun-path", ScienceLocation.Redmond, spring);
        Assert.Equal(11d / 23, Assert.IsType<SciencePlot.Curve>(noon.Plot).Marker, 6);
        var london = Ephemeris.Calculate("sun-path", new("London", 51.5074, -0.1278, "Europe/London"), Now);
        Assert.Matches("Rise 08:0[0-2] · Set 15:5[1-3]", london.Detail);
    }

    [Fact]
    public void SeasonalAndShowerSearchesRollOverIntoTheNextYear()
    {
        var end = new DateTimeOffset(2026, 12, 31, 23, 59, 0, TimeSpan.Zero);
        var showers = Ephemeris.Calculate("meteors", Sydney, end);
        Assert.Contains("Quadrantids", showers.Value);
        var events = Assert.IsType<SciencePlot.Events>(Ephemeris.Calculate("calendar", Sydney, end).Plot);
        Assert.Contains(events.Items, e => e.Name == "Equinox");
        Assert.Contains(events.Items, e => e.Name.Contains("solar eclipse"));
        Assert.Contains(events.Items, e => e.Name.Contains("lunar eclipse"));
    }

    [Fact]
    public async Task StationAndGlobalTidesDoNotSendTheWrongLocationOrReuseConsent()
    {
        var at = Now.AddMinutes(-20);
        var times = Enumerable.Range(0, 50).Select(i => at.AddHours(i)).ToArray();
        double[] heights = times.Select((_, i) => Math.Sin(i * Math.PI / 6)).ToArray();
        int calls = 0;
        using var client = new HttpClient(new Fixture(request =>
        {
            calls++;
            var uri = request.RequestUri!;
            Assert.Null(request.Headers.Authorization);
            if (uri.Host == "marine-api.open-meteo.com")
            {
                Assert.Contains("latitude=-33.8600&longitude=151.2200", uri.Query);
                Assert.DoesNotContain("station", uri.Query);
                return new { hourly = new { time = times.Select(t => t.ToUnixTimeSeconds()), sea_level_height_msl = heights } };
            }
            Assert.Equal("api.tidesandcurrents.noaa.gov", uri.Host);
            Assert.Contains("station=9447130", uri.Query);
            Assert.DoesNotContain("latitude", uri.Query);
            if (uri.Query.Contains("product=water_level"))
                return new { metadata = new { id = "9447130" }, data = new[] { new { t = at, v = "1.5" } } };
            return new { predictions = times.Select((t, i) => new { t, v = heights[i] }) };
        }));
        var service = new ScienceData(client);
        var entry = Entry.New(ScienceTopic.Find("tides").Create()) with { ScienceOnline = true };
        var station = await service.Read(entry, Now, default);
        Assert.Contains("observed MLLW", station.Value);
        Assert.Contains("03:00", station.Detail);
        Assert.Contains("09:00", station.Detail);
        await service.Read(entry, Now.AddMinutes(1), default);
        Assert.Equal(2, calls);
        var global = await service.Read(entry with { Recipe = entry.Recipe with { Location = Sydney } }, Now, default);
        Assert.Contains("modeled MSL", global.Value);
        Assert.Contains("22:00", global.Detail);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task MissingMarineDataAndExpiredObservationsAreErrorsNotSamples()
    {
        using var client = new HttpClient(new Fixture(_ => new
        {
            hourly = new { time = new[] { Now.ToUnixTimeSeconds() }, ocean_current_direction = new double?[] { null } }
        }));
        var entry = Entry.New(ScienceTopic.Find("currents").Create()) with { ScienceOnline = true };
        var service = new ScienceData(client);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now, default));
        Assert.Contains("offshore", error.Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now.AddDays(1), default));
    }

    [Fact]
    public async Task NearestEarthquakeUsesLongitudeLatitudeOrderAndNoLocationLeavesTheDevice()
    {
        using var client = new HttpClient(new Fixture(request =>
        {
            Assert.Equal("https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson", request.RequestUri!.AbsoluteUri);
            return new
            {
                metadata = new { generated = Now.ToUnixTimeMilliseconds(), count = 4 },
                features = new[]
                {
                    Event("earthquake", 30, 20, 6),
                    Event("earthquake", 151.22, -33.86, 3),
                    Event("earthquake", 120, 12, 2.46),
                    Event("explosion", 10, 15, 4)
                }
            };
        }));
        var r = ScienceTopic.Find("earthquakes").Create() with { Location = Sydney };
        var reading = await new ScienceData(client).Read(Entry.New(r) with { ScienceOnline = true }, Now, default);
        Assert.Contains("0 km away", reading.Detail);
        Assert.Equal(2, Assert.IsType<SciencePlot.World>(reading.Plot).Quakes!.Length);

        static object Event(string type, double longitude, double latitude, double mag) => new
        {
            geometry = new { coordinates = new[] { longitude, latitude, 2d } },
            properties = new { type, mag, time = Now.AddMinutes(-2).ToUnixTimeMilliseconds() }
        };
    }

    [Fact]
    public async Task BadEarthquakeCatalogsAreNotCachedAsSuccessfulResponses()
    {
        int requests = 0;
        using var client = new HttpClient(new Fixture(_ =>
        {
            requests++;
            return new
            {
                metadata = new { generated = Now.ToUnixTimeMilliseconds(), count = requests == 1 ? 2 : 1 },
                features = new[] { new
                {
                    geometry = new { coordinates = new[] { -122.0, 47, 14 } },
                    properties = new { type = "earthquake", mag = 4, time = requests == 2 ? 0 : Now.ToUnixTimeMilliseconds() }
                } }
            };
        }));
        var service = new ScienceData(client);
        var entry = Entry.New(ScienceTopic.Find("earthquakes").Create()) with { ScienceOnline = true };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now, default));
        var fresh = await service.Read(entry, Now, default);
        Assert.StartsWith("1 M2.5+", fresh.Value);
        Assert.Equal(3, requests);
    }

    [Fact]
    public async Task RainfallValidatesRecentDaysFirstAndReusesOnlyCompleteNormalsForThatLocation()
    {
        int forecasts = 0, archives = 0;
        static object Series(DateOnly first, int count) => new
        {
            daily = new
            {
                time = Enumerable.Range(0, count).Select(first.AddDays),
                rain_sum = Enumerable.Repeat(1d, count)
            }
        };
        using var client = new HttpClient(new Fixture(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "archive-api.open-meteo.com")
            {
                var start = new DateOnly(1991, 1, 1);
                return Series(start, ++archives == 1 ? 1 : new DateOnly(2021, 1, 1).DayNumber - start.DayNumber);
            }
            var first = DateOnly.ParseExact(uri.Query.Split("start_date=")[1][..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            return Series(first, ++forecasts is 1 or 4 ? 29 : 30);
        }));
        var service = new ScienceData(client);
        var entry = Entry.New(ScienceTopic.Find("rainfall").Create()) with { ScienceOnline = true };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now, default));
        Assert.Equal(0, archives);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now, default));
        var reading = await service.Read(entry, Now, default);
        Assert.Equal(30d, Assert.IsType<SciencePlot.Curve>(reading.Plot).Reference![^1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Read(entry, Now.AddDays(1), default));
        await service.Read(entry, Now.AddDays(1), default);
        Assert.Equal(2, archives);
        await service.Read(entry with { Recipe = entry.Recipe with { Location = Sydney } }, Now, default);
        Assert.Equal(3, archives);
    }

    [Fact]
    public async Task SmallOrTextOnlySolarCardsDoNotFetchAnImage()
    {
        using var client = new HttpClient(new Fixture(req => req.RequestUri!.Segments.Last() switch
        {
            "solar_regions.json" => new[] { new { observed_date = Now, number_spots = 4 } },
            "noaa-planetary-k-index.json" => new[] { new { time_tag = Now, Kp = 2 } },
            "xray-flares-latest.json" => new[] { new { max_time = Now, max_class = "C1.3" } },
            _ => throw new Xunit.Sdk.XunitException("Unexpected image request")
        }));
        var recipe = ScienceTopic.Find("solar").Create();
        var entry = Entry.New(recipe) with { ScienceOnline = true };
        var service = new ScienceData(client);
        Assert.True(CardTemplate.ShowsImage(entry));
        var small = await service.Read(entry, Now, default, includeImage: false);
        Assert.Contains("4 spots", small.Value);
        var hidden = JsonSerializer.SerializeToElement(new
        {
            type = "AdaptiveCard", body = new[] { new { type = "Container", isVisible = false,
                items = new[] { new { type = "Image", url = "${image}" } } } }
        });
        Assert.False(CardTemplate.ShowsImage(entry with { Recipe = recipe with { Card = hidden } }));
    }

    [Fact]
    public void StationPassesRejectExpiredOrUnrelatedElements()
    {
        const string tle = """
            1 25544U 98067A   26350.86939867  .00005630  00000+0  10689-3 0  9992
            2 25544  51.6312 115.9453 0007056 136.8403 223.3140 15.49902583600075
            """;
        var reading = IssPass.Find(tle, ScienceLocation.Redmond, Now, default);
        Assert.NotEmpty(Assert.IsType<SciencePlot.Pass>(reading.Plot).Track);
        Assert.Throws<InvalidDataException>(() => IssPass.Find(tle, Sydney, Now.AddDays(10), default));
        Assert.Throws<InvalidDataException>(() => IssPass.Find(tle.Replace("25544", "25545"), Sydney, Now, default));
        Assert.Throws<InvalidDataException>(() => IssPass.Find(tle.Replace("115.9453", "125.9453"), Sydney, Now, default));
    }

    private sealed class Fixture(Func<HttpRequestMessage, object> data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data(request))) });
    }
}
