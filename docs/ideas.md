# A dozen widgets to try

Start with `Read https://shanselman.github.io/WidgetCanvas/SKILL.md and make and open…` followed by your idea. A tool-enabled agent can create the file on Windows. For live data, choose **Source** in Widget Canvas and supply a permitted HTTPS address locally. Check the service's terms and attribution requirements.

## One public source, one useful number

| Finish the prompt with… | Source and kind |
| --- | --- |
| **1.** “a Portland temperature widget with °F and Weather by Open-Meteo in the caption.” | [Weather](https://api.open-meteo.com/v1/forecast?latitude=45.52&longitude=-122.68&current=temperature_2m&temperature_unit=fahrenheit) · JSON `current.temperature_2m` · [noncommercial usage terms](https://open-meteo.com/en/terms) |
| **2.** “a modeled air quality reading for Portland, credited to CAMS and Open-Meteo.” | [Air quality](https://air-quality-api.open-meteo.com/v1/air-quality?latitude=45.52&longitude=-122.68&current=us_aqi) · JSON `current.us_aqi` · [attribution](https://open-meteo.com/en/docs/air-quality-api) |
| **3.** “an aurora watch showing NOAA's G-scale storm level. Explain that 0 is quiet and 5 is extreme.” | [NOAA scales](https://services.swpc.noaa.gov/products/noaa-scales.json) · JSON `0.G.Scale` · a storm indicator, not a visibility forecast |
| **4.** “a count of magnitude 2.5+ earthquakes worldwide in the past day, credited to USGS.” | [USGS GeoJSON](https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson) · JSON `metadata.count` |
| **5.** “a USD to EUR reference rate with Frankfurter in the caption.” | [Frankfurter](https://api.frankfurter.dev/v2/rate/USD/EUR) · JSON `rate` |
| **6.** “a GitHub service status widget with a button to open the incident history.” | [GitHub Status](https://www.githubstatus.com/api/v2/status.json) · JSON `status.description` · [history](https://www.githubstatus.com/history) |
| **7.** “a connection check that shows the HTTP response code and the last check time.” | [Connectivity check](https://connectivitycheck.gstatic.com/generate_204) · status · 204 is expected; other results are clues, not proof of an outage |
| **8.** “a NOAA Atlantic tropical outlook snapshot with Miami as the map location and a link to the forecast.” | [NHC image](https://www.nhc.noaa.gov/xgtwo/two_atl_2d0.png) · map · [forecast](https://www.nhc.noaa.gov/gtwo.php?basin=atlc) · image size varies; the Board may show only the link and caption |

`${time}` on a JSON widget means the time Widget Canvas checked the feed, not necessarily the time the source changed. Network previews are samples.

## Ideas that need more than a single JSON value

These work as shortcuts today. The live integrations below are ideas, not shipping features.

9. **Movie night.** Start with a leave-by timer and [Showtimes](https://www.fandango.com/movietimes) button. Live local screenings would need a licensed listing feed, array selection and local time formatting.
10. **Commute.** Start with a city map. A [traffic-aware travel time](https://docs.tomtom.com/routing-api/documentation/tomtom-maps/v1/calculate-route) needs authorized routing data and support for route arrays. Don't share home or work coordinates.
11. **Rivian charge.** A read-only [Home Assistant](https://developers.home-assistant.io/docs/api/rest/) widget could show the charge sensor from the [unofficial Rivian integration](https://github.com/bretterer/home-assistant-rivian) and its actual update time. This needs local authenticated connections. Never put a token in a widget or expose the car's controls.
12. **One headline you chose.** A timer or note can link to a publication today. Showing the latest entry from [NPR's feed](https://feeds.npr.org/1001/rss.xml) would need RSS parsing and headline selection.
