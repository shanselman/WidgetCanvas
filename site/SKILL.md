---
name: widget-canvas
description: Make, explain, or revise a Widget Canvas widget for the Windows 11 desktop and Win+W. Produce portable JSON with an Adaptive Card, not an app or a script.
---

# Make a Windows widget

Use this guide with any AI. No repository, plugin, API key or code execution is required.

**Request:** Make a 25-minute focus timer called Deep work. Add a short reminder to silence notifications. Make it readable at Medium size.

Replace that example with the user's actual request. For a creation request, return **one JSON object only**, without Markdown fences or commentary. If file output is available, name it `<id>.widgetcanvas` (UTF-8 JSON). Otherwise the user can copy the JSON into **Widget Canvas → Paste widget**. For a revision, keep the ID and working settings unless asked to change them.

## Contract

Use version **2** (number) outside, Adaptive Card **"1.5"** (string) inside. Start from this working example:

```json
{
  "version": 2,
  "id": "deep-work",
  "title": "Deep work",
  "kind": "timer",
  "seconds": 1500,
  "card": {
    "type": "AdaptiveCard",
    "version": "1.5",
    "body": [
      {"type":"TextBlock","text":"${remaining}","size":"ExtraLarge","weight":"Bolder","wrap":true},
      {"type":"TextBlock","text":"Silence notifications","isSubtle":true,"wrap":true}
    ],
    "actions": [
      {"type":"Action.Execute","title":"${startLabel}","verb":"start","$when":"${canStart}","style":"positive"},
      {"type":"Action.Execute","title":"Pause","verb":"pause","$when":"${running}"},
      {"type":"Action.Execute","title":"Reset","verb":"reset","$when":"${showDetails}"}
    ]
  }
}
```

- Required: `version`, `id` (lowercase letter then letters, digits or hyphens, up to 48 characters), `title` (1–64 characters), `kind`, `card`. Optional `caption` (up to 160 characters). No other fields except those below. Use plain text. Title and sample-data labels are supplied by the host.
- Choose **one kind**. A source is a short local label (1–48 characters), never an address. Never request or include credentials, private URLs, personal readings or live data. Users configure feeds in the Windows app under **Source**. No HTTP requests or tools are needed to create a widget.
- `note`: static text, facts or columns. `timer`: `seconds` from 1 to 86400. Always show `${remaining}` in a visible TextBlock. Keep the three timer actions above.
- `status`: set `source` to e.g. `Website`. Display `${value}` (HTTP status) and `${time}` (last check).
- `json`: set `source` and `field` (a dot-separated path such as `current.temperature`, up to eight segments, one short scalar). Display `${value}` and `${time}`. No arbitrary queries or multiple live metrics.
- `glucose`: set `source` to `Glucose`, `hours` to 1–24 (default 6), `grid` to true or false. Always show `${value}` and `${time}` in unconditional TextBlocks. Use `${trend}` and `${range}` for direction and chart description. Add `{"type":"Image","url":"${image}","size":"Stretch","altText":"${range}","$when":"${showImage}"}` for the sparkline. This is a display, not a medical alarm. The user connects a Nightscout entries feed locally; Board sharing is opt-in.
- `map`: include `source`, public `latitude` and `longitude` numbers and a `caption` for attribution. Use an Image as above with `${caption}` as alt text, a visible `${caption}` TextBlock and `{"type":"Action.OpenUrl","title":"Open in Maps","url":"${mapUrl}"}`. The user supplies a permitted static image source locally.
- `${title}` and a supplied `${caption}` are available to all kinds. `${value}` already includes units for glucose. Connected feeds may add `{"type":"Action.Execute","title":"Refresh","verb":"refresh","$when":"${canRefresh}"}`. No other execute verbs.

## Layout

Use `TextBlock`, `Container` with `items`, `ColumnSet` with `columns` of `Column` with `items`, `FactSet` with `facts` (`title` and `value`), or `Image` (approved `${image}` or small inline base64 PNG). Keep primary information first. Use short lines, `wrap`, `size`, `weight`, `spacing`, `separator`, `isSubtle`, `color` and `horizontalAlignment`. Design for one narrow column. Use `"$when":"${showDetails}"` to omit secondary items at Small. `showImage` is available at Medium and Large. Actions go in the card's top-level `actions` array. `Action.OpenUrl` takes only a fixed public HTTPS link or the map binding above.

No remote images, HTML, scripts, inputs, embedded links in text, hidden actions, arbitrary expressions, invented variables, new data providers or automatic installation. Max 128 elements, 5 actions, 65,536 characters. If essential behavior is unsupported, explain that limitation instead of fabricating data. If the user asks for a static Adaptive Card alone, the `card` object without runtime bindings also works.

## Use the result

For setup questions: open the file or paste JSON, check the sample preview, add it to the library, then choose **Float**. For the Windows Board use **Win+W → Add widgets → Widget Canvas → My Widget**, select the saved widget and Save. A running timer shows its finish time on the Board. Placement and grouping are local window settings, not JSON properties.

Designer: https://shanselman.github.io/WidgetCanvas/designer/
Schema: https://shanselman.github.io/WidgetCanvas/schema.json
Examples: https://shanselman.github.io/WidgetCanvas/examples/
