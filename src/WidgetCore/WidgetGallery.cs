using System.Text.Json;

namespace WidgetCore;

public sealed record WidgetExample(string Key, string Title, string Category, string Keywords, JsonElement Design,
    string? Value = null, string? Detail = null, string? Credit = null)
{
    public Recipe Template { get; } = Recipe.FromExchange(Design.GetRawText(), Title);
}

public sealed record GalleryCard(Recipe Design, WidgetExample? Example, bool Saved, bool Shown, bool Private, bool Demo)
{
    public string Title => Saved ? Design.Title : Example?.Title ?? Design.Title;
    public string Category => Example?.Category ?? "Personal";
    public bool CanShowDirectly => Saved && !Shown;

    public bool Matches(string query, string? category, bool savedOnly) =>
        (!savedOnly || Saved) && (category == null || category == Category) &&
        $"{Title} {Design.Id} {Design.Source} {Design.Location?.Name} {Category} {Example?.Title} {Example?.Key} {Example?.Keywords}"
            .Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    public static GalleryCard[] Combine(IEnumerable<WidgetExample> examples, Shelf shelf)
    {
        var saved = shelf.Widgets.ToDictionary(entry => entry.Recipe.Id);
        var shown = shelf.Groups.SelectMany(group => group.Items).ToHashSet();
        var cards = new List<GalleryCard>();
        GalleryCard FromSaved(Entry entry, WidgetExample? example) =>
            new(entry.Recipe, example, true, shown.Contains(entry.Recipe.Id), entry.IsPrivate, entry.IsDemo);

        // An imported design can have a different name or observing site. A different
        // layout reusing the same ID must not hide the original template.
        foreach (var example in examples)
        {
            var template = example.Template;
            if (saved.TryGetValue(template.Id, out var entry) && template.Card is { } original && entry.Recipe.Card is { } current &&
                template.Plan?.GetType() == entry.Recipe.Plan?.GetType() &&
                (template with { Title = entry.Recipe.Title, Location = entry.Recipe.Location, Plan = entry.Recipe.Plan, Card = current }) == entry.Recipe &&
                JsonElement.DeepEquals(original, current))
            {
                cards.Add(FromSaved(entry, example));
                saved.Remove(template.Id);
            }
            else cards.Add(new(template, example, false, false, false, false));
        }
        cards.AddRange(saved.Values.Select(entry => FromSaved(entry, null)));
        return cards.OrderByDescending(card => CardTemplate.ShowsImage(Entry.New(card.Design), includeArtwork: true)).ToArray();
    }
}
