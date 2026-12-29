using System.Text.Json;
using WidgetCore;

try
{
    var request = JsonSerializer.Deserialize<Request>(Console.In.ReadToEnd(), Recipe.Json)
        ?? throw new InvalidDataException("Expected a command from Widget.ps1.");
    var store = new Store(request.Home);
    Recipe? recipe = request.Path == null ? null : Recipe.Parse(File.ReadAllText(request.Path),
        request.Command == "import" ? request.Id : null, request.Title, allowPreview: request.Command == "test");
    if (request.Command == "test")
    {
        if (recipe == null) throw new InvalidDataException("Supply -Path.");
        Console.WriteLine($"Valid: {recipe.Title} ({recipe.Id}) · {recipe.Kind} · {recipe.Source ?? "local"}");
        return 0;
    }
    if (request.Command is "list" or "export" or "export-card")
    {
        var shelf = store.Read();
        if (request.Command != "list")
        {
            var saved = shelf.Find(request.Id).Recipe;
            Console.Write(request.Command == "export-card" ? saved.ExportCard() : saved.Export());
            return 0;
        }
        foreach (var entry in shelf.Widgets)
        {
            var r = entry.Recipe;
            var group = shelf.Groups.Find(g => g.Items.Contains(r.Id));
            string where = group == null ? "library" :
                $"{group.Mode} display {group.Monitor} [{string.Join(", ", group.Items)}]{(group.Locked ? " locked" : "")}";
            Console.WriteLine($"{r.Id,-20} {r.Title} · {(entry.IsDemo ? "sample" : r.Kind)} · {where}");
        }
        return 0;
    }
    store.Change(s =>
    {
        var id = request.Id;
        switch (request.Command)
        {
            case "import":
            case "apply":
                if (recipe == null) throw new InvalidDataException("Supply -Path.");
                if (request.Command == "import") s.Import(recipe);
                else s.Apply(recipe);
                id = recipe.Id;
                if (!request.LibraryOnly) s.Show(id);
                break;
            case "duplicate":
                if (s.Widgets.Any(w => w.Recipe.Id == request.Target))
                    throw new InvalidOperationException("Target ID already exists.");
                var copy = s.Find(id).Recipe;
                s.Apply(copy with { Id = request.Target, Title = request.Title ?? copy.Title + " copy" });
                id = request.Target;
                if (!request.LibraryOnly) s.Show(id);
                break;
            case "place":
                var group = s.Show(id);
                if (group.Locked) throw new InvalidOperationException("Unlock the group before moving it.");
                if (request.Monitor is < 1 || request.X is < 0 or > 100000 || request.Y is < 0 or > 100000 ||
                    request.Width is < 260 or > 10000 || request.Height is < 160 or > 10000)
                    throw new InvalidDataException("Use positive display numbers, nonnegative offsets and at least 260 x 160 DIPs.");
                group.Monitor = request.Monitor ?? group.Monitor;
                group.X = request.Right ? null : request.X ?? group.X;
                group.Y = request.Y ?? group.Y;
                group.Width = request.Width ?? group.Width;
                group.Height = request.Height ?? group.Height;
                if (request.Height != null && group.Items.Count == 1 && s.Find(id).Recipe.Kind == "copilot") group.FixedHeight = true;
                break;
            default:
                s.Arrange(id, request.Command, request.Target);
                break;
        }
    });
    Console.WriteLine($"Saved: {request.Command} {recipe?.Id ?? request.Id}");
    return 0;
}
catch (Exception error) when (error is InvalidDataException or JsonException or IOException or
    InvalidOperationException or UnauthorizedAccessException or TimeoutException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

record Request(string Command, string Home, string Id, string Target, string? Path, string? Title, bool LibraryOnly,
    int? Monitor, int? X, int? Y, int? Width, int? Height, bool Right);
