# Widget Canvas

Ask Copilot for a widget, import an existing [Adaptive Card](https://adaptivecards.microsoft.com/), or edit the JSON yourself. Float it on the Windows 11 desktop or pin it to **Win+W**. Both surfaces use the same card design. Widget Canvas handles data, state and positioning without a running AI session or a new executable per prompt.

**[Get Widget Canvas](https://shanselman.github.io/WidgetCanvas/#install) · [Examples](https://shanselman.github.io/WidgetCanvas/examples/) · [Designer](https://shanselman.github.io/WidgetCanvas/designer/) · [Portable SKILL.md](https://shanselman.github.io/WidgetCanvas/SKILL.md) · [llms.txt](https://shanselman.github.io/WidgetCanvas/llms.txt)**

## Use any agent

Try this in any chat that can read a URL:

> Read https://shanselman.github.io/WidgetCanvas/SKILL.md and make me a 25-minute focus timer called Deep work with Start, Pause and Reset. Return only the JSON.

If your agent can't browse, use **Copy prompt for AI** in the app or on the website. The full prompt includes all instructions. Paste the JSON into **Paste widget** or the [browser designer](https://shanselman.github.io/WidgetCanvas/designer/). Neither preview connects to your feeds. Open a `.widgetcanvas` file to see the same native preview, then select **Add to library** and **Float**. When Windows asks, choose Widget Canvas as the handler.

**Import file** accepts standalone Adaptive Card JSON or full version 2 widgets. Reusing an ID creates a separate copy in the app. **Export** saves the design and runtime options as `.widgetcanvas` (plain UTF-8 JSON) or `.json`. It never includes the configured connection, permissions, live data, placement or timer state. Review the design, labels, links and coordinates before sharing.

Use **… → Install agent skills** to add the bundled authoring and arrangement guides to your personal `.copilot\skills`, `.claude\skills` or `.agents\skills` folder. This is optional, does not overwrite existing files, and requires no network request. Restart your agent after installation. To remove them, delete only the installed `widget-canvas` and `arrange-windows-widgets` folders.

## Windows preview

The [unsigned x64 ZIP](https://shanselman.github.io/WidgetCanvas/WidgetCanvas-win-x64.zip) requires **Windows 11 Developer Mode**, the [Microsoft Visual C++ v14 x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe) and the Windows App Runtime framework. The ZIP includes .NET and the Microsoft-signed x64 framework package. Follow [INSTALL.txt](site/INSTALL.txt) to register the extracted app without installing a development certificate. This is not a Store installer. No checkout or compiler is needed.

## Build from source

Open this folder in Copilot. On a Windows 11 development machine with Developer Mode, .NET 11 SDK and .NET 10 runtime, Windows SDK, WinApp CLI and PowerShell 7.2+, run once:

```powershell
.\scripts\Setup.ps1
```

This builds the helper and registers one local development package, **Widget Canvas**. It does not install a certificate or enable startup at login. Keep the development build in place. Use **Start > Widget Canvas** to reopen it. Rebuilding or re-registering a development package can stop active windows and remove test pins. Do not run setup for every card. The original package identity and storage location are unchanged. Version 1 layouts convert to Adaptive Cards on read and persist on the next save, retaining widget IDs, timers, groups and connection permissions.

In a new Copilot conversation in this folder, try:

> Make a Blood Sugar widget with my Glucose source. Show mg/dL, trend, reading time and a six-hour sparkline. Put it in the upper right of my second monitor, behind apps.

> Make it narrower and remove the chart grid. Group it with a four-minute tea timer.

> Check my site's HTTP status and show when you last checked. Put that widget above my other windows.

> Make a map of downtown Portland with an Open in Maps button. Let me choose the static image source locally.

`copilot skill list` should include **make-windows-widget** and **arrange-windows-widgets**. These are project skills, not global installs. You can also name the skill explicitly in your prompt. The model is only involved in authoring; sample data never represents a live check.

## Bring your own Adaptive Card

Choose **Import file** and open [the sample train card](examples/cards/departure.json). Name it, check the offline preview, select **Add to library**, then **Float**. This file has ordinary Adaptive Card JSON, including nested columns. It doesn't need a Widget Canvas wrapper. Alternatively:

```powershell
$w = '.\scripts\Widget.ps1'
& $w Preview -Path .\examples\cards\departure.json
& $w Import -Path .\examples\cards\departure.json -Id train -Title 'My train'
& $w Export -Id train -CardOnly | Set-Content .\train.local.json
```

`Import` creates a new ID, never overwrites one. `Export -CardOnly` emits the card template, not the runtime settings, current data or credentials. To edit a saved widget or use a data source, export the **full** widget, edit `card`, then `Apply` it. The [version 2 configuration](schema/widget.schema.json) supplies identity and runtime settings outside the card. For example, [the timer](examples/timer.json) defines the duration and a card with standard TextBlock and Action.Execute elements.

**Compatibility:** the shared profile supports Adaptive Cards 1.0–1.5 with TextBlock, Container, ColumnSet, Column, FactSet, Image (inline PNG or approved snapshot), and top-level Action.OpenUrl (fixed public HTTPS links) or Action.Execute (enabled runtime verbs). Use 1.5 for new designs. There are no arbitrary scripts, remote image loads, input forms, or dynamic link destinations. Imports are for self-contained cards, not arbitrary apps, a full implementation of every Teams extension, or an A2UI message stream. Use `Test` and `Preview` before applying changes.

Use standard `${name}` bindings in text, titles, fact values and image alt text. Canvas supplies `title` and optional `caption`. Conditional elements use `"$when": "${showDetails}"` (not Small), `showImage`, `canRefresh`, `canStart` or `running`. The runtime handles named fields only, not arbitrary template expressions.

| Source | Additional bindings and actions |
| --- | --- |
| `glucose` | `${value}`, `${time}`, `${trend}`, `${range}` and an Image with `"url":"${image}"`. Always show the value and time. |
| `timer` | `${remaining}` and `${startLabel}`. Use `start`, `pause` and `reset` verbs. |
| `status`, `json` | `${value}` and `${time}`. |
| `map` | `${image}` and `${caption}` with `Action.OpenUrl` bound to `${mapUrl}`. |
| Any connected source | `refresh` verb, normally gated by `${canRefresh}`. |

## Connect a source

In the library select **Source** beside the widget, paste an HTTPS address and choose **Save**. For the glucose example use the full Nightscout v1 `entries.json` address, not the home page. Use an address without existing date filters or `count`. The app adds the time window and explicit count. The supplied name, e.g. `Glucose`, labels a local connection on that widget. **Don't paste the feed into a recipe, command line or AI prompt.**

| Kind | Behavior |
| --- | --- |
| `glucose` | Latest valid `sgv`, supplied direction, local reading time, and a time-proportional line with breaks for gaps longer than ten minutes. Defaults to six hours. Readings at least 15 minutes old are marked stale when rendered. Missing data is not interpolated. |
| `timer` | Start, pause, resume and reset. The deadline survives sleep and app restarts. A running Board card shows its end time, not a continuously ticking display. No background alarm. |
| `status` | GET the configured address and show the HTTP response code. Network failures and timeouts are different from HTTP error responses. Redirects are not followed. |
| `map` | A static image, caption and Bing Maps link. The sample is a schematic, not a live map. Supply a permitted image URL for the location and put attribution in the caption. Board snapshots over 45,000 bytes fall back to the caption and link. |
| `json` | Read one short scalar such as `current.temperature` from a JSON object. Use public, non-sensitive metrics only. |
| `note` | A static Adaptive Card. No data connection. |

Active status widgets refresh approximately once a minute; other active feeds refresh approximately every five minutes, with backoff after failures. Requests time out after ten seconds. Body downloads are limited to 1 MiB. Windows controls Board activation and caching, so check the timestamp. This is a glanceable display, not a medical alarm or treatment tool.

The app encrypts addresses for the current Windows user. Titles, captions, coordinates, recipe options, placement and timer state are **not** secret. `Export` includes only the recipe. A duplicate starts with no private connection. Changing the source label or selected JSON field clears the connection. A failed live request never switches to demo data. **Disconnect** deliberately returns the widget to sample mode.

Real glucose stays off Win+W unless you also check **Also share readings with Windows Widgets**. Windows may cache cards or show them on other surfaces. Revoking permission requests replacement of existing cards, not erasure of all Windows caches. Remove the pin if necessary. Configure only data you want visible on the selected surface.

## Arrange and pin

Choose **Float** in the library. Drag the top header, resize the edges, or use **…** for **Always on top**, **Behind apps**, **Lock position**, **Group with**, **Detach**, or **Hide widget**. A group is one movable window. Closing the library keeps visible cards running; **Quit Canvas** closes the desktop windows and saves their layout. Windows can independently activate the Board provider.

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

Use `Export -Id stretch | Set-Content .\stretch.local.json` with the same `& $w` prefix to edit a saved widget. Reapplying the same ID preserves state and placement; changing seconds resets a timer. `Apply -LibraryOnly` saves without creating a new desktop placement. `Duplicate -Id stretch -Target walk -Title Walk` creates independent state. Other operations: `Open`, `Show`, `Hide`, `Up`, `Down`, `Unlock`, `Detach`, `Normal`, `Top`. `Place` accepts `-X` instead of `-Right`; offsets and dimensions are device-independent pixels.

See [the schema](schema/widget.schema.json) and [starter widgets](examples). The C# validator used by both the app and scripts enforces the shared profile and action restrictions. A new layout needs only JSON; a new data source or behavior needs runtime support.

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

Run `node .\scripts\build-site.mjs` (Node 22+; no npm install) to generate self-contained pages in `artifacts\pages`. Run `.\scripts\Build-Download.ps1` on Windows with the .NET 11 SDK to add the Release x64 archive and checksum. Serve that folder locally or open its `index.html`. The designer uses an approximate, non-executing browser preview of the supported profile. Native validation remains authoritative. There are no analytics, hosted AI calls or backend services.

The [Pages workflow](.github/workflows/pages.yml) builds and deploys on pushes to `main`. It copies the public [skill](site/SKILL.md), [schema](schema/widget.schema.json) and an explicit list of synthetic examples. It does not publish the workspace or local package data. Keep the site URL in `site\SKILL.md`, `site\llms.txt`, the app and website in sync if deploying a fork.
