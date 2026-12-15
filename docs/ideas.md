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

`${time}` on a JSON widget means the time Widget Canvas checked the feed, not necessarily the time the source changed. Network previews are samples.

## A timer and a bring-your-own-source gauge

- [Movie night](https://widgetcanvas.net/examples/movie-night.widgetcanvas) pairs a 30-minute timer with a [showtimes](https://www.fandango.com/movietimes) shortcut. It doesn't look up local screenings.
- [Rivian charge](https://widgetcanvas.net/examples/rivian-charge.widgetcanvas) shows a segmented gauge from a read-only JSON percentage such as `{"state":78}`. It starts in sample mode. It does not connect to Rivian or sign in to Home Assistant. Use only a permitted, non-sensitive HTTPS source reachable by your PC. Do not publish a private sensor or put tokens in a widget.

## Credits

The R1T photograph is [Rivian R1T Front/Side View](https://www.flickr.com/photos/dalangalma/52417313595/) by Benjamin Hollis, via [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Rivian_R1T_Front_Side_View_(52417313595).jpg), licensed under [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/). Cropped, resized and converted to a reduced-color PNG for the card. Keep the photo credit and license with the image when sharing.

The gallery's illustrated maps use public-domain [Natural Earth](https://www.naturalearthdata.com/) coastlines. The earthquake count is live after setup; the world graphic is decorative, not an epicenter plot. A connected snapshot replaces its sample illustration. For limits and history behavior, see [Live graphics](guide.md#live-graphics).
