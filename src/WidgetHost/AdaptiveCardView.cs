using System.Text.Json;
using AdaptiveCards.ObjectModel.WinUI3;
using AdaptiveCards.Rendering.WinUI3;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WidgetHost;

internal sealed class AdaptiveCardView : IDisposable
{
    private readonly AdaptiveCardRenderer renderer = new();
    private readonly bool preview;
    private RenderedAdaptiveCard? rendered;
    private ElementTheme? theme;
    private string? json;

    public readonly Border Root = new();
    public event Action<string>? Execute;
    public event Action<string>? Error;

    public AdaptiveCardView(bool preview)
    {
        this.preview = preview;
        Root.ActualThemeChanged += ThemeChanged;
        renderer.OverrideStyles = new ResourceDictionary
        {
            ["Adaptive.Action.Positive"] = Application.Current.Resources["AccentButtonStyle"]
        };
    }

    private void ThemeChanged(FrameworkElement sender, object args)
    {
        if (json == null) return;
        try { Render(json); }
        catch (InvalidDataException error) { Error?.Invoke(error.Message); }
    }

    private void SetTheme()
    {
        theme = Root.ActualTheme;
        bool dark = theme == ElementTheme.Dark;
        var config = new
        {
            spacing = new { padding = 0, small = 4, @default = 8, medium = 12 },
            separator = new { lineThickness = 1, lineColor = dark ? "#454545" : "#DDDDDD" },
            fontTypes = new { @default = new { fontFamily = "Segoe UI Variable",
                fontSizes = new { small = 12, @default = 14, medium = 16, large = 20, extraLarge = 36 } } },
            containerStyles = new
            {
                @default = new
                {
                    backgroundColor = "#00000000",
                    foregroundColors = new
                    {
                        @default = new { @default = dark ? "#FFFFFF" : "#181818", subtle = dark ? "#C9C9C9" : "#555555" },
                        accent = new { @default = dark ? "#82CFFF" : "#005A9E", subtle = dark ? "#80BFE6" : "#155A88" }
                    }
                }
            },
            actions = new { actionAlignment = "Left", spacing = "Medium", buttonSpacing = 8 }
        };
        renderer.HostConfig = AdaptiveHostConfig.FromJsonString(JsonSerializer.Serialize(config)).HostConfig;
    }

    public void Render(string payload)
    {
        if (theme == Root.ActualTheme && json == payload) return;
        if (theme != Root.ActualTheme) SetTheme();
        var parsed = AdaptiveCard.FromJsonString(payload);
        if (parsed.AdaptiveCard == null || parsed.Errors.Count > 0)
            throw new InvalidDataException("The Windows Adaptive Cards SDK could not parse this card.");
        var next = renderer.RenderAdaptiveCard(parsed.AdaptiveCard);
        if (next?.FrameworkElement == null || next.Errors.Count > 0)
            throw new InvalidDataException("This card cannot be rendered by the Windows Adaptive Cards SDK.");
        if (rendered != null) rendered.Action -= OnAction;
        rendered = next;
        rendered.Action += OnAction;
        json = payload;
        if (preview && next.FrameworkElement is Control control) control.IsEnabled = false;
        next.FrameworkElement.IsHitTestVisible = !preview;
        Root.Child = next.FrameworkElement;
    }

    private async void OnAction(RenderedAdaptiveCard sender, AdaptiveActionEventArgs args)
    {
        if (preview || sender != rendered) return;
        if (args.Action is AdaptiveExecuteAction action) Execute?.Invoke(action.Verb);
        else if (args.Action is AdaptiveOpenUrlAction link && link.Url.Scheme == Uri.UriSchemeHttps)
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(link.Url)) Error?.Invoke("Windows could not open this link.");
        }
        else Error?.Invoke("Unsupported card action.");
    }

    public void Dispose()
    {
        Root.ActualThemeChanged -= ThemeChanged;
        if (rendered != null) rendered.Action -= OnAction;
        Root.Child = null;
        rendered = null;
    }
}
