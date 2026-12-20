using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using WidgetCore;
using Windows.Foundation;
using Windows.System;

namespace WidgetHost;

internal sealed partial class ClassicView : IDisposable
{
    private const uint Ink = 0x18232F, White = 0xFFFFFF, Silver = 0xBCCAD6, Red = 0xE43B1E;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private readonly DesktopClassic design;
    private readonly Canvas canvas;
    private readonly BitmapImage artwork;
    private readonly int columns;
    private Action<DateTimeOffset>? tick;
    private Action<double, double>? meter;
    private readonly NowPlaying? music;
    public Viewbox Root { get; }
    internal bool ForecastOpen { get; private set; }
    internal Action? ShapeChanged { get; set; }

    public ClassicView(DesktopClassic design, bool preview)
    {
        this.design = design;
        columns = design.Key is "clock" or "weather" ? 2 : 1;
        canvas = new Canvas { Width = design.Width, Height = design.Height };
        Root = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(Root, design.Title);
        artwork = new BitmapImage();
        artwork.ImageFailed += (_, _) => Root.Child = Ui.Label($"Cannot load the {design.Title} artwork.");
        artwork.UriSource = new Uri($"ms-appx:///Assets/Classics/{design.Key}.png");
        switch (design.Key)
        {
            case "clock": Clock(); break;
            case "meter": Meter(preview); break;
            case "calendar": Calendar(); break;
            case "weather": Weather(); break;
            case "currency": Currency(); break;
            case "feed": Headlines(); break;
            case "puzzle": Puzzle(); break;
            case "photos": SlideShow(); break;
            case "player" or "modern-player":
                music = new NowPlaying(this, design.Key == "modern-player");
                if (preview) AttachMediaOptions(new MenuFlyout());
                tick = music.Tick;
                break;
            default: throw new InvalidDataException("Unknown Desktop Classic.");
        }
        Tick(DateTimeOffset.UtcNow);
    }

    public void Tick(DateTimeOffset now) => tick?.Invoke(now);
    public void FollowWindowsMedia() => music?.FollowIfIdle();
    public void AttachMediaOptions(MenuFlyout menu)
    {
        if (music == null) return;
        music.AddSources(menu);
        Root.ContextFlyout = menu;
    }
    public void Dispose()
    {
        ShapeChanged = null;
        music?.Dispose();
    }

    public void SetUsage(PcUsage usage)
    {
        if (meter == null) throw new InvalidOperationException("Only CPU Meter accepts PC readings.");
        meter(usage.Cpu, usage.Ram);
        Root.Visibility = Visibility.Visible;
    }

    private static SolidColorBrush Paint(uint rgb) =>
        new(Microsoft.UI.ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private T Place<T>(T child, double x, double y) where T : FrameworkElement
    {
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        child.IsHitTestVisible = child is Button;
        canvas.Children.Add(child);
        return child;
    }

    // Each sheet holds the fixed illustrations at twice the design resolution.
    // Crop in design coordinates so the artwork and native hit targets scale together.
    private Image Crop(double x, double y, double width, double height)
    {
        var clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };
        var region = Place(new Canvas { Width = width, Height = height, Clip = clip }, x, y);
        var image = new Image { Source = artwork, Width = design.Width * columns, Stretch = Stretch.Uniform };
        region.Children.Add(image);
        return image;
    }

    private void Show(Image image, int frame)
    {
        Canvas.SetLeft(image, -(frame % columns) * design.Width);
        Canvas.SetTop(image, -(frame / columns) * design.Height);
    }

    private Image Layer(int frame = 0)
    {
        var image = Crop(0, 0, design.Width, design.Height);
        Show(image, frame);
        return image;
    }

