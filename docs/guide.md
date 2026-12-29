# Widget Canvas guide

Ask Copilot for a widget, import an existing [Adaptive Card](https://adaptivecards.microsoft.com/), or edit the JSON yourself. Float it on the Windows 11 desktop or pin it to **Win+W**. Both surfaces use the same card design. Widget Canvas handles data, state and positioning without a running AI session or a new executable per prompt.

**[Get Widget Canvas](https://widgetcanvas.net/#install) · [Examples](https://widgetcanvas.net/examples/) · [Designer](https://widgetcanvas.net/designer/) · [Portable SKILL.md](https://widgetcanvas.net/SKILL.md) · [llms.txt](https://widgetcanvas.net/llms.txt)**

## Start with a card

In **My widgets**, scroll through the gallery or use the alphabetical **Jump to** menu to skip to a category without hiding the others. The first three sections are **Astronomy**, **Maps and cameras**, and **Desktop Classics**. Search and **Saved** filter all categories together. Each heading shows the number of matches, and empty sections disappear from both the gallery and the menu.

Select a new card to preview and name it. **Library only** saves it without opening a window. **Add to desktop** saves and opens it. **Cancel** leaves your library alone. **Design your own** opens the web designer.

Select **Saved** to see just your own cards. Closing or hiding a widget brings back **+**. Select the card to put the same widget back on the desktop with its settings intact. **On desktop** means it's already open. Use **…** for **Hide**, **Rename**, **Export**, **Source** or **Settings** where applicable. Choose **Add another from template** only if you want a separate copy without the saved connection.

The [web gallery](https://widgetcanvas.net/examples/) and designer use the same catalog as the Windows app. Search and category filters work locally. **Saved** on the web remembers only bookmarked template IDs in that browser; it doesn't read or sync your Windows library. Previews use sample data and never read your devices.

The Windows gallery works offline. Public feed checkboxes start unchecked. For example, **Maps and cameras → Hello, INSAT!** shows India from orbit. Its sample uses simulated clouds over Natural Earth coastlines, not an observation. Check the IMD Mausam feed in the app gallery, or paste its URL in **Source** after downloading the design, to refresh from the [INSAT infrared image](https://mausam.imd.gov.in/Satellite/3Dasiasec_ir1.jpg). **Latest image** opens the original full frame in your browser. [Science widgets](science.md) use their own optional providers in **Settings**.

Under **This PC**, **CPU + RAM** uses two gauges and never queries the GPU. **CPU + GPU + RAM** adds a graphics meter. The gallery uses samples; selecting either card measures this PC locally. CPU is the busy fraction over a one-second interval. RAM shows physical memory in use. GPU is the busiest engine across adapters, summing processes on the same engine. If Windows or the driver provides no usable counters, the card reports **GPU unavailable**. No readings are exported or sent to a network service.

**Copilot Sessions** shows which GitHub Copilot app and CLI sessions need you. See [how to use it](copilot-sessions.md) and [what it reads](copilot-sessions.md#what-it-reads).

### Desktop Classics

In **My widgets**, scroll to **Desktop Classics**. Select a card to try its controls before you choose **Add to desktop**. The web gallery shows still images. The interactive versions need a Windows build with this category and run on the desktop, not Win+W.

Standalone gadgets float without a window frame. Drag the artwork to move them. Hover for close, resize and options, or right-click for the menu. On both music players these controls appear inside the card. Grouping a gadget with another widget restores the shared window and headers.

Tap **Clock** to change faces or **Calendar** to browse months. Both use local time. **CPU Meter** uses simulated loads in the preview and measures CPU and RAM locally only while on the desktop. In **Picture Puzzle**, slide a neighboring tile, use the arrow keys to move the gap, or select the gap to reset. **Slide Show** plays three built-in postcards without reading your files.

**Now Playing** and **Modern Player** follow Windows' active media session. Both have **Repeat** and **Mute**. Modern Player also lets you seek on supported tracks. Right-click the player or open **…** for **Choose audio files** and **Follow Windows media**. Closing the widget stops its local queue, not another app. File paths, artwork and track details are not saved or exported.

Repeat uses the media app's own control when possible. For seekable tracks without native repeat, the widget jumps back to the start just before the track ends. This stops when you change tracks or close the widget that started the loop. Mute targets the app in the Windows volume mixer, never the whole PC. Browser audio can be shared across tabs. If Windows reports several matching outputs, choose one from the mute menu. For local files, repeat loops the selected queue and mute affects just that player.

**Weather**, **Currency** and **Feed Headlines** use sample data. You can switch units and forecasts, convert an amount and turn the page without any network connection. Reopening a widget starts a fresh view. The saved design does not include the current puzzle or clock face.

## Use any agent

Start with the [one-line examples](../README.md). A tool-enabled agent on Windows can check for the app and open the `.widgetcanvas` file it creates. Select **Add to desktop** to keep it, or **Library only** to save without floating it. When Windows asks, choose Widget Canvas as the handler. An agent without local tools can attach a file for you to double-click. For text-only chats, choose **Paste widget** in the app.

The app and homepage build **Copy prompt for my agent** from the same [prompt and example](../site/prompt.json). Edit the request before copying it. If your agent can't browse, use **Copy full guide** (under **…** in the app) to include the bundled [skill](../site/SKILL.md). Older builds have only **Copy prompt for AI**, which copies the full guide.

**Import file** accepts standalone Adaptive Card JSON or full version 2 widgets. Reusing an ID creates a separate copy in the app. **Export** saves the design and runtime options as `.widgetcanvas` (plain UTF-8 JSON) or `.json`. It leaves the address out by default and never transfers credentials, permissions, live data, placement or timer state. Review the design, labels, links and coordinates before sharing.

For a connected JSON, map, RSS or status widget using an approved [gallery](https://widgetcanvas.net/examples/) feed, **Export** offers **Include public feed from …**. Check it only if everyone receiving the file can see the full URL. The app matches the exact address, including any fixed query, and widget kind against the gallery entries marked `portable` in the installed build. Custom endpoints, added parameters, authenticated sources and glucose feeds are not eligible.

Opening or pasting a file with `publicFeed` shows the actual host and address alongside an offline sample. Check **Connect to … after import** to use it. Otherwise the widget stays in sample mode, and you can use **Source** later. Both choices start unchecked each time. The offer is not saved with the design; older app versions may require a design-only export.

Use **… → Install agent skills** to add the bundled authoring and arrangement guides to your personal `.copilot\skills`, `.claude\skills` or `.agents\skills` folder. This is optional, does not overwrite existing files, and requires no network request. Restart your agent after installation. To remove them, delete only the installed `widget-canvas` and `arrange-windows-widgets` folders.

## Install on Windows 11

Download the `.msixbundle` from the [latest signed release](https://github.com/shanselman/WidgetCanvas/releases/latest), double-click it and select **Install**. Windows chooses x64 or ARM64. The app includes .NET, the Windows App SDK and the C++ runtime. No Developer Mode or certificate setup is needed.

If you used the unsigned preview, export your widgets before removing it. The signed app has a different publisher and separate storage. Open the exported files, reconnect sources and pin the widgets again. See [setup notes](../site/INSTALL.txt).

## Build from source

Open the repository root in Copilot. On a Windows 11 development machine with Developer Mode, .NET 11 SDK and .NET 10 runtime, Windows SDK, WinApp CLI, Node 22+ and PowerShell 7.2+, run once:

```powershell
.\scripts\Setup.ps1
```

This builds the helper and registers one local development package, **Widget Canvas**. Node runs the shared example builder at build time only; the installed app needs neither Node nor npm. Setup does not install a certificate or enable startup at login. Keep the development build in place. Use **Start > Widget Canvas** to reopen it. Rebuilding or re-registering a development package can stop active windows and remove test pins. Do not run setup for every card. The original package identity and storage location are unchanged. Version 1 layouts convert to Adaptive Cards on read and persist on the next save, retaining widget IDs, timers, groups and connection permissions.

In a new Copilot conversation in this folder, try:

> Make a Blood Sugar widget with my Glucose source. Show mg/dL, trend, reading time and a six-hour sparkline. Put it in the upper right of my second monitor, behind apps.

> Make it narrower and remove the chart grid. Group it with a four-minute tea timer.

> Check my site's HTTP status and show when you last checked. Put that widget above my other windows.

> Make a map of downtown Portland with an Open in Maps button. Let me choose the static image source locally.

`copilot skill list` should include **make-windows-widget** and **arrange-windows-widgets**. These are project skills, not global installs. You can also name the skill explicitly in your prompt. The model is only involved in authoring; sample data never represents a live check.

## Bring your own Adaptive Card

Choose **Import file** and open [the sample train card](../examples/cards/departure.json). Name it, check the offline preview, then select **Add to desktop**. This file has ordinary Adaptive Card JSON, including nested columns. It doesn't need a Widget Canvas wrapper. Alternatively:

```powershell
$w = '.\scripts\Widget.ps1'
& $w Preview -Path .\examples\cards\departure.json
& $w Import -Path .\examples\cards\departure.json -Id train -Title 'My train'
$json = (& $w Export -Id train -CardOnly) -join "`n"
Set-Content -NoNewline .\train.local.json -Value $json
```

`Import` creates a new ID, never overwrites one. `Export -CardOnly` emits the card template, not the runtime settings, current data or credentials. Both export forms use compact JSON if indentation would exceed the 64K-character import limit, and fail if the encoded design still cannot fit. Join the output lines as shown before using `Set-Content -NoNewline`: this preserves formatting without adding a final newline at that limit. To edit a saved widget or use a data source, export the **full** widget, edit `card`, then `Apply` it. The [version 2 configuration](../schema/widget.schema.json) supplies identity and runtime settings outside the card. For example, [the timer](../examples/timer.json) defines the duration and a card with standard TextBlock and Action.Execute elements.

**Compatibility:** the shared profile supports Adaptive Cards 1.0–1.5 with TextBlock, Container, ColumnSet, Column, FactSet, Image (catalog PNG, inline PNG or approved snapshot), and top-level Action.OpenUrl (fixed public HTTPS links) or Action.Execute (enabled runtime verbs). Use 1.5 for new designs. There are no arbitrary scripts, remote image loads, input forms, or dynamic link destinations. Imports are for self-contained cards, not arbitrary apps, a full implementation of every Teams extension, or an A2UI message stream. Use `Test` and `Preview` before applying changes.

For artwork, choose a [gallery PNG](https://widgetcanvas.net/art/index.json) in the designer and copy its URL. For example, use `"url":"https://widgetcanvas.net/art/cascades.png"` for an `Image`. Starting in 0.3, the native app resolves these exact URLs from packaged resources, including offline, and keeps the URL when exporting. The designer can also add your own small PNG directly to the file without uploading it. See [image credits](ideas.md#credits). To publish new catalog art, add a lowercase, hyphenated PNG of at most 45,000 bytes under `site\art` and release the matching host.

Use standard `${name}` bindings in text, titles, fact values and image alt text. Canvas supplies `title` and optional `caption`. Conditional elements use `"$when": "${showDetails}"` (not Small), `showImage`, `canRefresh`, `canStart` or `running`. The runtime handles named fields only, not arbitrary template expressions.

| Source | Additional bindings and actions |
| --- | --- |
| `glucose` | `${value}`, `${time}`, `${trend}`, `${range}` and an Image with `"url":"${image}"`. Always show the value and time. |
| `timer` | `${remaining}` and `${startLabel}`. Use `start`, `pause` and `reset` verbs. |
| `status`, `json` | `${value}` and `${time}`. Add `${image}` for an optional `chart`. |
| `rss` | `${value}` for the first plain-text headline, `${time}` for the check time. |
| `map` | `${image}` and `${caption}` with `Action.OpenUrl` bound to `${mapUrl}`. |
| `science` | `${value}`, `${detail}` and `${time}` in visible TextBlocks, plus an optional `${image}`. See [science topics and locations](science.md). |
| `system` | `${value}` for utilization, `${time}` for memory and sample time, `${image}` for the meters. Start from [system.json](../examples/system.json) and set `chart` to `cpu-ram` or `cpu-gpu-ram`. Measurements run only on Windows. |
| `copilot` | None. The desktop shows a live list instead of the card. Start from [copilot.json](../examples/copilot.json). Desktop only. |
| `everyday` or `json` with `plan` | Keep `${value}` and `${time}` visible. `${detail}` and `${image}` explain the answer. See the [12 everyday plans and report formats](everyday.md). |
| Any connected source | `refresh` verb, normally gated by `${canRefresh}`. |

### Zoom in on a snapshot

To show just the upper-right quarter of a camera, satellite or map image, add this property beside `kind: "map"` in a version 2 widget:

```json
"imageView": { "zoom": 2, "centerX": 0.75, "centerY": 0.25 }
```

`zoom` is a factor from 1 (the full image) to 16. Both centers default to `0.5`. Measure `centerX` from the left and `centerY` from the top, each from 0 to 1. The crop shifts inward at the edges to keep the frame full. For example, `{"zoom": 2}` selects the middle half of the width and height.

The host crops the original pixels before resizing each `${image}` for the desktop or Win+W. The designer and offline preview use the sample image, which may have different landmarks. Use images no larger than 4096 pixels on either side. Small still shows the caption and map link. The view never changes the source URL, coordinates or map link. Omit `imageView` when sharing with Widget Canvas 0.4.0 or earlier.

### Live graphics

In v0.2 or later, add `chart` to the outer widget and an `Image` with `"url":"${image}"`, `"size":"Stretch"`, `"altText":"${caption}"` and `"$when":"${showImage}"` to the card. Supply a caption and always show `${value}` and `${time}` as text, including at Small. These are ordinary Adaptive Card images rendered locally, not scripts or hosted charts.

For `json`, choose `sparkline` (numeric observations), `battery` (0–100), `aqi` (US AQI bands), `storm` (integer 0–5) or `checks` (exact match against a required `healthyValue`, e.g. `All Systems Operational`). For `status`, `checks` treats HTTP 2xx as healthy. Tall ticks are healthy, short ticks are other responses, purple stubs mark failed requests, and dim dots are unfilled slots.

Sparklines and ticks keep up to 32 observations, newest on the right. Each active desktop view and Board pin collects its own history in memory. These are checks, not fixed time intervals or a historical SLA. Reopening a view starts fresh; errors break the sparkline. Demonstration values are never mixed into connected charts.

## Connect a source

On a saved widget, choose **… → Source**, paste an HTTPS address and choose **Save**. For the glucose example use the full Nightscout v1 `entries.json` address, not the home page. Use an address without existing date filters or `count`. The app adds the time window and explicit count. The supplied name, e.g. `Glucose`, labels a local connection on that widget. **Don't paste the feed into a recipe, command line or AI prompt.**

| Kind | Behavior |
| --- | --- |
| `glucose` | Latest valid `sgv`, supplied direction, local reading time, and a time-proportional line with breaks for gaps longer than ten minutes. Defaults to six hours. Readings at least 15 minutes old are marked stale when rendered. Missing data is not interpolated. |
| `timer` | Start, pause, resume and reset. The deadline survives sleep and app restarts. A running Board card shows its end time, not a continuously ticking display. No background alarm. |
| `status` | GET the configured address and show the HTTP response code. Network failures and timeouts are different from HTTP error responses. Redirects are not followed. |
| `map` | A periodically refreshed map or camera image, caption and Bing Maps link. Optional `sampleImage` is a catalog or inline PNG, never a feed URL. Credit the provider in the caption. Board snapshots over 45,000 bytes fall back to the caption and link. |
| `rss` | The first plain-text RSS item or Atom entry title (up to 300 characters). No HTML, linked images, dynamic navigation or external entities. Only fixed HTTPS actions in the template can open a site. |
| `json` | Read [one short scalar](#json-fields-and-private-sensors) from objects or arrays. Public values may appear on Win+W. Bearer connections are desktop only. |
| `note` | A static Adaptive Card. No data connection. |
| `classic` | One visible [Desktop Classics](#desktop-classics) gallery image identifies a built-in desktop layout. Keep the image URL and omit actions, sources and locations. Changing the kind to `note` makes the artwork static. |
| `science` | Local calculations or opt-in public providers with a topic-specific refresh interval. Configure the observing site in **Settings**. |
| `system` | Local measurements approximately every three seconds on the desktop and every 15 seconds on an active Board pin. No source address. |
| `copilot` | GitHub Copilot sessions on this PC, checked about once a second. Desktop only. No source address. |
| `everyday` | Offline calculations from editable settings, or desktop-only device snapshots. The mouse position is read only on **Locate**. |

Active status widgets refresh approximately once a minute; science widgets use their [topic's interval](science.md) and other active feeds refresh approximately every five minutes, with backoff after failures. Requests time out after ten seconds. Body downloads are limited to 1 MiB. Windows controls Board activation and caching, so check the timestamp. This is a glanceable display, not a medical alarm or treatment tool.

The app encrypts addresses for the current Windows user. Titles, captions, coordinates, recipe options, placement and timer state are **not** secret. Scripted `Test`, `Preview` and `Apply` validate but discard `publicFeed`; they never connect to the offered URL. Scripted `Export` includes only the recipe. A duplicate starts with no connection. Changing the source label or selected JSON field clears the connection. A failed live request never switches to demo data. **Disconnect** deliberately returns the widget to sample mode.

Real glucose stays off Win+W unless you also check **Also share readings with Windows Widgets**. Windows may cache cards or show them on other surfaces. Revoking permission requests replacement of existing cards, not erasure of all Windows caches. Remove the pin if necessary. Configure only data you want visible on the selected surface.

### JSON fields and private sensors

Array selectors, bearer connections and route formats require a newer build than the signed 0.3.1 release.

`field` selects one string, number or boolean (up to 80 characters), not a list. Use up to eight dot-separated segments and 100 characters total. On an object, `0` names a property; on an array, it selects the first item. Use decimal indexes without leading zeros. Arrays are limited to 1,024 items. `[key=value]` selects exactly one object by a case-sensitive string match. Every item must have that text key. Keys allow word characters and hyphens; match values also allow dots. Missing or duplicate fields, no match, multiple matches, invalid indexes, nulls and non-scalars show an error. No wildcards, expressions or sorting.

| Synthetic response | Widget settings | Result |
| --- | --- | --- |
| `{"state":"21.5"}` | `field: "state"` | Home Assistant sensor: `21.5` |
| `[{"entity_id":"sensor.rivian_battery","state":"78"}]` | `field: "[entity_id=sensor.rivian_battery].state"`, `chart: "battery"` | `78` on a 0–100 gauge. Use `${value}%` for the label. |
| `{"routes":[{"summary":{"travelTimeInSeconds":1401}}]}` | `field: "routes.0.summary.travelTimeInSeconds"`, `format: "durationSeconds"` | First route: `24 min`. Whole non-negative seconds round up to minutes. No chart with this format. |

**Home Assistant:** Open the [sensor card](https://widgetcanvas.net/examples/home-assistant-sensor.widgetcanvas), give it a name and choose **Add to desktop**. Use the [single-entity state endpoint](https://developers.home-assistant.io/docs/api/rest/) `https://your-host/api/states/<entity_id>` with `field: "state"` rather than downloading all states. Use a trusted HTTPS address, not a dashboard URL. For example, the [Rivian charge card](https://widgetcanvas.net/examples/rivian-charge.widgetcanvas) expects a battery percentage, not a Rivian login. Choose an existing sensor and verify its units. Authenticated `unknown` or `unavailable` states show as missing readings. A field selector, including an entity ID, is part of the exported recipe; keep private identifiers in the local address instead.

In **Source**, check **Use a bearer token (desktop only)** before saving a private JSON connection. Enter the complete trusted HTTPS read endpoint and token in their separate masked fields locally, never in a URL, prompt, command, or widget. Use the least privilege available: a Home Assistant token can have more permissions than this app needs. Canvas only sends GET with a Bearer header to that endpoint, without cookies or redirects. It cannot control devices, sign in or renew credentials. The address and token are encrypted together for the current Windows user. To replace either, re-enter both; switching to public mode requires a new address. **Disconnect** removes the saved connection, not the token at its issuer. Authenticated readings never go to Win+W; the title and ID can still appear in its picker.

**Traffic and travel time:** In **Source**, enter the HTTPS URL of an authorized routing feed, not a street address or camera URL. The [TomTom route summary](https://docs.tomtom.com/routing-api/documentation/tomtom-maps/v1/calculate-route) illustrates these fields. Widget Canvas does not plan routes or add traffic information. Use a source that already factors in traffic. Keep any route and credentials out of shared files.

- [Traffic ETA](https://widgetcanvas.net/examples/route-eta.widgetcanvas) uses `routes.0.summary.arrivalTime` and `format: "arrivalTime"`. The provider supplies an ISO 8601 timestamp with `Z` or an offset, e.g. `2030-07-12T17:30:00-07:00`. Missing offsets and already-past timestamps at check time yield an error.
- [Estimated arrival](https://widgetcanvas.net/examples/route-arrival.widgetcanvas) uses `format: "arrivalFromSeconds"` when only travel seconds are available. It assumes departure at the last check, not a continuously moving departure.
- [Travel time](https://widgetcanvas.net/examples/route-duration.widgetcanvas) shows the duration without a clock time. For all three cards, `${time}` means when the app checked. Both arrival formats use your PC’s local time and include the date for a different local day.

## Arrange and pin

Select **+** on a saved card or choose **… → Float**. Except for standalone [Desktop Classics](#desktop-classics) and [Copilot Sessions](copilot-sessions.md), floating widgets and groups use frosted glass by default. The glass follows your Windows theme and stays visible when you switch to another app. For a solid background, turn off **Settings → Accessibility → Visual effects → Transparency effects** in Windows.

Drag the top header or resize the edges. Open **…** to see the selected window mode: **Normal window**, **Always on top** or **Behind apps**. Copilot Sessions on its own offers **Pin on top** and **Keep behind apps** instead. **Lock position and size** is a separate checkbox. These settings affect the entire window, including all grouped widgets.

Use **Group with** to combine widgets, **Move up** or **Move down** to reorder them, or **Ungroup this widget** to give just that card its own window. Ungrouping restores each widget's previous height. Groups saved before individual heights were recorded use the default height for each widget. **Hide widget** keeps the card in the library. Closing the library keeps visible cards running; **Quit Canvas** closes the desktop windows and saves their layout. Windows can independently activate the Board provider.

For the Board: **Win+W > Add widgets > Widget Canvas > My Widget > Add widget**, then choose a saved card and **Save**. Repeat for another pin. Use **… > Customize Widget** to change a binding. **Medium** shows a compact sparkline or map, **Large** gives it more room, and **Small** omits the image. If Windows doesn't offer actions in a signed-out context, use an authenticated Board session. A desktop widget and any pins bound to the same ID share state. Unpinning doesn't delete the recipe.

**Behind apps** uses normal Windows z-order. It is not wallpaper embedding; Win+D can hide the window. No Explorer modifications. Display 1 is primary; remaining displays sort by work area left-to-right, then top-to-bottom. Missing displays fall back to the primary work area during placement.

## Use the scripts directly

```powershell
$w = '.\scripts\Widget.ps1'
& $w List
& $w New -Kind timer -Id stretch -Title 'Stretch break' -Path .\stretch.local.json
# Edit seconds, card.body or card.actions. Never include a private address.
& $w Test    -Path .\stretch.local.json
& $w Preview -Path .\stretch.local.json
& $w Apply   -Path .\stretch.local.json
& $w Group   -Id stretch -Target blood-sugar
& $w Place   -Id stretch -Monitor 2 -Right -Y 20 -Width 360 -Height 560
& $w Behind  -Id stretch
& $w Lock    -Id stretch
& $w Board
```

To edit a saved widget, use ``$json = (& $w Export -Id stretch) -join "`n"`` and then `Set-Content -NoNewline .\stretch.local.json -Value $json`. Reapplying the same ID preserves state and placement; changing seconds resets a timer. `Apply -LibraryOnly` saves without creating a new desktop placement. `Duplicate -Id stretch -Target walk -Title Walk` creates independent state. Other operations: `Open`, `Show`, `Hide`, `Up`, `Down`, `Unlock`, `Detach`, `Normal`, `Top`. `Place` accepts `-X` instead of `-Right`; offsets and dimensions are device-independent pixels.

See [the schema](../schema/widget.schema.json) and [starter widgets](../examples). The C# validator used by both the app and scripts enforces the shared profile and action restrictions. A new layout needs only JSON; a new data source or behavior needs runtime support.

## Windows integration and verification

`src\WidgetCore` binds one Adaptive Card to a snapshot of shared local data. On the desktop, `AdaptiveCardView` uses [Microsoft's WinUI 3 renderer](https://learn.microsoft.com/en-us/adaptive-cards/sdk/rendering-cards/winui-3/getting-started) and dispatches supported actions. Window management stays separate. In Win+W the packaged `IWidgetProvider` / `IWidgetProvider2` COM server sends a size-aware template and data for Windows to render. `src\WidgetTool` connects PowerShell to the same validator and atomic per-user store. State is under the package's `LocalState`, not this folder.

**Other apps' widgets:** the [public WidgetManager](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.windows.widgets.providers.widgetmanager) lists the calling provider's instances. [Dev Home's dashboard](https://github.com/microsoft/devhome/blob/main/tools/Dashboard/DevHome.Dashboard/DevHome.Dashboard.csproj) references extra WinRT metadata. The public Widgets 2.7.2 package examined here contains provider APIs, not `Microsoft.Windows.Widgets.Hosts` or `WidgetCatalog`. Importing a card file does not import another app's installed pin or its data provider.

```powershell
dotnet test .\tests\WidgetCore.Tests
Get-ChildItem .\examples\*.json | ForEach-Object { Test-Json -Path $_.FullName -SchemaFile .\schema\widget.schema.json }
```

For an end-to-end check use synthetic data. Pin the glucose, map and timer samples. Check the sparkline and timestamp, map caption and link in Medium and Large, then pause the timer from the Board and resume from the desktop. Reopen the provider, customize, cancel, resize and remove the test pin. The desktop timer should remain. Change a caption, then try an unsupported card element; the bad edit must leave the working card intact.

Manual checks still needed on each target setup: drag across monitors with different scaling, unplug a display, and restart; the cards should remain reachable. Toggle light, dark and high-contrast modes and check keyboard access. Test real endpoints only after local setup; verify source-specific permissions, timing, map attribution and how the installed Board handles cached data.

## Build the GitHub Pages site

Run `node .\scripts\build-site.mjs` (Node 22+ and PowerShell 7.2+; no npm install) to generate self-contained pages in `artifacts\pages`. The build checks designer time zones against .NET. Without `WIDGET_RELEASE` the local download links open the latest release page. Serve that folder locally or open its `index.html`. The designer uses an approximate, non-executing browser preview of the supported profile. Native validation remains authoritative. There are no analytics, hosted AI calls or backend services.

The [Pages workflow](../.github/workflows/pages.yml) builds on pushes to `main` and after successful version-tag builds. It resolves the latest stable release and links to its installer and checksum. It copies the public [skill](../site/SKILL.md), [schema](../schema/widget.schema.json) and gallery examples, not the workspace or local package data. Keep the site and release URLs in sync if deploying a fork. See [signing and releases](signing.md).
