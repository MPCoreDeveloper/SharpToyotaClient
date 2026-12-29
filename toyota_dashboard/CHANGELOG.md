# Changelog

## 1.8.1

- Support standalone HTTP Docker deployments: HSTS, CSP `upgrade-insecure-requests` and `Secure`
  UI preference cookies are only enabled on HTTPS requests.
- Trust `X-Forwarded-For` / `X-Forwarded-Proto` from loopback and private networks, keeping full
  hardening behind Home Assistant ingress and reverse proxies.
- Include `blazor.web.js` in published images again so interactive Blazor controls (including Save)
  work.

## 1.7.0

- Self-calibrating route model: the planner fits rolling resistance, drag area and heating power on your
  own trips (with historical weather backfilled) and labels those plans `calibrated`.
- A Route model card in Settings shows the fitted coefficients and the hold-out error, and can fit or
  remove the model.

## 1.6.0

- Route and range planner: a Planner page and `POST /api/vehicles/{vin}/plan` with the vehicle's own
  measured consumption, forecast wind and temperature, the elevation profile and reserved-aware SOC.
- DC charging stops on long trips from OpenStreetMap (keyless) and optionally Open Charge Map, with
  the charging time from the vehicle's own measured charging curve.

## 1.5.0

- Outside temperature from the weather providers (Open-Meteo, KNMI, Bright Sky, MET Norway,
  OpenWeatherMap) and from `toyota/<vin>/input/ambient_temperature`, published as a Home Assistant
  temperature sensor and in the JSON state dump as `ambientTemperatureC` / `ambientTemperatureUtc`.
- Automatic outside temperature in the dashboard itself, with a per-provider API-key store.

## 1.4.0

- Responsive cockpit UI with sticky desktop sidebar and mobile drawer.
- System, dark, light and high-contrast themes.
- English, Dutch, German, French and Spanish UI with browser-language detection and a cookie override.
- Complete secondary-text localization, including sync diagnostics, endpoints and reconnect states.

## 1.3.1

- Keep the per-trip map links inside the Home Assistant ingress prefix.

## 1.3.0

- Open the dashboard through Home Assistant ingress instead of a fixed host port.
- Honour `X-Forwarded-Prefix` and the legacy `X-Ingress-Path` header for Blazor links, redirects and
  SignalR.
- Add a `/healthz` watchdog and request the Supervisor MQTT service.
- Stop the app during Home Assistant backups (`backup: cold`) for a consistent SharpCoreDB file.
- Add English and Dutch option translations, app icon/logo and extended documentation.
- Use a dedicated `sharp-toyota-dashboard-addon` image for the Supervisor `/data` permissions; the
  main image stays non-root and Compose uses the named volume `toyota-data`.

## 1.2.0

- EV-first dashboard with charging-loss analytics, energy budget and MQTT JSON state dump.
- Toyota EV presets, per-VIN profile selection and charging curves.
- First Home Assistant app packaging.
