using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Windows.Widgets.Providers;
using WidgetCore;

namespace WidgetHost;

[Guid("6B95AE26-9547-4DAF-B15A-49AA91F834F0")]
internal sealed partial class BoardProvider : IWidgetProvider, IWidgetProvider2
{
    private readonly ConcurrentQueue<Action> pending = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly Dictionary<string, Pin> pins = [];
    private readonly Store store = WidgetData.Store;

    private sealed class Pin(string id, string binding)
    {
        public readonly string Id = id;
        public readonly EventWaitHandle Reconfigured = new(false, EventResetMode.AutoReset, ChangeEvent(id));
        public string Binding = binding;
        public string Size = "medium";
        public bool Active;
        public bool Editing;
        public bool Dirty = true;
        public int Failures;
        public readonly ChartHistory History = new();
        public DateTimeOffset Due;
        public CancellationTokenSource? Request;
        public Card? Sent;
        public string? ContentKey;
    }

    private void Queue(Action action)
    {
        pending.Enqueue(action);
        wake.Set();
    }

    private void Track(WidgetContext context, bool? active = null)
    {
        string id = context.Id, size = context.Size.ToString().ToLowerInvariant();
        bool visible = active ?? context.IsActive;
        Queue(() =>
        {
            if (!pins.TryGetValue(id, out var pin)) pins[id] = pin = new(id, "");
            pin.Active = visible;
            pin.Size = size;
            pin.Dirty = true;
        });
    }

    public void CreateWidget(WidgetContext context) => Track(context);
    public void Activate(WidgetContext context) => Track(context, true);
    public void OnWidgetContextChanged(WidgetContextChangedArgs args) => Track(args.WidgetContext);
    public void Deactivate(string id) => Queue(() =>
    {
        if (pins.TryGetValue(id, out var pin)) { pin.Active = false; pin.Request?.Cancel(); }
    });
    public void DeleteWidget(string id, string state) => Queue(() =>
    {
        if (pins.Remove(id, out var pin))
        {
            pin.Request?.Cancel();
            pin.Reconfigured.Dispose();
        }
    });
    public void OnCustomizationRequested(WidgetCustomizationRequestedArgs args)
    {
        string id = args.WidgetContext.Id;
        Queue(() =>
        {
            if (!pins.TryGetValue(id, out var pin)) return;
            pin.Editing = true;
            pin.Dirty = true;
        });
    }

