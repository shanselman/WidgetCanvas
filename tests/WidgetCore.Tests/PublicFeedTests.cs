using System.Text.Json;
using System.Text.Json.Nodes;
using WidgetCore;

namespace WidgetCore.Tests;

public class PublicFeedTests
{
    private const string Status = "https://www.githubstatus.com/api/v2/status.json";
    private const string Envelope = "ZGF0YQ==";

    [Fact]
    public void WindowsOnlySatelliteOffersOneExactMapFeedWithoutConnecting()
    {
        const string address = "https://mausam.imd.gov.in/Satellite/3Dasiasec_ir1.jpg";
        var map = Recipe.Example("map");
        var file = PublicFeed.Match(map, address)!.Export();
        var recipe = Recipe.FromExchange(file, "Satellite", out var offer);
        Assert.Equal(address, offer!.Address.AbsoluteUri);
        Assert.True(Entry.New(recipe).IsDemo);
        Assert.DoesNotContain("publicFeed", recipe.Export());
        Assert.Null(PublicFeed.Match(map, address + "?other=1"));
        Assert.Null(PublicFeed.Match(Recipe.Example("json"), address));
    }

    [Theory]
    [InlineData(Status)]
    [InlineData("https://api.open-meteo.com/v1/forecast?latitude=45.52&longitude=-122.68&current=temperature_2m&temperature_unit=fahrenheit")]
    public async Task OptInRoundTripsOnlyTheOfferAndNeverStoresIt(string address)
    {
        var live = Entry.New(Recipe.Example("json")) with { ProtectedAddress = Envelope };
        var offer = await PublicFeed.ForExport(live, _ => Task.FromResult(address));
        Assert.NotNull(offer);
        var plain = live.Recipe.Export();
        Assert.DoesNotContain("publicFeed", plain);
        var file = offer.Export();
        Assert.DoesNotContain(Envelope, file);
        Assert.Equal(address, JsonNode.Parse(file)!["publicFeed"]!.GetValue<string>());

        var recipe = Recipe.FromExchange($"```json\n{file}\n```", "Ignored", out var preview);
        Assert.Equal(address, preview!.Address.AbsoluteUri);
        Assert.True(Entry.New(recipe).IsDemo);
        Assert.Equal(plain, recipe.Export());
        var shelf = new Shelf();
        shelf.Apply(Recipe.Parse(file)); // Same path as scripted Apply.
        shelf.Import(recipe with { Id = "duplicate" });
        Assert.All(shelf.Widgets, entry => Assert.True(entry.IsDemo));
        Assert.DoesNotContain("publicFeed", JsonSerializer.Serialize(shelf, Recipe.Json));
    }

    [Theory]
    [InlineData("glucose", Envelope)]
    [InlineData("json", "bearer:" + Envelope)]
    [InlineData("json", "unknown:" + Envelope)]
    [InlineData("json", null)]
    public async Task PrivateAndNonAddressConnectionsAreNotOpened(string kind, string? connection)
    {
        var entry = Entry.New(Recipe.Example(kind)) with { ProtectedAddress = connection };
        Assert.Null(await PublicFeed.ForExport(entry, _ => throw new InvalidOperationException("Unexpected decryption.")));
    }

    [Theory]
    [InlineData(Status + "?token=private")]
    [InlineData(Status + "?X-Amz-Signature=private")]
    [InlineData(Status + "#fragment")]
    [InlineData("https://user:password@www.githubstatus.com/api/v2/status.json")]
    [InlineData("https://www.githubstatus.com/private/token")]
    [InlineData("https://www.githubstatus.com.evil.example/api/v2/status.json")]
    [InlineData("https://www.githubstatus.com:444/api/v2/status.json")]
    [InlineData("https://localhost/feed")]
    [InlineData("https://192.168.1.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://example.org/public.json")]
    [InlineData("https://feeds.npr.org/1001/rss.xml")]
    public async Task BothDirectionsRequireAnExactKindAndAddress(string address)
    {
        var entry = Entry.New(Recipe.Example("json")) with { ProtectedAddress = Envelope };
        Assert.Null(await PublicFeed.ForExport(entry, _ => Task.FromResult(address)));
        var file = JsonSerializer.SerializeToNode(entry.Recipe, Recipe.Json)!;
        file["publicFeed"] = address;
        var error = Assert.Throws<InvalidDataException>(() => Recipe.Parse(file.ToJsonString()));
        Assert.DoesNotContain(address, error.Message);
    }

    [Fact]
    public void OffersCannotRelaxFileOrShelfValidation()
    {
        var glucose = JsonSerializer.SerializeToNode(Recipe.Example("glucose"), Recipe.Json)!;
        glucose["publicFeed"] = Status;
        Assert.Throws<InvalidDataException>(() => Recipe.FromExchange(glucose.ToJsonString(), "Ignored"));
        var file = JsonSerializer.SerializeToNode(Recipe.Example("json"), Recipe.Json)!;
        file["publicFeed"] = null;
        Assert.Throws<InvalidDataException>(() => Recipe.Parse(file.ToJsonString()));
        file["publicFeed"] = Status;
        var text = file.ToJsonString();
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Recipe>(text, Recipe.Json));
        Assert.ThrowsAny<JsonException>(() => Recipe.Parse("{\"publicFeed\":null," + text[1..]));
        file["protectedAddress"] = Envelope;
        Assert.Throws<JsonException>(() => Recipe.Parse(file.ToJsonString()));
    }
}