    private static void Describe(Button button, string label)
    {
        if (AutomationProperties.GetName(button) == label) return;
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private Button Hit(double x, double y, double width, double height, string label, Action? click = null)
    {
        var button = Place(new Button
        {
            Width = width, Height = height, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(width == height ? width / 2 : 6),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        }, x, y);
        Describe(button, label);
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    private TextBlock Label(double x, double y, double width, string text, double size, uint color) =>
        Place(new TextBlock
        {
            Width = width, Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = Paint(color),
            TextAlignment = TextAlignment.Center, IsTextScaleFactorEnabled = false
        }, x - width / 2, y - size * .69);

    private Ellipse Dot(double x, double y, double radius, uint color) =>
        Place(new Ellipse { Width = 2 * radius, Height = 2 * radius, Fill = Paint(color) }, x - radius, y - radius);

    private Polygon Hand(double x, double y, double length, double radius, double tail, uint color)
    {
        return Place(new Polygon
        {
            Points = [new(x - radius * .7, y + tail), new(x - radius, y - length * .35), new(x, y - length),
                new(x + radius, y - length * .35), new(x + radius * .7, y + tail)],
            Fill = Paint(color), RenderTransform = new RotateTransform { CenterX = x, CenterY = y }
        }, 0, 0);
    }

    private static void Turn(UIElement hand, double degrees) => ((RotateTransform)hand.RenderTransform).Angle = degrees;

    private void Clock()
    {
        string[] names = ["Porcelain", "Night train", "Railway", "Roman", "Marine", "Field watch", "Daybreak", "Silverline"];
        uint[] accents = [Red, 0xFF842B, Red, 0x914721, 0xFFDF74, 0xFFA575, 0x9B3221, 0x145EA5];
        int face = 0;
        var dial = Layer();
        var hour = Hand(150, 150, 69, 7, 17, Ink);
        var minute = Hand(150, 150, 106, 4.7, 17, Ink);
        var second = Place(new Line { X1 = 150, X2 = 150, Y1 = 38, Y2 = 179, StrokeThickness = 2.5,
            RenderTransform = new RotateTransform { CenterX = 150, CenterY = 150 } }, 0, 0);
        var counterweight = Dot(150, 174, 5, Red);
        Dot(150, 150, 9, Silver);
        Dot(150, 150, 7, Ink);
        var pin = Dot(150, 150, 3, Red);
        var change = Hit(4, 4, 292, 292, "Next clock face");
        change.Click += (_, _) =>
        {
            face = (face + 1) % names.Length;
            ApplyFace();
            Tick(DateTimeOffset.UtcNow);
        };
        void ApplyFace()
        {
            Show(dial, face);
            hour.Fill = minute.Fill = Paint(face is 1 or 4 or 5 ? White : Ink);
            second.Stroke = counterweight.Fill = pin.Fill = Paint(accents[face]);
            counterweight.Width = counterweight.Height = face == 2 ? 20 : 10;
            Describe(change, $"{names[face]} · Next clock face");
        }
        ApplyFace();
        tick = now =>
        {
            var time = now.LocalDateTime;
            double minutes = time.Minute + time.Second / 60d;
            Turn(hour, time.Hour * 30 + minutes / 2);
            Turn(minute, minutes * 6);
            Turn(second, time.Second * 6);
            double radians = time.Second * Math.PI / 30, distance = face == 2 ? -85 : 24;
            Canvas.SetLeft(counterweight, 150 - distance * Math.Sin(radians) - counterweight.Width / 2);
            Canvas.SetTop(counterweight, 150 + distance * Math.Cos(radians) - counterweight.Height / 2);
            AutomationProperties.SetName(Root, $"Clock, {time:T}, {names[face]}");
        };
    }

    private void Meter(bool preview)
    {
        Action<double> Dial(double x, double y, double scale)
        {
            var value = Label(x, y + 62 * scale, 64 * scale, "", 20 * scale, 0xC1EDFF);
            value.FontFamily = new FontFamily("Consolas");
            var hand = Hand(x, y, 93 * scale, 5 * scale, 20 * scale, 0xFD4C21);
            Dot(x, y, 12 * scale, 0x72889A);
            Dot(x, y, 8 * scale, Ink);
            Dot(x - 2 * scale, y - 3 * scale, 2.7 * scale, Silver);
            return load =>
            {
                value.Text = $"{load:0}%";
                Turn(hand, 225 + load * 2.7);
            };
        }
        Layer();
        var cpu = Dial(128, 128, 1);
        Layer(1);
        var ram = Dial(276, 174, .697);
        meter = (c, r) =>
        {
            cpu(c);
            ram(r);
            AutomationProperties.SetName(Root, $"CPU {c:0}%, RAM {r:0}%");
        };
        if (!preview) { Root.Visibility = Visibility.Collapsed; return; }
        (int Cpu, int Ram)[] samples = [(34, 62), (77, 85), (12, 39)];
        int i = 0;
        meter(samples[i].Cpu, samples[i].Ram);
        Hit(0, 0, 368, 266, "Change sample load", () =>
        {
            i = (i + 1) % samples.Length;
            meter(samples[i].Cpu, samples[i].Ram);
        });
    }

    private void Calendar()
    {
        var today = DateTime.Today;
        DateTime? month = null;
        void Draw()
        {
            canvas.Children.Clear();
            Layer(month == null ? 0 : 1);
            if (month is not { } first)
            {
                Label(124, 53, 220, today.ToString("dddd", English), 23, White);
                Label(124, 144, 224, today.Day.ToString(), 128, White).FontWeight = FontWeights.Normal;
                Label(124, 234, 210, today.ToString("MMMM yyyy", English), 18.7, White);
                Hit(8, 15, 232, 250, "Show month", () => { month = new(today.Year, today.Month, 1); Draw(); });
                return;
            }
            Label(124, 54, 158, first.ToString("MMMM yyyy", English), 17, White);
            for (int i = 0; i < 7; i++)
                Label(31 + i * 31, 94, 30, "SMTWTFS"[i].ToString(), 13, i == 0 ? Red : 0x627788);
            for (int i = 0; i < DateTime.DaysInMonth(first.Year, first.Month); i++)
            {
                int k = i + (int)first.DayOfWeek, x = 31 + k % 7 * 31, y = 120 + k / 7 * 24;
                bool current = first.AddDays(i) == today;
                if (current) Dot(x, y, 12, Red);
                Label(x, y, 30, (i + 1).ToString(), 14, current ? White : k % 7 == 0 ? Red : Ink);
            }
            Hit(8, 15, 232, 250, "Return to today", () => { month = null; Draw(); });
            if (first > DateTime.MinValue)
                Hit(10, 36, 38, 38, "Previous month", () => { month = first.AddMonths(-1); Draw(); });
            if (first.Year != 9999 || first.Month != 12)
                Hit(200, 36, 38, 38, "Next month", () => { month = first.AddMonths(1); Draw(); });
        }
        Draw();
        tick = now =>
        {
            if (now.LocalDateTime.Date == today) return;
            today = now.LocalDateTime.Date;
            Draw();
        };
    }

    private void Weather()
    {
        var sky = Layer();
        var today = DateTime.Today;
        bool fahrenheit = false;
        var days = Enumerable.Range(0, 3).Select(i => Label(66 + i * 114, 103, 106, "", 16, White)).ToArray();
        var sample = Label(197, 207, 74, "SAMPLE", 11, 0xD1EAFA);
        var view = Hit(2, 38, 356, 195, "Three-day outlook");
        var c = Hit(266, 193, 34, 28, "Celsius");
        var f = Hit(300, 193, 34, 28, "Fahrenheit");
        view.Click += (_, _) =>
        {
            ForecastOpen = !ForecastOpen;
            Update();
            ShapeChanged?.Invoke();
        };
        c.Click += (_, _) => { fahrenheit = false; Update(); };
        f.Click += (_, _) => { fahrenheit = true; Update(); };
        void Update()
        {
            bool forecast = ForecastOpen;
            Show(sky, (Root.ActualTheme == ElementTheme.Dark ? 4 : 0) + (forecast ? 2 : 0) + (fahrenheit ? 1 : 0));
            Describe(view, forecast ? "Current conditions" : "Three-day outlook");
            string conditions = forecast ? fahrenheit ? "63/46, 54/43, 64/48" : "17/8, 12/6, 18/9" :
                fahrenheit ? "57 degrees, partly cloudy" : "14 degrees, partly cloudy";
            AutomationProperties.SetName(sky, $"Sample Redmond weather, {(fahrenheit ? "Fahrenheit" : "Celsius")}: {conditions}");
            for (int i = 0; i < days.Length; i++)
                days[i].Text = !forecast ? "" : i == 0 ? "Today" : today.AddDays(i).ToString("ddd", English);
            Canvas.SetTop(c, forecast ? 50 : 193);
            Canvas.SetTop(f, forecast ? 50 : 193);
            Canvas.SetLeft(c, forecast ? 270 : 266);
            Canvas.SetLeft(f, forecast ? 304 : 300);
            Canvas.SetTop(sample, forecast ? 57 : 200);
        }
        Root.ActualThemeChanged += (_, _) => Update();
        Update();
        tick = now =>
        {
            if (now.LocalDateTime.Date == today) return;
            today = now.LocalDateTime.Date;
            Update();
        };
    }

    private void Currency()
    {
        (string Code, decimal Rate)[] rates = [("USD", 1m), ("EUR", .924m), ("GBP", .783m), ("JPY", 151.4m)];
        int from = 0, to = 1;
        decimal amount = 100;
        Layer();
        var first = Crop(26, 67, 42, 27);
        var second = Crop(26, 133, 42, 27);
        var source = Label(101, 81, 50, "", 18, Ink);
        var target = Label(101, 147, 50, "", 18, Ink);
        var input = Label(214, 81, 134, "", 26, Ink);
        var result = Label(214, 147, 134, "", 26, Ink);
        input.TextAlignment = result.TextAlignment = TextAlignment.Right;
        var number = new NumberBox { Width = 190, Value = 100, Minimum = 0, Maximum = 999999 };
        var edit = Hit(142, 54, 152, 54, "Edit amount", () => number.Value = (double)amount);
        edit.Flyout = new Flyout { Content = number };
        number.ValueChanged += (_, args) =>
        {
            if (args.NewValue is not (>= 0 and <= 999999)) return;
            amount = Math.Round((decimal)args.NewValue, 2, MidpointRounding.AwayFromZero);
            Update();
        };
        Hit(16, 54, 124, 54, "Change first currency", () => { from = Next(from, to); Update(); });
        Hit(16, 120, 124, 54, "Change second currency", () => { to = Next(to, from); Update(); });
        Hit(250, 10, 48, 34, "Swap currencies", () => { (from, to) = (to, from); Update(); });
        int Next(int index, int skip) => (index + 1) % rates.Length == skip ? (index + 2) % rates.Length : (index + 1) % rates.Length;
        void Update()
        {
            Canvas.SetTop(first, -design.Height);
            Canvas.SetTop(second, -design.Height);
            Canvas.SetLeft(first, -from * 50);
            Canvas.SetLeft(second, -to * 50);
            source.Text = rates[from].Code;
            target.Text = rates[to].Code;
            number.Header = $"Amount in {source.Text}";
            input.Text = amount.ToString("N2", English);
            result.Text = (amount * rates[to].Rate / rates[from].Rate).ToString("N2", English);
            input.FontSize = Math.Min(26, 217d / input.Text.Length);
            result.FontSize = Math.Min(26, 217d / result.Text.Length);
            Canvas.SetTop(input, 81 - input.FontSize * .69);
            Canvas.SetTop(result, 147 - result.FontSize * .69);
        }
        Update();
    }

    private void Headlines()
    {
        var paper = Layer();
        Label(246, 28, 74, "SAMPLE", 11, 0x8F4D29);
        string[] issues = [
            "Night sky: A field guide to Orion. Finding the winter hexagon. Why stars change color.",
            "Outdoors: The Pacific flyway. A winter walk by the lake. How to read a cloud.",
            "Workshop: Inside a pocket watch. The sound of a record. How sundials tell time."
        ];
        int page = 0;
        AutomationProperties.SetName(paper, issues[page]);
        Hit(3, 0, 290, 228, "Next sample feed", () =>
        {
            page = (page + 1) % issues.Length;
            Show(paper, page);
            AutomationProperties.SetName(paper, issues[page]);
        });
    }

    private void Puzzle()
    {
        var puzzle = new PicturePuzzle();
        Layer();
        Place(new Rectangle { Width = 226, Height = 226, Fill = Paint(0x06111B) }, 8, 8);
        var tiles = new Image[16];
        var buttons = new Button[16];
        var again = Hit(30, 101, 182, 40, "Play again");
        Canvas.SetZIndex(again, 1);
        again.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        again.Click += (_, _) => { puzzle.Reset(); Update(); };
        for (int i = 0; i < tiles.Length; i++)
        {
            int position = i, x = 10 + i % 4 * 56, y = 10 + i / 4 * 56;
            tiles[i] = Crop(x, y, 54, 54);
            buttons[i] = Hit(x, y, 54, 54, "Slide tile");
            buttons[i].Click += (_, _) =>
            {
                if (puzzle.Gap == position) puzzle.Reset();
                else if (!puzzle.Move(position)) return;
                Update();
            };
            buttons[i].CornerRadius = new CornerRadius(1);
        }
        void Update()
        {
            bool solved = puzzle.Solved;
            for (int i = 0; i < tiles.Length; i++)
            {
                var tile = tiles[i];
                int n = puzzle[i];
                Canvas.SetLeft(tile, -10 - n % 4 * 56);
                Canvas.SetTop(tile, -10 - n / 4 * 56);
                tile.Visibility = n == 15 && !solved ? Visibility.Collapsed : Visibility.Visible;
                bool active = !solved && (n == 15 || puzzle.CanMove(i));
                buttons[i].IsTabStop = buttons[i].IsHitTestVisible = active;
                AutomationProperties.SetAccessibilityView(buttons[i], active ?
                    Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Control : Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                Describe(buttons[i], n == 15 ? $"Reset puzzle · {puzzle.Moves} {(puzzle.Moves == 1 ? "move" : "moves")}" : $"Slide tile {n + 1}");
            }
            again.Visibility = solved ? Visibility.Visible : Visibility.Collapsed;
            again.Content = $"Solved in {puzzle.Moves} · Play again";
        }
        canvas.KeyDown += (_, args) =>
        {
            int delta = args.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, VirtualKey.Up => -4, VirtualKey.Down => 4, _ => 0 };
            if (delta == 0) return;
            args.Handled = true;
            if (puzzle.Move(puzzle.Gap + delta)) Update();
        };
        Update();
    }

    private void SlideShow()
    {
        string[] names = ["Mountain lake", "Balloons over the valley", "Lighthouse at night"];
        int index = 0;
        bool playing = false;
        var next = DateTimeOffset.UtcNow;
        var frame = Layer();
        var play = Hit(141, 189, 38, 38, "Play");
        Hit(103, 190, 36, 36, "Previous picture", () => Advance(-1));
        Hit(181, 190, 36, 36, "Next picture", () => Advance(1));
        play.Click += (_, _) => { playing = !playing; Advance(0); };
        void Advance(int delta)
        {
            next = DateTimeOffset.UtcNow.AddSeconds(5);
            index = (index + names.Length + delta) % names.Length;
            Show(frame, index + (playing ? names.Length : 0));
            AutomationProperties.SetName(frame, names[index]);
            Describe(play, playing ? "Pause" : "Play");
        }
        Advance(0);
        tick = now => { if (playing && now >= next) Advance(1); };
    }
}
