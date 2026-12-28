# Feature Specification: EV route & range planner

**Feature Branch**: `003-route-planner`

**Created**: 2026-12-28

**Status**: Implemented (phases 1-3: range plan, charging stops, planner page) — phase 4 (self-calibration) planned

**Input**: User description: "Zou het ook mogelijk zijn om een soort van routeplanner te maken
specifiek met de eigen EV in gedachte (verbruik / rijstijl), een die rekening houdt met het weer, de
wind tegen of mee en ook weet waar er eventueel geladen kan worden AC / DC met op een grote rit
uiteraard DC."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - "Haal ik het?" for a planned trip (Priority: P1)

The owner enters an origin, a destination and a departure time for one vehicle. The dashboard
fetches a route with an elevation profile, looks up the forecast temperature and wind along that
route at the time the car passes each point, applies the vehicle's **own measured consumption**
(per speed and temperature bucket, falling back to the EV profile), and answers with the expected
energy use, the state of charge on arrival and a per-leg breakdown.

**Why this priority**: This is the core value and it needs no charging-station data: it turns the
existing trip history into a prediction for a trip that has not happened yet. Without it, all later
phases have nothing to plan with.

**Independent Test**: `POST /api/vehicles/{vin}/plan` with two coordinates returns a route distance,
an energy figure and an arrival SOC; a headwind or a climb raises the energy figure, a warm tailwind
lowers it.

**Acceptance Scenarios**:

1. **Given** a vehicle with at least 10 measured trips, **When** the owner plans a 100 km route at
   20 °C without wind, **Then** the predicted consumption is within ±10% of the measured average for
   the speeds on that route.
2. **Given** the same route with 25 km/h headwind, **When** the plan is calculated, **Then** the
   predicted energy is 10-35% higher than without wind and the response says which legs were affected.
3. **Given** a route with 400 m of climbing, **When** the plan is calculated, **Then** the climb is
   accounted for and the descent recovers only part of it.
4. **Given** a start SOC of 60% and a route that needs more, **When** the plan is calculated,
   **Then** the plan is marked infeasible and names the first leg where the reserve is breached.
5. **Given** no route provider is reachable, **When** the owner plans a trip, **Then** the API
   answers with a clear `routing_unavailable` error and does not invent a distance.

---

### User Story 2 - Charging stops on a long trip (Priority: P2)

For a trip that cannot be driven on one charge, the planner chooses DC fast-charging stops along the
route, uses the vehicle's own measured charging curve to estimate the time per stop, respects a
configurable arrival reserve, and prefers fewer/shorter stops (time-optimal) with an option for the
cheapest acceptable stop.

**Why this priority**: Long trips are exactly where a planner earns its keep, but it depends on the
range simulation from US1 and on external charge-point data.

**Independent Test**: A 700 km route with a 64 kWh battery yields at least one DC stop, the arrival
SOC is at or above the reserve, and the total time equals driving time plus charging time.

**Acceptance Scenarios**:

1. **Given** a route longer than the usable range, **When** the plan runs, **Then** each stop is a DC
   charger of at least the configured minimum power and each charging step stays within the measured
   curve for that vehicle.
2. **Given** two feasible stop sets, **When** the plan runs, **Then** the option with the lowest total
   time is chosen and both are reported as alternatives.
3. **Given** no charge point within reach before the reserve is breached, **When** the plan runs,
   **Then** the API reports an explicit gap with the distance to the nearest charger in each direction.

---

### User Story 3 - Planner page in the dashboard (Priority: P3)

The owner plans a trip from the UI: a form, the route on the existing OpenStreetMap layer, a SOC
chart per leg, the charging table and warnings — in all five UI languages, with the same look as the
other pages and without a second map provider.

**Why this priority**: The API is already usable with curl or Home Assistant, so this is about
usability, not capability.

**Independent Test**: Open `/planner`, enter two addresses or coordinates, press Plan and see the
route, the SOC curve and the warnings; reload the page and the last plan is still there.

**Acceptance Scenarios**:

1. **Given** a plan was calculated, **When** the page renders, **Then** the SOC never drops below the
   reserve line without a red warning.
2. **Given** the UI language is German, **When** the page renders, **Then** all labels and warnings
   come from the `.po` catalogs.

---

### User Story 4 - Self-calibrating model (Priority: P4)

The planner learns from the stored trips: aerodynamic drag, rolling resistance, the driver's style
factor and the temperature coefficient are fitted from the trip history (with historical weather
backfilled per trip) instead of being fixed constants.

**Why this priority**: It improves accuracy over time but is not needed to ship a useful planner.

**Independent Test**: With 200 trips of varied weather, the fitted model beats the fixed-constant
model on a hold-out set of trips.

**Acceptance Scenarios**:

1. **Given** enough trips with wind data, **When** the fit runs, **Then** the fitted CdA and mass are
   physically plausible and the reported error on a hold-out set decreases.

---

### Edge Cases

- Vehicle is not electric, or has no EV profile: the planner refuses with `not_an_ev`.
- No trips measured yet: the model falls back to the preset reference consumption and labels the
  plan `estimated_from_reference`.
- Departure time beyond the forecast horizon (16 days): the plan is calculated without weather and
  says so.
