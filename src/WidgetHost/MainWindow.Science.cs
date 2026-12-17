using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

public sealed partial class MainWindow
{
    private async Task ConfigureScience(Entry existing)
    {
        var topic = ScienceTopic.Find(existing.Recipe.Topic);
        var site = existing.Recipe.Site;
        var name = new TextBox { Header = "Location name", MaxLength = 40, Text = site.Name };
        var latitude = new NumberBox { Header = "Latitude", SmallChange = 0.01, Value = site.Latitude };
        var longitude = new NumberBox { Header = "Longitude", SmallChange = 0.01, Value = site.Longitude };
        var coordinates = new Grid { ColumnSpacing = 12 };
        coordinates.ColumnDefinitions.Add(new());
        coordinates.ColumnDefinitions.Add(new());
        Grid.SetColumn(longitude, 1);
        coordinates.Children.Add(latitude);
        coordinates.Children.Add(longitude);
        var zone = new TextBox { Header = "IANA time zone", PlaceholderText = "America/Los_Angeles", MaxLength = 80, Text = site.TimeZone };
        var station = new TextBox { Header = "NOAA station overrides coordinates. Clear for offshore model.", MaxLength = 7, Text = site.Station ?? "" };
        var connect = new CheckBox { IsChecked = existing.ScienceOnline };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var panel = new StackPanel { Spacing = 10, MinWidth = 300 };
        panel.Children.Add(Ui.Label(topic.Description));
        panel.Children.Add(name);
        panel.Children.Add(coordinates);
        panel.Children.Add(zone);
        if (topic.Topic == "tides") panel.Children.Add(station);
        panel.Children.Add(Ui.Label("Use a public location. The name, coordinates, time zone and station travel with an exported widget.", "Caption"));
        panel.Children.Add(Ui.Label(topic.Disclosure ?? "Calculated on this device. No location is sent.", "Caption"));
        if (topic.Provider != null)
        {
            AutomationProperties.SetAutomationId(connect, "ScienceOnline");
            void UpdateProvider()
            {
                string provider = topic.Topic != "tides" ? topic.Provider :
                    string.IsNullOrWhiteSpace(station.Text) ? "Open-Meteo (coordinates)" : "NOAA CO-OPS (station ID)";
                string label = $"Use {provider} instead of sample data";
                connect.Content = Ui.Label(label);
                AutomationProperties.SetName(connect, label);
            }
            UpdateProvider();
            panel.Children.Add(connect);
            // A user can opt in and then change the destination before the first save.
            latitude.ValueChanged += (_, _) => connect.IsChecked = false;
            longitude.ValueChanged += (_, _) => connect.IsChecked = false;
            zone.TextChanged += (_, _) => connect.IsChecked = false;
            station.TextChanged += (_, _) =>
            {
                connect.IsChecked = false;
                UpdateProvider();
            };
        }
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot, Title = existing.Recipe.Title,
            PrimaryButtonText = "Save", CloseButtonText = "Cancel",
            Content = new ScrollViewer { Content = panel }
        };
        Recipe? design = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                string id = station.Text.Trim();
                var place = new ScienceLocation(name.Text.Trim(), latitude.Value, longitude.Value, zone.Text.Trim(),
                    topic.Topic == "tides" && id.Length > 0 ? id : null);
                design = existing.Recipe with { Location = place };
                design.Validate();
            }
            catch (InvalidDataException ex)
            {
                args.Cancel = true;
                error.Message = ex.Message;
                error.IsOpen = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || design == null) return;
        Change(s =>
        {
            var current = s.Find(design.Id);
            if (current.Recipe.Export() != existing.Recipe.Export() || current.ScienceOnline != existing.ScienceOnline)
                throw new InvalidOperationException("This widget changed. Open Settings again.");
            s.Replace(current with { Recipe = design, ScienceOnline = topic.Provider != null && connect.IsChecked == true });
        });
    }
}