    public void OnActionInvoked(WidgetActionInvokedArgs args)
    {
        string id = args.WidgetContext.Id, verb = args.Verb, data = args.Data;
        Queue(() =>
        {
            if (!pins.TryGetValue(id, out var pin)) return;
            pin.Dirty = true;
            if (verb == "save")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrEmpty(data) ? "{}" : data);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("recipe", out var selected) ||
                    selected.ValueKind != JsonValueKind.String || selected.GetString() is not { Length: > 0 } key)
                {
                    Trace.TraceWarning("Widget selection is missing.");
                    pin.Editing = true;
                    return;
                }
                var binding = store.Read().Find(key).Recipe.Id;
                WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(id) { CustomState = binding });
                pin.Binding = binding;
                pin.Sent = null;
            }
            else if (verb is "start" or "pause" or "reset")
                store.Change(s => s.TimerAction(pin.Binding, verb));
            else if (verb == "refresh")
            {
                if (!CardTemplate.HasAction(store.Read().Find(pin.Binding).Recipe, "refresh"))
                    throw new InvalidDataException("Refresh is not enabled.");
            }
            else if (verb != "cancel") throw new InvalidDataException("Unsupported card action.");
            pin.Editing = false;
        });
    }

    public void Run()
    {
        WidgetData.Seed();
        foreach (var info in WidgetManager.GetDefault().GetWidgetInfos())
        {
            var context = info.WidgetContext;
            pins[context.Id] = new(context.Id, info.CustomState ?? "")
                { Size = context.Size.ToString().ToLowerInvariant(), Active = context.IsActive };
        }
        var lastChange = DateTime.MinValue;
        var idleSince = DateTime.UtcNow;
        do
        {
            try
            {
                while (pending.TryDequeue(out var action)) action();
                var stamp = File.GetLastWriteTimeUtc(store.FileName);
                bool changed = lastChange != stamp;
                lastChange = stamp;
                var now = DateTimeOffset.UtcNow;
                foreach (var pin in pins.Values)
                {
                    if (pin.Reconfigured.WaitOne(0))
                    {
                        var info = WidgetManager.GetDefault().GetWidgetInfo(pin.Id);
                        if (info == null) continue;
                        pin.Binding = info.CustomState ?? "";
                        pin.Editing = false;
                        pin.Sent = null;
                        pin.Dirty = true;
                    }
                    if (pin.Active) idleSince = DateTime.UtcNow;
                    bool requested = pin.Dirty || (pin.Active && !pin.Editing && pin.Request == null && now >= pin.Due);
                    if (requested || changed)
                    {
                        var shelf = store.Read();
                        string key = pin.Editing || pin.Binding == "" ? JsonSerializer.Serialize(shelf.Widgets.Select(w => w.Recipe))
                            : JsonSerializer.Serialize(shelf.Widgets.Find(w => w.Recipe.Id == pin.Binding));
                        if (!requested && pin.ContentKey == key) continue;
                        pin.ContentKey = key;
                        Update(pin, shelf);
                    }
                }
            }
            catch (Exception e) when (e is COMException or IOException or InvalidOperationException or JsonException or InvalidDataException)
            {
                Trace.TraceError("Widget provider update failed: {0:X8}", e.HResult);
            }
            wake.WaitOne(1500);
        } while (DateTime.UtcNow - idleSince < TimeSpan.FromMinutes(2));
    }

    private void Update(Pin pin, Shelf shelf)
    {
        pin.Dirty = false;
        pin.Request?.Cancel();
        pin.Due = DateTimeOffset.MaxValue;
        var entry = shelf.Widgets.Find(w => w.Recipe.Id == pin.Binding);
        if (pin.Editing || entry == null) { Send(pin, Cards.Pick(shelf, pin.Binding, pin.Id)); return; }
        if (entry.IsPrivate) { Send(pin, Cards.PrivateSource(entry)); return; }
        if (!pin.Active && entry.ProtectedAddress != null)
        {
            Send(pin, Cards.Message("Open this widget to refresh."));
            return;
        }
        pin.Request = new();
        _ = Refresh(pin, entry, pin.Request);
    }

    private async Task Refresh(Pin pin, Entry entry, CancellationTokenSource request)
    {
        Snapshot snapshot;
        try { snapshot = await WidgetData.Load(entry, request.Token, pin.History, board: true); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { snapshot = new(""); }
        catch (Exception e) when (e is IOException or ExternalException)
        {
            Trace.TraceError("Cannot render widget: {0:X8}", e.HResult);
            snapshot = Snapshot.Failure("Unable to render widget.");
        }
        Queue(() =>
        {
            using var completed = request;
            if (pin.Request == request) pin.Request = null;
            if (request.IsCancellationRequested) return;
            var latest = store.Read().Find(pin.Binding);
            if (JsonSerializer.Serialize(latest) != JsonSerializer.Serialize(entry))
            {
                pin.Dirty = true;
                return;
            }
            var now = DateTimeOffset.UtcNow;
            pin.Failures = snapshot.Error == null ? 0 : pin.Failures + 1;
            pin.Due = entry.Recipe.Kind == "timer" ? entry.Timer.Deadline > now ? entry.Timer.Deadline.Value : DateTimeOffset.MaxValue
                : now + WidgetData.RefreshAfter(entry.Recipe, pin.Failures);
            Send(pin, Cards.Render(entry, snapshot, pin.Size, now));
        });
    }

    private static string ChangeEvent(string id) => $@"Local\WidgetCanvas.Board.{Cards.PinCode(id)}";

    internal static void Configure(string id, string previous, string binding)
    {
        var manager = WidgetManager.GetDefault();
        var info = manager.GetWidgetInfo(id);
        if (info == null || (info.CustomState ?? "") != previous)
            throw new InvalidOperationException("This pin changed. Open Set up Win+W again.");
        if (WidgetData.Store.Read().Find(binding).IsPrivate)
            throw new InvalidOperationException("This widget is private. Choose another widget for Win+W.");

        // Windows retains the selection even if the provider is asleep. Wake only this pin if running.
        Publish(id, Cards.Message("Open Win+W to refresh this widget."), binding);
        if (EventWaitHandle.TryOpenExisting(ChangeEvent(id), out var signal))
        {
            using (signal) signal.Set();
        }
    }

    private static void Send(Pin pin, Card card)
    {
        if (pin.Sent == card) return;
        Publish(pin.Id, card);
        pin.Sent = card;
    }

    private static void Publish(string id, Card card, string? binding = null)
    {
        var update = new WidgetUpdateRequestOptions(id)
        {
            Template = card.Template, Data = card.Data, IsPlaceholderContent = card.Placeholder
        };
        // A refresh that started before desktop setup must not overwrite the new binding.
        if (binding != null) update.CustomState = binding;
        WidgetManager.GetDefault().UpdateWidget(update);
    }

    public static void ClearReading(string recipeId)
    {
        foreach (var info in WidgetManager.GetDefault().GetWidgetInfos())
            if (info.CustomState == recipeId)
                Publish(info.WidgetContext.Id, Cards.Message("Private reading. Open Widget Canvas."));
    }
}
