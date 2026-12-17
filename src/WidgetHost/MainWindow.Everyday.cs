using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;
using static WidgetCore.EverydayPlan;

namespace WidgetHost;

public sealed partial class MainWindow
{
    private async Task ConfigurePlan(Entry existing)
    {
        var plan = existing.Recipe.Plan!;
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var hint = plan switch
        {
            EverydayPlan.Call => "Daily hours in two IANA time zones. Overnight hours are supported.",
            EverydayPlan.Runway => "Use a fixed drive letter, bitrate in megabits/sec and reserve in decimal GB.",
            EverydayPlan.Sun => "Use a public site and the window’s outward bearing (north = 0°, east = 90°).",
            EverydayPlan.Dinner => "Set serving time, dish names and total minutes per dish.",
            EverydayPlan.Laundry => "Daily prices in cents/kWh from 00:00. Assumes even power use.",
            EverydayPlan.Pool => "Daily scheduled lap-lane counts from 00:00, not actual occupancy.",
            EverydayPlan.Build => "Match the MB budget used to compute the source’s margin.",
            EverydayPlan.Flakes => "Match the test name in each of the reported runs.",
            _ => "Match the public station ID in the report and give it a display name."
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 320, MaxWidth = 420 };
        panel.Children.Add(Ui.Label(hint));
        panel.Children.Add(Ui.Label("Settings travel with exported widgets. Never enter private information.", "Caption"));
        if (existing.ProtectedAddress != null)
            panel.Children.Add(Ui.Label("Changing this plan disconnects its source. Reconnect in Source.", "Caption"));
        var read = PlanFields(panel, plan);
        panel.Children.Add(error);
        var dialog = new ContentDialog { Title = existing.Recipe.Title, XamlRoot = Content.XamlRoot,
            Content = new ScrollViewer { Content = panel }, PrimaryButtonText = "Save", CloseButtonText = "Cancel" };
        Recipe? design = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                design = existing.Recipe with { Plan = read() };
                design.Validate();
            }
            catch (InvalidDataException e)
            {
                args.Cancel = true;
                error.Message = e.Message;
                error.IsOpen = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || design == null) return;
        Change(s =>
        {
            var current = s.Find(design.Id);
            if (current.Recipe.Export() != existing.Recipe.Export() || current.ProtectedAddress != existing.ProtectedAddress)
                throw new InvalidOperationException("This widget changed. Open Settings again.");
            s.Apply(design);
        });
    }

    private static Func<EverydayPlan> PlanFields(StackPanel panel, EverydayPlan plan)
    {
        TextBox Field(string header, string value, bool multiline = false)
        {
            // WinUI truncates text at the first newline if assigned before AcceptsReturn.
            var input = new TextBox { Header = header, AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxLength = multiline ? 1024 : 80,
                Text = value };
            AutomationProperties.SetAutomationId(input, $"PlanField{panel.Children.Count}");
            panel.Children.Add(input);
            return input;
        }

        NumberBox Number(string header, double value)
        {
            var input = new NumberBox { Header = header, Value = value, ValidationMode = NumberBoxValidationMode.Disabled };
            AutomationProperties.SetAutomationId(input, $"PlanField{panel.Children.Count}");
            panel.Children.Add(input);
            return input;
        }

        static int Whole(NumberBox field) => int.TryParse(field.Text, out var value)
            ? value : throw new InvalidDataException($"Enter a whole number for {field.Header}.");

        static double DecimalValue(NumberBox field) =>
            double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && double.IsFinite(value)
                ? value : throw new InvalidDataException($"Enter a number for {field.Header}.");

        Func<Hours> Office(string label, Hours hours)
        {
            panel.Children.Add(Ui.Label(label, "BodyStrong"));
            var name = Field("City", hours.Name);
            var zone = Field("IANA time zone", hours.TimeZone);
            var start = Field("Start (HH:mm)", hours.Start);
            var end = Field("End (HH:mm)", hours.End);
            return () => new(name.Text.Trim(), zone.Text.Trim(), start.Text.Trim(), end.Text.Trim());
        }

        static IEnumerable<(string Label, int Value)> Rows(TextBox input)
        {
            foreach (var line in input.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int comma = line.LastIndexOf(',');
                if (comma <= 0 || !int.TryParse(line.AsSpan(comma + 1), out var value))
                    throw new InvalidDataException("Use one entry per line, a comma, then a whole number.");
                yield return (line[..comma].Trim(), value);
            }
        }

        Func<EverydayPlan.Change[]> Schedule(string header, EverydayPlan.Change[] changes)
        {
            var input = Field(header, string.Join("\r\n", changes.Select(c => $"{c.At}, {c.Value}")), true);
            return () => Rows(input).Select(row => new EverydayPlan.Change(row.Label, row.Value)).ToArray();
        }

        switch (plan)
        {
            case Call call:
                var first = Office("First schedule", call.First);
                var second = Office("Second schedule", call.Second);
                return () => new Call(first(), second());
            case Runway runway:
                var drive = Field("Drive letter", runway.Drive);
                var bitrate = Number("Bitrate (Mbps)", runway.Mbps);
                var reserve = Number("Keep free (GB)", runway.ReserveGB);
                return () => new Runway(drive.Text.Trim().ToUpperInvariant(), Whole(bitrate), Whole(reserve));
            case Sun sun:
                var city = Field("City", sun.Site.Name);
                var latitude = Number("Latitude", sun.Site.Latitude);
                var longitude = Number("Longitude", sun.Site.Longitude);
                var zone = Field("IANA time zone", sun.Site.TimeZone);
                var bearing = Number("Window direction (degrees)", sun.Bearing);
                var angle = Number("Degrees on each side", sun.HalfAngle);
                return () => new EverydayPlan.Sun(new(city.Text.Trim(), DecimalValue(latitude), DecimalValue(longitude),
                    zone.Text.Trim()), Whole(bearing), Whole(angle));
            case Laundry wash:
                var duration = Number("Cycle length (minutes)", wash.Minutes);
                var prices = Schedule("Start time, cents per kWh (one per line)", wash.CentsPerKwh);
                return () => new Laundry(Whole(duration), prices());
            case Dinner dinner:
                var serve = Field("Serve at (HH:mm)", dinner.Serve);
                var dishes = Field("Dish, minutes (one per line)", string.Join("\r\n", dinner.Dishes.Select(d => $"{d.Name}, {d.Minutes}")), true);
                return () => new Dinner(serve.Text.Trim(), Rows(dishes).Select(d => new Dish(d.Label, d.Value)).ToArray());
            case Pool pool:
                var lanes = Number("Total lanes", pool.Lanes);
                var schedule = Schedule("Start time, lap lanes (one per line)", pool.Schedule);
                return () => new Pool(Whole(lanes), schedule());
            case Build build:
                var budget = Number("Build budget (MB)", build.BudgetMB);
                return () => new Build(DecimalValue(budget));
            case Flakes flakes:
                var test = Field("Test name", flakes.Test);
                return () => new Flakes(test.Text.Trim());
            case Docks docks:
                var station = Field("Station ID", docks.StationId);
                var name = Field("Station name", docks.Name);
                return () => new Docks(station.Text.Trim(), name.Text.Trim());
            default:
                throw new InvalidOperationException("This widget has no editable settings.");
        }
    }
}
