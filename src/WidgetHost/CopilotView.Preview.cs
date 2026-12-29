using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

public sealed partial class CopilotView
{
    private bool preview;

    internal static CopilotView Preview(string title, bool small)
    {
        var view = new CopilotView(title, new Button(), live: false, floating: false, new() { ["storefront"] = "Blue", ["payments-api"] = "Green" }, null, null, null, false)
        {
            IsEnabled = false, IsHitTestVisible = false, preview = true, Width = small ? 330 : 420
        };
        view.SetTitle(title);
        // The constructor already drew the rows with motion.
        if (small) view.report = CopilotReport.Sample(DateTimeOffset.UtcNow).Only(new(["storefront"]), DateTimeOffset.UtcNow);
        view.Rows.Children.Clear();
        view.lines.Clear();
        view.shown = null;
        view.Show(DateTimeOffset.UtcNow);
        if (small)
        {
            view.Header.Visibility = Visibility.Collapsed;
            view.Body.Padding = new Thickness(0);
            view.FilterBar.Visibility = view.Elsewhere.Visibility = Visibility.Collapsed;
            return view;
        }
        view.Surface.Style = (Style)view.Resources["Surface"];
        return view;
    }
}
