# Widget Canvas

Windows widgets worth turning back on. Put a timer, a train itinerary or a live status check on your Windows 11 desktop or in **Win+W**. Your widgets keep working when you close the chat.

**Paste one line into an agent that can run tools on your Windows PC:**

```text
Read https://shanselman.github.io/WidgetCanvas/SKILL.md and make and open a 25-minute focus timer with a reminder to stretch.
```

Replace the timer with your own idea. Your agent checks for Widget Canvas, guides installation if needed, and opens a preview. Choose **Add to desktop**. If your agent can only send files, double-click the `.widgetcanvas` attachment instead.

## Try something personal

| Ask for… | Connect this source in the app |
| --- | --- |
| “Is GitHub down? Show me the current status in big type.” | [GitHub Status](https://www.githubstatus.com/api/v2/status.json) · `status.description` |
| “How many magnitude 2.5+ earthquakes have there been in the last 24 hours?” | [USGS](https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson) · `metadata.count` |
| “Show me the current geomagnetic storm level, from G0 to G5.” | [NOAA Space Weather](https://services.swpc.noaa.gov/products/noaa-scales.json) · `0.G.Scale` |
| “Show me the temperature in Portland in °F.” | [Open-Meteo](https://api.open-meteo.com/v1/forecast?latitude=45.52&longitude=-122.68&current=temperature_2m&temperature_unit=fahrenheit) · `current.temperature_2m` |

For live widgets, **Source** is where you connect an address. Keep private URLs and credentials out of prompts and shared files. Use **Export** to give a friend the design without your connection.

**[Copy a prompt](https://shanselman.github.io/WidgetCanvas/) · [Gallery](https://shanselman.github.io/WidgetCanvas/examples/) · [12 widget ideas](https://shanselman.github.io/WidgetCanvas/examples/#ideas)**

[Download Widget Canvas](https://shanselman.github.io/WidgetCanvas/#install) for Windows 11 x64 or ARM64. Double-click the signed `.msixbundle` and choose **Install**. No Developer Mode or separate runtime installs.

## Just widgets, no news

Press **Win+W** and open **Settings** (the gear). You can hide the news feed and keep your pinned widgets.

- **Newer Windows 11:** Under **Dashboards**, turn off **Discover** (Microsoft Start Feed).
- **Older Windows 11:** Choose **Show or hide feeds** and turn off **My Feed**.

For developers: [Build and authoring guide](docs/guide.md) · [Designer](https://shanselman.github.io/WidgetCanvas/designer/) · [Schema](schema/widget.schema.json) · [Signing and releases](docs/signing.md)