- Wind forecast stronger than the driving speed: the aero term is clamped instead of producing
  negative or exploding energy.
- Route longer than the provider limit (6 000 km / 50 waypoints): refused with a validation error.
- Route provider returns no elevation (e.g. a plain OSRM): elevation is treated as unknown and the
  plan says elevation was not available.
- Database locked: the API answers `locked` (same as the other endpoints).
- Route cache hit within the TTL: no second call to the provider (quota protection).
- Coordinates exactly equal: refused (no route).
- Car drives above 130 km/h for a long stretch: the model warns that consumption grows quadratically.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The system MUST plan a route between an origin, a destination and up to 5 waypoints
  for one VIN and return distance, duration, energy, arrival SOC and a per-leg breakdown.
- **FR-002**: The system MUST use the vehicle's measured efficiency per speed bucket when at least
  one bucket exists, and MUST fall back to the EV profile reference consumption otherwise.
- **FR-003**: The system MUST take the elevation profile into account: climbing costs
  `m·g·Δh / η`, descending recovers only a configurable fraction (default 55%).
- **FR-004**: The system MUST take the forecast temperature along the route at the passing time into
  account, using the measured temperature buckets when available and a documented fallback curve
  otherwise.
- **FR-005**: The system MUST take wind along the route into account as a headwind/tailwind component
  on the aerodynamic part of the consumption, based on the wind direction and the bearing of each leg.
- **FR-006**: The system MUST charge climate and auxiliary consumption per hour of driving.
- **FR-007**: The system MUST report infeasibility against a configurable arrival reserve instead of
  silently returning a negative SOC.
- **FR-008**: The system MUST label every plan with the model quality (`measured`, `mixed`,
  `estimated_from_reference`) and with the weather/elevation availability.
- **FR-009**: The system MUST refuse to plan for a vehicle that is not electric.
- **FR-010**: The system MUST cache route results for a short TTL so repeated plans do not exhaust a
  provider quota, and MUST expose the configured provider state.
- **FR-011**: The system MUST work without any API key out of the box (keyless routing provider) and
  MUST support a keyed provider (OpenRouteService) as an alternative.
- **FR-012**: The system MUST NOT log coordinates at full precision (weather points are rounded to
  two decimals, like the ambient probe).
- **FR-013**: The system MUST keep the planner available when MQTT, Home Assistant or the weather
  probe are disabled or failing.
- **FR-014**: (US2) The system MUST select DC charge points of at least a configurable minimum power
  for legs that need charging, and AC only as a destination/manual option.
- **FR-015**: (US2) The system MUST estimate charging time from the vehicle's own measured charging
  curve, capped by the profile's maximum AC/DC power.
- **FR-016**: (US2) The system MUST optimise the stop set for total travel time and expose the
  rejected alternatives with their totals.
- **FR-017**: (US3) The UI MUST render the route on the existing OSM tile layer, the SOC curve, the
  stop table and the warnings, translated into all five UI languages.
- **FR-018**: (US4) The system MUST be able to fit drag, rolling resistance, style and temperature
  coefficients from the trip history and MUST fall back to the fixed constants when the fit is
  under-determined.

### Key Entities

- **RoutePlanRequest**: origin, destination, waypoints, departure time, start SOC, arrival reserve,
  climate on/off, optional mass/style overrides, optional provider override.
- **RoutePath**: provider-independent geometry (points with elevation), per-way segments (distance,
  duration, speed limit, road class, climb/descent, bearing) and totals.
- **RouteEnvironment**: per sampled point along the route the forecast temperature, wind speed and
  wind direction at the estimated passing time.
- **RoutePlan**: totals, per-leg energy and SOC, warnings, model quality and provider metadata.
- **ChargeStop** (US2): station, connector, power, arrival SOC, target SOC, minutes, price.
- **PlanningOptions**: provider, base URL, profile, API key, default reserve, mass, CdA, aux power,
  cache TTL.



## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A 400 km plan with a cached route returns in under 3 seconds; a cold plan in under 8
  seconds on a normal home connection.
- **SC-002**: For a repeated commute (same route, similar weather) the predicted energy is within
  ±10% of the measured energy on that trip.
- **SC-003**: Every calculation in the model and every provider parser is covered by offline tests;
  the suite never needs the internet.
- **SC-004**: No API key or full-precision coordinate appears in the logs or in the JSON response.
- **SC-005**: A fresh install can plan a route without any registration (keyless provider).
- **SC-006**: The planner keeps working (with a labelled degradation) when weather or elevation is
  unavailable, and never blocks a sync or a page render.

## Assumptions

- The host has outbound HTTPS; the planner is on-demand only and never polls.
- The user enters the origin/destination; the car's live position is used as a default suggestion,
  not as a silent input.
- Own measurements are available after ~10 trips; before that the preset reference is used and
  labelled as such.
- Mass is a constant per vehicle (default from the profile, overridable per request) — a loaded car
  is out of scope for phase 1.
- Charge-point data (US2) comes from crowd-sourced sources, so "charger exists and works" is a
  best-effort promise; the plan says where the data came from.
- Traffic is not modelled in phase 1; the provider's duration is used as-is.

