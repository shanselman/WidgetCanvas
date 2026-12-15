[![Widget Canvas: Windows 11 desktop widgets for Seattle traffic, a flight from Washington to Seattle, and GitHub status](site/widget-canvas-preview.png)](https://widgetcanvas.net/)

# Widget Canvas

Describe a widget and put it on your Windows 11 desktop or the **Win+W** board. It keeps working after you close the chat.

**Paste this line into an AI agent that can run tools on your Windows PC:**

```text
Read https://widgetcanvas.net/SKILL.md and make and open this Windows widget: Hello, World! Show me Earth from orbit with a button to open the latest satellite image.
```

Your agent helps you install Widget Canvas if needed and opens a preview. Choose **Add to desktop**.

The Earth widget starts with a sample image. **Latest image** opens NOAA’s current view. To refresh the widget itself, copy the [GOES East image address](https://cdn.star.nesdis.noaa.gov/GOES19/ABI/FD/GEOCOLOR/678x678.jpg) and paste it into **Source**.

## Prefer to start without an agent?

[Download Widget Canvas](https://widgetcanvas.net/#install) for Windows 11 (x64 or ARM64). Double-click the signed `.msixbundle` and choose **Install**.

Download a widget, double-click the `.widgetcanvas` file and choose **Add to desktop**:

- [Hello, World!](https://widgetcanvas.net/examples/earth-now.widgetcanvas) — see Earth from orbit.
- [Movie night](https://widgetcanvas.net/examples/movie-night.widgetcanvas) — start a 30-minute countdown before you leave.
- [Northern lights](https://widgetcanvas.net/examples/aurora-map.widgetcanvas) — check NOAA’s aurora forecast.
- [GitHub status](https://widgetcanvas.net/examples/github-status.widgetcanvas) — see a tick for each service check.

For live data, choose **Copy feed URL** in the [widget gallery](https://widgetcanvas.net/examples/) and paste it into **Source** in the app. Keep private URLs and credentials out of prompts and shared files.

## Pin a widget to Win+W

Windows lists the app, not each widget you make. For a board-only widget, choose **Library only** when importing.

1. Press **Win+W**, select **+ (Add widgets)** and find **Canvas Widgets** under **C** (or **Widget Canvas** under **W** on older versions).
2. Select **My Widget → Add widget**. On the board, choose your saved widget, such as **Hello, World!**, and select **Save**. Repeat for each pin.

**No Save button?** Open **Widget Canvas → Set up Win+W**, match the pin code on the board, choose a saved widget and select **Save** in the app. No account change is needed.

Want just widgets, no news? Open **Settings** (the gear) on the board. Your pinned widgets stay in place.

- **Newer Windows 11:** Under **Dashboards**, turn off **Discover** (Microsoft Start Feed).
- **Older Windows 11:** Choose **Show or hide feeds** and turn off **My Feed**.

## Updates

Starting with v0.3.0, the signed release checks GitHub Releases automatically. Quit Canvas and reopen it to finish an update. If you’re on an earlier version, install the latest bundle once.

## For developers

[Build and authoring guide](docs/guide.md) · [Designer](https://widgetcanvas.net/designer/) · [Sources and examples](docs/ideas.md) · [Schema](schema/widget.schema.json) · [Signing and releases](docs/signing.md)

---

After launching, we discovered [shuimowang’s WidgetCanvas](https://github.com/shuimowang/WidgetCanvas), an independent Windows widget project that started a few months earlier. They use HTML; we use Adaptive Cards. Great minds think alike!
