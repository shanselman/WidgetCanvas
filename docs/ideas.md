# Widgets to try

The [gallery](https://widgetcanvas.net/examples/) has ready-to-open files and one-line prompts. Open a file, choose **Add to desktop**, then use **Copy feed URL** and paste the address into **Source** in Widget Canvas. Previews use illustrations and synthetic data. The website never fetches feeds. Check each provider's terms and attribution requirements.

## Public feeds

| Ask for… | Source and kind |
| --- | --- |
| **1.** “a Portland temperature widget with °F and Weather by Open-Meteo in the caption.” | [Weather](https://api.open-meteo.com/v1/forecast?latitude=45.52&longitude=-122.68&current=temperature_2m&temperature_unit=fahrenheit) · JSON `current.temperature_2m` · [noncommercial usage terms](https://open-meteo.com/en/terms) |
| **2.** “a modeled air quality reading for Portland, credited to CAMS and Open-Meteo.” | [Air quality](https://air-quality-api.open-meteo.com/v1/air-quality?latitude=45.52&longitude=-122.68&current=us_aqi) · JSON `current.us_aqi` · [attribution](https://open-meteo.com/en/docs/air-quality-api) |
| **3.** “an aurora watch showing NOAA's G-scale storm level. Explain that 0 is quiet and 5 is extreme.” | [NOAA scales](https://services.swpc.noaa.gov/products/noaa-scales.json) · JSON `0.G.Scale` · a storm indicator, not a visibility forecast |
| **4.** “a count of magnitude 2.5+ earthquakes worldwide in the past day, credited to USGS.” | [USGS GeoJSON](https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson) · JSON `metadata.count` |
| **5.** “a USD to EUR reference rate with Frankfurter in the caption.” | [Frankfurter](https://api.frankfurter.dev/v2/rate/USD/EUR) · JSON `rate` |
| **6.** “a GitHub service status widget with a button to open the incident history.” | [GitHub Status](https://www.githubstatus.com/api/v2/status.json) · JSON `status.description` · [history](https://www.githubstatus.com/history) |
| **7.** “a connection check that shows the HTTP response code and the last check time.” | [Connectivity check](https://connectivitycheck.gstatic.com/generate_204) · status · 204 is expected; other results are clues, not proof of an outage |
| **8.** “a NOAA Atlantic tropical outlook snapshot with Miami as the map location and a link to the forecast.” | [NHC image](https://www.nhc.noaa.gov/xgtwo/two_atl_2d0.png) · map · [forecast](https://www.nhc.noaa.gov/gtwo.php?basin=atlc) · image size varies; the Board may show only the link and caption |
| **9.** “the northern lights forecast over the Arctic.” | [NOAA SWPC](https://services.swpc.noaa.gov/images/animations/ovation/north/latest.jpg) · map · the latest forecast image, not an observation or a promise of visibility |
| **10.** “the I-5 camera at Pine Street in Seattle.” | [WSDOT](https://images.wsdot.wa.gov/nw/005vc16607.jpg) · map · periodically refreshed still image, not video or a route ETA |
| **11.** “one headline, without a scrolling feed.” | [NPR](https://feeds.npr.org/1001/rss.xml) · rss · first plain-text item title and a fixed link to the publisher |
| **12.** “Alaska AS 1, Washington to Seattle.” | [FlightStats](https://www.flightstats.com/v2/flight-tracker/AS/1) opens live status, times and gates. The card itself reads [SEA temperature](https://api.open-meteo.com/v1/forecast?latitude=47.45&longitude=-122.31&current=temperature_2m&temperature_unit=fahrenheit) from Open-Meteo, not airline data. |
| **13.** “Earth from orbit.” | [NOAA NESDIS STAR](https://cdn.star.nesdis.noaa.gov/GOES19/ABI/FD/GEOCOLOR/678x678.jpg) · GOES East full-disk image. The preview is a reduced-size sample, not the current sky. |

For the Moon, sky charts, tides and other location-aware examples, see [Science widgets](science.md).

`${time}` on a JSON widget means the time Widget Canvas checked the feed, not necessarily the time the source changed. Network previews are samples.

## Question-first examples

Checked December 15, 2026 with the desktop client's request limits: HTTPS, no redirects or custom headers, 10 seconds, 1 MiB. Website fixtures are synthetic, not a cache of publisher content. Active cards check approximately every five minutes per open view; additional pins make separate requests.

- **Did WSL ship?** [WSL releases](https://widgetcanvas.net/examples/wsl-release.widgetcanvas) reads the first title from [Microsoft’s Atom feed](https://github.com/microsoft/WSL/releases.atom) (200, `application/atom+xml`, 319,495 bytes). This **includes previews**. It does not detect a change since yesterday or compare with the version installed on your PC. Use [Release notes](https://github.com/microsoft/WSL/releases) to check the channel. The [stable-release API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) returned 403 without GitHub’s [required User-Agent](https://docs.github.com/en/rest/using-the-rest-api/getting-started-with-the-rest-api#user-agent); the card does not poll it.
- **What’s the latest xkcd called?** [Latest xkcd](https://widgetcanvas.net/examples/xkcd-today.widgetcanvas) reads `title` from [the official metadata](https://xkcd.com/info.0.json) (200, `application/json`, 447 bytes). No image, transcript or publication schedule is assumed. Titles beyond the host's 80-character limit are unavailable. [Randall Munroe / xkcd](https://xkcd.com/) · [JSON documentation](https://xkcd.com/json.html) · [CC BY-NC 2.5 and commercial use](https://xkcd.com/license.html). Use the publisher’s terms for reuse.
- **Is it daytime on the ISS?** [ISS daylight](https://widgetcanvas.net/examples/iss-daylight.widgetcanvas) shows the `visibility` string from [Where the ISS at?](https://api.wheretheiss.at/v1/satellites/25544?units=kilometers) (200, `application/json`, 313 bytes). This describes sunlight at the station, not a pass over your location. The [provider](https://wheretheiss.at/w/developer) allows roughly one request per second. Don't repeatedly refresh or create many copies.

The gallery uses fictional values for titles and example readings. Before connecting, Windows uses its built-in sample for each widget kind. Missing, malformed and unavailable feeds are not successful checks.

## A timer and bring-your-own-source widgets

- [Movie night](https://widgetcanvas.net/examples/movie-night.widgetcanvas) pairs a 30-minute timer with a [showtimes](https://www.fandango.com/movietimes) shortcut. It doesn't look up local screenings.
- [Rivian charge](https://widgetcanvas.net/examples/rivian-charge.widgetcanvas) shows a segmented gauge from a read-only JSON percentage such as `{"state":"78"}`. Connect an existing Home Assistant sensor in [Source](guide.md#json-fields-and-private-sensors), not a Rivian login. Never publish a private sensor or put tokens in a widget.
- [Travel time](https://widgetcanvas.net/examples/route-duration.widgetcanvas) reads `routes.0.summary.travelTimeInSeconds` from a routing feed you supply and rounds up to minutes. [Estimated arrival](https://widgetcanvas.net/examples/route-arrival.widgetcanvas) shows when you'd arrive if you left at check time. Only a provider with traffic-adjusted travel times can account for congestion.
- [Traffic ETA](https://widgetcanvas.net/examples/route-eta.widgetcanvas) uses `routes.0.summary.arrivalTime` directly. It requires the provider’s timestamp with a UTC offset, not a duration or a camera image.
- [Home Assistant sensor](https://widgetcanvas.net/examples/home-assistant-sensor.widgetcanvas) reads one `state`. Enter the address and token separately in [Source](guide.md#json-fields-and-private-sensors), not in the file. Change the widget name to the sensor’s name before importing.

## Credits

The R1T photograph is [Rivian R1T Front/Side View](https://www.flickr.com/photos/dalangalma/52417313595/) by Benjamin Hollis, via [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Rivian_R1T_Front_Side_View_(52417313595).jpg), licensed under [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/). Cropped, resized and converted to a reduced-color PNG for the card. Keep the photo credit and license with the image when sharing.

The gallery's illustrated maps use public-domain [Natural Earth](https://www.naturalearthdata.com/) coastlines. The earthquake count is live after setup; the world graphic is decorative, not an epicenter plot. A connected snapshot replaces its sample illustration. For limits and history behavior, see [Live graphics](guide.md#live-graphics).
