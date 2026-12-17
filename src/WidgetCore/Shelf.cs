using System.Text.Json;

namespace WidgetCore;

public sealed class Group
{
    public Guid Key { get; init; } = Guid.NewGuid();
    public List<string> Items { get; init; } = [];
    public string Mode { get; set; } = "normal";
    public bool Locked { get; set; }
    public int Monitor { get; set; } = 1;
    public int? X { get; set; }
    public int? Y { get; set; }
    public int Width { get; set; } = 380;
    public int Height { get; set; } = 400;
    public Dictionary<string, int>? CustomHeights { get; set; }
}

public sealed class Shelf
{
    public List<Entry> Widgets { get; init; } = [];
    public List<Group> Groups { get; init; } = [];

    public Entry Find(string id) => Widgets.FirstOrDefault(w => w.Recipe.Id == id)
        ?? throw new InvalidOperationException($"No saved widget with ID '{id}'.");

    public void Import(Recipe recipe)
    {
        if (Widgets.Any(w => w.Recipe.Id == recipe.Id))
            throw new InvalidOperationException("Widget ID already exists. Choose another ID or edit the saved widget.");
        Apply(recipe);
    }

    public void Apply(Recipe recipe)
    {
        recipe = recipe.Current();
        int index = Widgets.FindIndex(w => w.Recipe.Id == recipe.Id);
        if (index < 0)
        {
            Widgets.Add(Entry.New(recipe));
            return;
        }

        var old = Widgets[index];
        if (old.Recipe.Kind != recipe.Kind)
            throw new InvalidDataException("Use a new ID to change the widget kind.");
        // A new binding must not inherit a previous permission or board disclosure.
        Widgets[index] = old.Recipe.Source != recipe.Source || old.Recipe.Field != recipe.Field ||
            old.Recipe.Topic != recipe.Topic || old.Recipe.Location != recipe.Location ||
            recipe.Kind == "json" && old.Recipe.Plan != recipe.Plan
            ? Entry.New(recipe) : old with { Recipe = recipe, Timer = old.Recipe.Seconds == recipe.Seconds
                ? old.Timer : new Countdown(recipe.Seconds) };
    }

    public void Replace(Entry entry)
    {
        int index = Widgets.FindIndex(w => w.Recipe.Id == entry.Recipe.Id);
        if (index < 0) throw new InvalidOperationException("This widget no longer exists.");
        Widgets[index] = entry;
    }

    public void TimerAction(string id, string verb)
    {
        var entry = Find(id);
        if (entry.Recipe.Kind != "timer" || !CardTemplate.HasAction(entry.Recipe, verb))
            throw new InvalidOperationException("Controls not enabled.");
        Replace(entry with { Timer = entry.Timer.Act(verb, entry.Recipe.Seconds, DateTimeOffset.UtcNow) });
    }

    private static int DefaultHeight(Recipe recipe) => recipe.Kind switch
    {
        "glucose" => 420, "map" when recipe.SampleImage != null => 500,
        "map" => 360, "note" => 320, "rss" => 380, "science" => 390, "system" => 296,
        _ when recipe.Chart != null || recipe.Card?.GetProperty("body").EnumerateArray()
            .Any(node => node.GetProperty("type").ValueEquals("Image")) == true => 360,
        _ => 224
    };

    public Group Show(string id)
    {
        var recipe = Find(id).Recipe;
        var current = Groups.Find(g => g.Items.Contains(id));
        if (current != null) return current;
        var group = new Group { Items = [id], Y = 20 + Groups.Count * 72, Height = DefaultHeight(recipe) };
        Groups.Add(group);
        return group;
    }

    private void RememberHeight(Group group, string id, int height)
    {
        if (height != DefaultHeight(Find(id).Recipe))
            (group.CustomHeights ??= [])[id] = height;
    }

    private int MemberHeight(Group group, string id) =>
        group.CustomHeights?.TryGetValue(id, out var height) == true ? height : DefaultHeight(Find(id).Recipe);

    public void Hide(string id)
    {
        var group = Groups.Find(g => g.Items.Contains(id));
        if (group != null) RemoveFromGroup(group, id);
    }

    private int RemoveFromGroup(Group group, string id)
    {
        int height = group.Items.Count == 1 ? group.Height : MemberHeight(group, id);
        group.Items.Remove(id);
        group.CustomHeights?.Remove(id);
        if (group.Items.Count == 0) Groups.Remove(group);
        else
        {
            // The combined window may have been capped, so subtracting the removed height loses space.
            int remaining = group.Items.Sum(item => MemberHeight(group, item));
            group.Height = group.Items.Count == 1 ? remaining : Math.Min(1200, remaining);
            if (group.Items.Count == 1 || group.CustomHeights?.Count == 0) group.CustomHeights = null;
        }
        return height;
    }

    public void Arrange(string id, string action, string? target = null)
    {
        var group = Show(id);
        switch (action)
        {
            case "show": break;
            case "hide": Hide(id); break;
            case "normal": case "top": case "behind": group.Mode = action; break;
            case "lock": case "unlock": group.Locked = action == "lock"; break;
            case "detach":
                if (group.Items.Count > 1)
                {
                    int height = RemoveFromGroup(group, id);
                    Show(id).Height = height;
                }
                break;
            case "up": case "down":
                int i = group.Items.IndexOf(id);
                int j = Math.Clamp(i + (action == "up" ? -1 : 1), 0, group.Items.Count - 1);
                (group.Items[i], group.Items[j]) = (group.Items[j], group.Items[i]);
                break;
            case "group":
                var other = Show(target ?? throw new InvalidOperationException("Choose a target widget."));
                if (other == group) break;
                int movedHeight = RemoveFromGroup(group, id);
                if (other.Items.Count == 1) RememberHeight(other, other.Items[0], other.Height);
                RememberHeight(other, id, movedHeight);
                other.Items.Add(id);
                other.Height = Math.Min(1200, other.Height + movedHeight);
                break;
            default: throw new InvalidOperationException("Unknown arrangement action.");
        }
    }
}

public sealed class Store(string directory)
{
    public string FileName { get; } = Path.Combine(directory, "shelf.json");

    public Shelf Read()
    {
        if (!File.Exists(FileName)) return new();
        using var stream = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var shelf = JsonSerializer.Deserialize<Shelf>(stream, Recipe.Json) ?? throw new InvalidDataException("Empty widget library.");
        for (int i = 0; i < shelf.Widgets.Count; i++)
        {
            var entry = shelf.Widgets[i];
            shelf.Widgets[i] = entry with { Recipe = entry.Recipe.Current() };
        }
        return shelf;
    }

    public Shelf Change(Action<Shelf> change)
    {
        Directory.CreateDirectory(directory);
        using var gate = new Mutex(false, @"Local\WindowsWidgetsWithAI.Shelf");
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(5))) throw new TimeoutException("Widget Canvas is busy.");
        }
        catch (AbandonedMutexException) { /* Only the atomically published file is read. */ }
        try
        {
            var shelf = Read();
            change(shelf);
            var temp = FileName + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(shelf, Recipe.Json));
            File.Move(temp, FileName, true);
            return shelf;
        }
        finally { gate.ReleaseMutex(); }
    }
}
