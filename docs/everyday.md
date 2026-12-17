# Everyday widgets

In a build with **Everyday**, choose that category in Widget Canvas, select a card, then **Add to desktop**. Open the saved tile’s menu for **Settings** (editable plans) or **Source** (reports). The [web gallery](https://widgetcanvas.net/examples/#everyday) has illustrated samples and downloads, not live data. Web designer changes take effect in Windows.

All twelve use the same [Adaptive Card](../examples/everyday.json). Small shows the answer and context; larger sizes add an explanation and a locally drawn diagram. The [catalog](../site/everyday.json) supplies the other defaults. `node .\scripts\build-site.mjs` writes the complete designs to `artifacts\pages\examples\daily-*.widgetcanvas`. The installed app does not need a web page, an AI session or a running build script.

**Settings** edits the `plan` object without requiring JSON. Use 24-hour `HH:mm` times. For daily schedules enter one change per line, for example `06:00, 3`. For dinner enter one dish per line, such as `Potatoes, 55`. Settings, labels, coordinates, field selectors and IDs travel with exported designs. Use public values, not home addresses, secrets or private project names. The device readings, connected URL and credentials do not travel. Changing a report plan disconnects its source.

## Five local calculations

Schedules repeat daily. Laundry, dinner and pool use the PC’s local clock. Calculation cards update about once a minute (sun: five minutes). Windows controls Win+W activation and caching; do not rely on these displays as alarms.

| Widget | What to change and how to read it |
| --- | --- |
| **Can I call now?** `call` | Set `first` and `second` to `{ "name": "Seattle", "timeZone": "America/Los_Angeles", "start": "08:00", "end": "17:00" }` and a second city. Use IANA zones and distinct times. Overnight hours work. The line marks now, shaded hours use each city’s clock, and the shared axis uses the first zone. Light/dark backgrounds denote 06:00–18:00 vs night, not astronomical daylight. Compares the next 48 real hours across daylight-saving changes. No calendar or availability check. |
| **Sun on my desk** `sun` | Set `site` to a public city name, latitude, longitude and IANA time zone. `bearing` is the outward window direction clockwise from north (0–359°), `halfAngle` its tolerance on each side (1–90°). The gold region marks possible exposure from the science engine’s solar altitude and azimuth, sampled every five minutes. Shows the current or next interval today, not clouds or obstructions. |
| **Cheapest laundry** `laundry` | Set `minutes` (1–720) and `centsPerKwh`, e.g. `[{ "at":"00:00", "value":9 }, { "at":"07:00", "value":24 }, { "at":"21:00", "value":9 }]`. Daily rates are whole cents/kWh (0–10000). The widget compares the entire cycle for every start minute in the next 24 hours; ties choose the earliest start. Assumes uniform power draw. No dynamic utility prices. |
| **Dinner conductor** `dinner` | Set `serve` and 1–5 `dishes` with `name` and total `minutes` (1–720). The bars work backward from the next serving time. The headline is the next start, or serving time when all starts have passed. No timers, food safety checks or alarms. |
| **Lane finder** `pool` | Set `lanes` (1–16) and `schedule`, e.g. `[{ "at":"00:00", "value":0 }, { "at":"06:00", "value":3 }, { "at":"18:00", "value":0 }]`. Each value is the scheduled lap-lane count, not current occupancy. Both this and laundry require 1–24 changes in increasing order starting at midnight. |

## Three Windows device cards

These stay off Win+W. The gallery and import previews use synthetic device data. Measurements begin only on the desktop.

- **Recording runway** `runway`: choose a local fixed `drive` letter, `mbps` (1–10000) and `reserveGB` (0–100000). Every 30 seconds Windows reports available bytes, without opening files. The estimate divides usable bits by bitrate, using decimal GB and megabits/second. Compare half and double the bitrate. Reserved space is not allocated, and real variable-bitrate files can differ.
- **Where’s my mouse?** `mouse`: select **Locate in 2 seconds** (keyboard activation works) and move the pointer. Windows samples its position once against the monitor rectangles. The marker clears after eight seconds. No continuous polling, screenshots or position history.
- **Soundcheck** `sound`: Windows Core Audio reports default communications capture and playback endpoint names and mute state every five seconds. “Unknown” is not “unmuted.” Apps can override these defaults. No stream, recording, level monitoring or mute controls.

## Four read-only JSON reports

These are `kind: "json"` with a `plan`. They start disconnected with synthetic data. Supply your own authorized **HTTPS GET** endpoint in **Source**; [existing local connection rules](guide.md#json-fields-and-private-sensors) apply. Use read-only permissions. Refresh is normally every five minutes, with backoff on failure. A check timestamp is not a measurement timestamp. The examples below are synthetic. Replace timestamps before trying a live service. Use an adapter if your provider has a different shape; there is no discovery or account integration.

**Did the build get heavier?** `build` · desktop only · `field: "marginMB"`. The source computes **budget minus size** in decimal MB. Set `budgetMB` to the same positive budget as the report (default 100). Negative means over budget. This is one latest report, never a history inferred from polls.

```json
{ "marginMB": 8.2 }
```

**How’s the print?** `print` · desktop only · `field: "finishAt"`, `format: "arrivalTime"`. Use a future ISO 8601 printer estimate with `Z` or an explicit offset. Windows shows that instant in local time and includes a date for another day. Missing or expired estimates are unavailable; the card never guesses from progress or controls the printer.

```json
{ "finishAt": "2030-07-12T19:42:00-07:00" }
```

**Flake finder** `flakes` · desktop only · `field: "runs"`. Supply 1–32 distinct runs oldest first, each with exactly these fields. `id` is unique text, `test` must match the plan, `retries` (0–1000) and `lostSeconds` (0–86400; zero when no retries) are integers. The report provides total time lost per run. Each tick represents one run, not one fetch.

```json
{ "runs": [
  { "id": "a", "test": "Checkout", "retries": 1, "lostSeconds": 47 },
  { "id": "b", "test": "Checkout", "retries": 3, "lostSeconds": 141 }
] }
```

**Can I dock?** `docks` · `field: "station"`. Verify a participating service’s station, set its public `stationId` and display `name`, and supply exactly the fields below. `id` must match. `reportedAt` is the station observation with UTC offset. A future timestamp, an observation older than ten minutes at check time, or inconsistent counts won't produce a free-dock estimate. `capacity` (1–200) must equal free + occupied + disabled. Disabled slots are not usable. `returning: false` shows **Returns closed**. A snapshot does not guarantee a slot. Use only public data on Win+W; bearer connections stay desktop-only.

```json
{ "station": {
  "id": "sample-library", "reportedAt": "2026-06-10T16:16:00Z", "returning": true,
  "capacity": 18, "free": 6, "occupied": 10, "disabled": 2
} }
```
