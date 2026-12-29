using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using WidgetCore;

namespace WidgetCore.Tests;

public class WidgetToolTests
{
    [Theory]
    [InlineData("export")]
    [InlineData("export-card")]
    public async Task CliExportRoundTripsAtTheImportLimit(string command)
    {
        var body = new JsonArray(Enumerable.Range(0, 124).Select(_ => (JsonNode)new JsonObject
            { ["type"] = "TextBlock", ["text"] = new string('x', 490) }).ToArray());
        var card = new JsonObject { ["type"] = "AdaptiveCard", ["version"] = "1.5", ["body"] = body };
        var recipe = new Recipe(2, "large", "Large card", "note", Card: JsonSerializer.SerializeToElement(card));
        var compact = new JsonSerializerOptions(Recipe.Json) { WriteIndented = false };
        string Input() => command == "export" ? JsonSerializer.Serialize(recipe, compact)
            : JsonSerializer.Serialize(recipe.Card!.Value, compact);
        body[0]!["text"] = new string('x', 490 + 65536 - Input().Length);
        recipe = recipe with { Card = JsonSerializer.SerializeToElement(card) };
        var input = Input();
        Assert.Equal(65536, input.Length);
        var saved = Recipe.Parse(input, command == "export-card" ? recipe.Id : null, recipe.Title);

        var result = await RunExport(saved, command);

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.InRange(result.Output.Length, 1, 65536);
        var imported = Recipe.Parse(result.Output);
        Assert.True(JsonElement.DeepEquals(saved.Card!.Value, imported.Card!.Value));
        if (command == "export") Assert.Equal(saved.Id, imported.Id);
    }

    [Theory]
    [InlineData("export")]
    [InlineData("export-card")]
    public async Task CliExportRejectsUnshareableEncodingWithoutWritingPartialOutput(string command)
    {
        var input = JsonSerializer.Serialize(new
        {
            type = "AdaptiveCard", version = "1.5",
            body = new[] { new { type = "TextBlock", text = new string('\u00e9', 11000) } }
        }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var saved = Recipe.Parse(input, "large", "Large card");

        var result = await RunExport(saved, command);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("too large to share", result.Error);
    }

    [Theory]
    [InlineData("note", false)]
    [InlineData("copilot", true)]
    public async Task OnlyACopilotWidgetKeepsAPlacedHeight(string kind, bool kept)
    {
        var result = await Run(Recipe.Example(kind), new { command = "place", height = 500 }, store =>
        {
            var group = Assert.Single(store.Read().Groups);
            Assert.Equal((500, kept), (group.Height, group.FixedHeight));
            Assert.Equal(kept, File.ReadAllText(store.FileName).Contains("fixedHeight"));
        });
        Assert.True(result.ExitCode == 0, result.Error);
    }

    private static Task<(int ExitCode, string Output, string Error)> RunExport(Recipe recipe, string command) => Run(recipe, new { command });

    private static async Task<(int ExitCode, string Output, string Error)> Run(Recipe recipe, object request, Action<Store>? check = null)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new Store(directory.FullName);
            store.Change(s => s.Import(recipe));
            var input = JsonSerializer.SerializeToNode(request)!;
            (input["home"], input["id"]) = (directory.FullName, recipe.Id);
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "WidgetTool.dll"));
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start WidgetTool.");
            try
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                await process.StandardInput.WriteAsync(input.ToJsonString());
                process.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await process.WaitForExitAsync(timeout.Token);
                check?.Invoke(store);
                return (process.ExitCode, await output, await error);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
            }
        }
        finally { directory.Delete(recursive: true); }
    }
}
