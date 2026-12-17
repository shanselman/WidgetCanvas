# Science widgets

In Windows, select a new card in **My widgets** to preview it, then choose **Add to desktop** or **Library only**. Use **Settings** on a saved science widget to change its location or data connection. No account, API key or device location permission is needed. The feature requires a build newer than 0.5.0.

The Windows gallery, [web gallery](https://widgetcanvas.net/examples/#science) and [designer](https://widgetcanvas.net/designer/?example=science-moon) group science cards under **Astronomy**, **Earth sciences** and **Almanac**. **Design your own** opens the designer, where all 19 are in the **Example** dropdown. The Overview page features **Hello, Luna!**, **What's overhead?** and **Day and night**. Gallery pictures are samples. Selecting an offline astronomy card in Windows calculates the current view before you add it.

The [Moon example](../examples/science.json) is the template for the entire collection. Use `kind: "science"` and change `topic` to any name below. Keep `${value}`, `${detail}` and `${time}` visible even at Small. The host draws `${image}` for larger sizes. Files contain neither a provider URL nor permission to connect.

## Choose a location

Redmond, Washington is the default. The exceptions are Seattle's tide station and an offshore point west of Washington for currents. To try a different sky, set these properties alongside `kind` in the recipe, or use **Observing location** in the designer:

```json
{
  "topic": "sky",
  "location": {
    "name": "Sydney",
    "latitude": -33.86,
    "longitude": 151.22,
    "timeZone": "Australia/Sydney"
  }
}
```

Use decimal degrees (north and east positive) and an [IANA time zone](https://www.iana.org/time-zones). Location names are labels, not geocoding queries. The zone controls civil dates, event times and daylight saving. Global values, such as the Moon's illuminated fraction, do not depend on your city. Times below the chart are in the selected zone with a UTC offset. On sourced cards these can be a model hour, catalog epoch or report time, not necessarily the current time.

**Locations are public.** The name, coordinates, time zone and optional station ID are saved and exported with the recipe. Windows can display or cache the card on Win+W. Use a nearby city rather than a private address. The web gallery and designer display fixed examples, not current readings. They don't contact the data providers.

## Calculated on this device

The clock and [Astronomy Engine](https://github.com/cosinekitty/astronomy) drive these views. Intervals are approximate while the widget is active.

| Topic | What it means | Update |
| --- | --- | --- |
| `moon` | Geocentric phase, illuminated fraction, days since new moon and next full moon. The dot marks progress from new to full to new. Primary phases are named within one degree of their exact angle. | 15 min |
| `sky` | Constellation at the zenith, bright stars, asterisms, the Moon and five naked-eye planets. North is up and east is left as when looking up. Above the horizon does not mean visible through daylight or clouds. | 5 min |
| `jupiter` | Light-time-adjusted positions of the Galilean moons projected on the sky plane. West is left. Symbol sizes are exaggerated. | 5 min |
| `planets` | Heliocentric longitudes with schematic orbit spacing, and the closest other planet to Earth. | 1 hour |
| `mars` | [Mars24](https://www.giss.nasa.gov/tools/mars24/help/algorithm.html) Mars sol date and mean solar time at the prime meridian, not a rover's mission sol. | 1 min |
| `meteors` | Next three approximate annual peaks by solar longitude, lunar illumination and the first radiant's maximum sampled altitude during darkness near local midnight. See the [AMS calendar](https://www.amsmeteors.org/calendar/) for annual forecasts. | 2 hours |
| `terminator` | Geometric daylight boundary, subsolar point and local solar altitude. The white marker is your site. A narrow band shows civil twilight down to 6° below the horizon. Refraction is excluded. | 5 min |
| `sun-path` | Solar altitude for the local civil day, sunrise, sunset and the daylight portion of golden hour below 6°. Missing horizon crossings are normal at high latitudes. | 5 min |
| `calendar` | Upcoming seasonal boundary, solar and lunar eclipses, Moon-Jupiter longitude conjunction and a close full moon (under 360,000 km). These are global events, not a local visibility forecast. | 3 hours |
| `light-time` | Approximate one-way light time between Earth and the Sun or other planets. | 1 hour |
| `sundial` | Direction and length of a one-meter vertical rod's shadow on level ground; shows next sunrise at night. | 1 min |
| `libration` | North-up lunar disk, longitude and latitude wobble, distance and apparent diameter. The line spans 14 days either side of now. | 1 hour |

## Optional public data

These seven topics start with labeled samples. Set the location first, then check the provider in **Settings** to connect. Editing coordinates, time zone or station clears that check, even before the first save. Unchecking it restores the sample. Failed requests show an error, not a simulated measurement. Editing the topic or location by script, duplicating or importing a file does not carry over consent. Provider choices are local to the saved entry. Responses are cached in memory per process. Downloads use HTTPS with no cookies, redirects or credentials and a 1 MiB limit per request.

| Topic | Source and interpretation | Update |
| --- | --- | --- |
| `voyager` | [NASA/JPL Horizons](https://ssd-api.jpl.nasa.gov/doc/horizons.html) receives spacecraft IDs and the UTC hour. Earth range in AU and one-way light time are ephemeris estimates, not spacecraft telemetry. | 6 hours |
| `iss` | [CelesTrak](https://celestrak.org/) receives only catalog ID 25544. [SGP.NET](https://github.com/parzivail/SGP.NET) propagates the elements locally. Looks ahead four days for a sunlit segment above 10° with the Sun below -6°. The approximate Earth shadow and orbital changes affect predictions; clouds are not modeled. The footer dates the elements. | 5 min, elements cached 150 min |
| `tides` | With a seven-digit `location.station`, [NOAA CO-OPS](https://api.tidesandcurrents.noaa.gov/api/prod/) receives that ID and dates. The station overrides coordinates. Current water level is observed relative to MLLW. Highs and lows are estimated from six-minute predictions. Seattle is `9447130`. Clear the station and use offshore coordinates for the global hourly model relative to mean sea level, including non-tidal effects. | 15 min |
| `earthquakes` | [USGS](https://earthquake.usgs.gov/earthquakes/feed/v1.0/geojson.php) global M2.5+ feed for the past day. The nearest epicenter is selected on device. Depths are relative to the event's reference datum. Not an alert. | 15 min |
| `solar` | [NOAA SWPC](https://www.swpc.noaa.gov/products/goes-solar-ultraviolet-imager-suvi) GOES SUVI 195 Å composite, reported spots in active regions (not the international sunspot number), latest reported flare peak and planetary Kp. The footer dates Kp. No location sent. | 15 min |
| `currents` | [Open-Meteo Marine](https://open-meteo.com/en/docs/marine-weather-api) receives offshore coordinates. Model estimates of surface temperature, current speed and the direction of flow. Land cells may not have data. | 1 hour |
| `rainfall` | [Open-Meteo](https://open-meteo.com/en/docs) receives coordinates, dates and zone. The chart compares 30 completed days of modeled rain to the matching [1991-2020 ERA5](https://open-meteo.com/en/docs/historical-weather-api) daily means. Weekly change is a local wet-season indicator, not a declaration of monsoon onset. | 6 hours |

The free Open-Meteo endpoints are for [non-commercial use](https://open-meteo.com/en/terms). Marine data use E.U. Copernicus Marine Service information ([currents](https://doi.org/10.48670/moi-00016), [sea surface](https://doi.org/10.48670/moi-00017)); rainfall uses Open-Meteo and modified Copernicus ERA5 data. See [data licenses](https://open-meteo.com/en/license). **Never use these cards for navigation or emergency decisions.**

## Artwork and references

The Moon uses the [NASA Scientific Visualization Studio CGI Moon Kit](https://science.nasa.gov/svs/cgi-moon-kit/) with an approximate illuminated limb, not a current photograph. Coastlines are from [Natural Earth](https://www.naturalearthdata.com/). The sky plot uses 557 stars and selected constellation paths from [d3-celestial](https://github.com/ofrohn/d3-celestial). See [third-party notices](../THIRD-PARTY-NOTICES.txt). Reference checks for [Moon phases](https://aa.usno.navy.mil/data/MoonPhases) and [solar events](https://aa.usno.navy.mil/data/RS_OneDay) use U.S. Naval Observatory times. No online services are required by the tests.
