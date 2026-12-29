# 1. Inleiding

**SharpToyotaDashboard** is een zelf-gehost dashboard voor Toyota Connected Services, met de nadruk op
**elektrisch rijden**. Het leest de status van je auto via de MyToyota-API, slaat de geschiedenis
versleuteld op en maakt daar inzichten van die de officiële app niet geeft: kWh per rit, laadverlies,
energiebudget, laadcurves en een accuconditie-trend.

Deze handleiding gebruikt de **Toyota bZ4X** als voorbeeld. Het dashboard werkt met elke Toyota die
via de MyToyota/Connected Services-API bruikbare EV-data levert; het gekozen EV-profiel vult alleen slimme
defaults in (bruikbare accucapaciteit, referentieverbruik en maximum laadvermogen).

> **Kort samengevat.** Geen benzine- of verbruikscijfers uit de oude wereld, maar meten en rekenen met
> state of charge (SOC), accucapaciteit, laadtijden en werkelijke laadenergie. Daardoor zie je wat een
> rit kost, waar energie naartoe gaat en hoeveel je verliest tussen laadpaal en accu.

## 1.1 Voor wie

- EV-rijders die verder willen kijken dan SOC, range en een laadstatus.
- bZ4X-rijders die het werkelijke verbruik, de DC-laadcurve en het laadverlies willen volgen.
- Home Assistant-gebruikers die de auto als apparaat met sensoren en een volledige JSON-dump willen.
- Zelfhosters met een Raspberry Pi, NAS of kleine server en Docker/Compose.
- Developers die de onderliggende .NET-client en Blazor-dashboard willen uitbreiden.

## 1.2 Wat het wel en niet is

| Het is | Het is niet |
|--------|-------------|
| Een zelf-gehoste webapp in één container | Een routeplanner zoals ABRP |
| Een gemeten/berekende energieboekhouding op basis van SOC | Een uitlezing van de BMS met echte kWh-tellers |
| Een Home Assistant-apparaat via MQTT-discovery | Een officieel Toyota-product |
| Een dashboard voor één of meer voertuigen op één account | Een multi-tenant SaaS-platform |
| Een archief met versleutelde historie | Een vervanging van de MyToyota-app voor slot/toeter |

## 1.3 Status en disclaimer

Dit is een onafhankelijk communityproject. Het is **niet** verbonden aan, goedgekeurd door of
ondersteund door Toyota Motor Corporation. Toyota kan endpoints, limieten of velden wijzigen; gebruik
het dashboard binnen de voorwaarden van je Toyota-account en respecteer de rate limits. De auteurs zijn
niet verantwoordelijk voor schade, geblokkeerde accounts of onjuiste berekeningen.

# 2. Functies in één oogopslag

## 2.1 EV-first dashboard

- **Geen benzine/ICE-velden** in de gebruikersinterface, JSON-API, CSV-export of MQTT-discovery.
- Live SOC, range, laadstatus, resttijd, klimaat, slotstatus, deuren/ramen en locatie.
- Meerdere voertuigen op één account, elk met eigen historie, profiel en MQTT-apparaat.
- Optionele remote commands (slot, klimaat, `charge_now`) die standaard **uit** staan.

## 2.2 Energie en laden

| Functie | Wat je ziet |
|---------|-------------|
| Verbruik | kWh/100 km per periode, per maand en per rit |
| Laadsessies | SOC-start/eind, duur, accu-kWh, gemeten kWh, verlies, rendement, gemiddeld/piekvermogen, AC/DC, kosten |
| Laadverlies | Gemeten via een wallbox-counter of handmatige meterstand; anders eerlijk gelabeld als schatting |
| Energiebudget | Verdeling over rijden, klimaat, standby/vampire drain en laadverlies |
| Laadcurve | Vermogen tegen SOC per sessie; op een bZ4X zichtbaar als DC-taper |
| Laadtijd | Live schatting tot 80% en 100% op basis van het huidige gemiddelde vermogen |
| Temperatuur | Verbruik in temperatuurbuckets, met een externe buitentemperatuur via MQTT |
| Snelheid | Verbruik in snelheidsbuckets op basis van de gemiddelde ritsnelheid |
| Accuconditie | Geschatte volle range per maand (mediaan) en de verandering sinds de eerste maand |
| Kosten | Per sessie en per 100 km met een instelbare €/kWh |

## 2.3 EV-profielen (bZ4X, bZ4X Touring, C-HR+)

Toyota levert via de API geen uitvoering, velgen, dak of lader mee. Daarom kies je in
**Settings → EV energy** per auto een profiel; **Automatic** gebruikt de modelnaam en het bouwjaar
(een 2025+ bZ4X krijgt automatisch 73,1 kWh / 11 kW). Een profiel vult de bruikbare accucapaciteit,
het referentieverbruik en de maximum AC/DC-laadvermogens. Het capaciteitsveld blijft bewerkbaar: een
gekalibreerde waarde wint van het profiel.

| Profiel | Bruikbaar | Bruto | AC | DC | Referentie |
|---------|-----------|-------|----|----|------------|
| bZ4X 2022–2024 (automatisch) | 64,0 kWh | 71,4 kWh | 11 kW · 3-fase | 150 kW | 18,3 |
| bZ4X 2022–2024 · 1-fase | 64,0 kWh | 71,4 kWh | 6,6 kW · 1-fase | 150 kW | 18,3 |
| **bZ4X 2022 Launch Edition · 20" · glazen dak** | **64,0 kWh** | **71,4 kWh** | **6,6 kW · 1-fase** | **150 kW** | **19,4** |
| bZ4X 2022 Launch Edition · 20" · glazen dak · 3-fase | 64,0 kWh | 71,4 kWh | 11 kW · 3-fase | 150 kW | 19,4 |
| bZ4X 2022–2024 AWD | 64,0 kWh | 71,4 kWh | 11 kW · 3-fase | 150 kW | 18,6 |
| bZ4X 2025+ · 57,7 kWh | 54,0 kWh | 57,7 kWh | 11 kW · 3-fase | 150 kW | 17,7 |
| bZ4X 2025+ · 73,1 kWh · 11 kW | 69,0 kWh | 73,1 kWh | 11 kW · 3-fase | 150 kW | 17,9 |
| bZ4X 2025+ · 73,1 kWh · 22 kW | 69,0 kWh | 73,1 kWh | 22 kW · 3-fase | 150 kW | 17,9 |
| bZ4X 2025+ AWD · 73,1 kWh · 22 kW | 69,0 kWh | 73,1 kWh | 22 kW · 3-fase | 150 kW | 18,4 |
| bZ4X Touring 2026 | 71,0 kWh | 74,7 kWh | 11 kW · 3-fase | 150 kW | 17,8 |
| bZ4X Touring 2026 AWD · 22 kW | 71,0 kWh | 74,7 kWh | 22 kW · 3-fase | 150 kW | 18,4 |
| C-HR+ · 57,7 kWh | 54,0 kWh | 57,7 kWh | 11 kW · 3-fase | 150 kW | 16,6 |
| C-HR+ · 77 kWh · 11 kW | 72,0 kWh | 77,0 kWh | 11 kW · 3-fase | 150 kW | 16,7 |
| C-HR+ · 77 kWh · 22 kW | 72,0 kWh | 77,0 kWh | 22 kW · 3-fase | 150 kW | 16,7 |
| C-HR+ AWD · 77 kWh · 22 kW | 72,0 kWh | 77,0 kWh | 22 kW · 3-fase | 150 kW | 18,7 |

De referentie is het gemeten gemiddelde uit EV Database, in kWh/100 km. De **Launch Edition** gebruikt
de Enode-jaarkalibratie van 19,4 kWh/100 km met 20-inch velgen en glazen dak. De 22 kW-lader is een
high-grade optie: bij de bZ4X 73,1 kWh en bij de C-HR+ 77 kWh. De 57,7 kWh Icon en de lagere
uitvoeringen hebben 11 kW.

> Bronnen: Toyota technische specificaties bZ4X (2022, 2025, 2026) en C-HR+ (2026), aangevuld met
> EV Database-specificaties voor de Europese markt (MY22–24, MY25 en MY26).

> **64 kWh is bruikbaar, niet bruto.** De eerste bZ4X heeft een bruto pakket van 71,4 kWh en ongeveer
> 64 kWh bruikbaar. Er is geen bZ4X met 64 kWh bruto. De **77 kWh** is de bruto C-HR+-batterij
> (72 kWh bruikbaar); de bZ4X-facelift heeft 57,7 of 73,1 kWh bruto en de Touring 74,7 kWh bruto.
>
> Toyota levert een **1-fase 6,6 kW**- of **3-fase 11/22 kW**-lader. Een aparte 2-fase-specificatie
> bestaat niet; kies 1-fase voor de vroege auto en 3-fase voor de latere of hogere uitvoering.

## 2.4 Home Assistant en API

- MQTT-discovery: automatisch een apparaat per auto met EV-sensoren.
- **Volledige JSON-dump** op `toyota/<vin>/state` (retained) voor templates en Node-RED.
- Input-topics voor laadmeter, buitentemperatuur en stroomprijs.
- JSON-API voor auto's, snapshots, ritten, energie, sessies, laadcurves en commands.
- CSV-export van ritten met `energy_kwh` en `kwh_per_100km`.

## 2.5 Operationeel

- Eén container met non-root app-proces, `/data`-volume, healthcheck, A+ security headers.
- Multi-arch image (`linux/amd64`, `linux/arm64`) op GHCR.
- Home Assistant add-on met dezelfde image.
- Versleutelde SharpCoreDB-database; credentials extra versleuteld.
- Optionele login met één dashboardwachtwoord.

# 3. Architectuur in vogelvlucht

## 3.1 Componenten

```text
                    +-----------------------------+
                    |  Toyota Connected Services  |
                    +--------------+--------------+
                                   | HTTPS (JSON)
                                   v
                    +-----------------------------+
                    |  SharpToyotaClient (C#)     |
                    |  login, tokens, endpoints   |
                    +--------------+--------------+
                                   |
                                   v
+------------------+    +-----------------------------+    +----------------------+
| Blazor Server UI |<-->|  SyncCoordinator            |<-->|  SharpCoreDB (.scdb) |
| Home / Energy    |    |  status, trips, retention   |    |  AES-256-GCM         |
| Trips / Stats    |    +--------------+--------------+    +----------------------+
| Settings         |                   |
+------------------+                   v
                          +-----------------------------+
                          |  EvAnalyticsService         |
                          |  sessies, kWh, verlies,     |
                          |  budget, curves, cache      |
                          +--------------+--------------+
                                         |
                                         v
                          +-----------------------------+
                          | HomeAssistantPublisher      |
                          | discovery, state, JSON dump |
                          +--------------+--------------+
                                         | MQTT
                                         v
                          +-----------------------------+
                          | Mosquitto -> Home Assistant |
                          +-----------------------------+
```

## 3.2 Belangrijkste onderdelen

| Onderdeel | Verantwoordelijkheid |
|-----------|----------------------|
| `SharpToyotaClient` | Toyota-login, tokens, endpoints en modellen |
| `SyncCoordinator` | Eén cyclus: voertuigen, snapshots, ritten, retentie, audit |
| `VehicleSyncService` | Achtergrondtimer (standaard elke 5 minuten) |
| `SnapshotRepository` | Point-in-time status, energiehistorie en dagtrend |
| `TripRepository` | Ritten, routes en weekstatistieken |
| `EvEnergy` | Pure berekeningen: sessies, kWh, verlies, budget, buckets, curve, trend |
| `EvAnalyticsService` | Orkestreert de analyses, schrijft afgeleide tabellen, cachet rapporten |
| `EnergyRepository` | Sessies, trip-energie, meterstanden, temperaturen, overrides |
| `HomeAssistantPublisher` | MQTT-discovery, states, JSON-dump en input-topics |
| `DashboardDatabase` | Eén encrypted database-instantie achter één semaphore |
| `SafeWebCore` | CSP nonce, HSTS, A+ headers en diagnostics |

## 3.3 Eén synchronisatiecyclus

1. Toyota-sessie controleren en zo nodig opnieuw inloggen.
2. Voertuigen ophalen en `vehicles` upserten.
3. Per voertuig elektrische status, telemetrie, locatie, deuren/ramen en klimaat ophalen.
4. Eén snapshot opslaan (alleen als er bruikbare data is).
5. Ritten importeren als de laatste trip-sync ouder is dan zes uur.
6. `EvAnalyticsService.RefreshAsync` herbouwt laadsessies en rit-energie.
7. Oude snapshots, sessies, meterstanden en temperaturen prunen volgens retentie.
8. Een `sync_runs`-auditregel schrijven.
9. MQTT-publicatie en de UI reageren op `CycleCompleted`.

Fouten in Toyota, MQTT of de analyse mogen nooit opgeslagen data wissen; ze worden gelogd en de volgende
cyclus probeert opnieuw.

## 3.4 Waarom SharpCoreDB en waarom de warmup?

De database is één versleuteld `.scdb`-bestand zonder native dependencies. SharpCoreDB bouwt in de
single-file layout geen fysieke indexen, dus elke query in het dashboard is bewust **bounded**:
per voertuig, met een `LIMIT`, binnen een venster en met retentie.

SharpCoreDB laadt een tabelcache lui bij de eerste read. Gebeurt die eerste read binnen Blazor's
renderer-synchronisatiecontext, dan kan de loader op zijn eigen continuation wachten (deadlock). Daarom
leest `DashboardSchema.Apply` bij het openen alle tabellen één keer, buiten de UI-context. Dat is geen
performance-truc maar een correctheidsmaatregel.

## 3.5 Caching en achtergrondwerk

- Energie-rapporten worden 45 seconden gecachet per voertuig/periode.
- Na een handmatige refresh of een nieuwe meterstand wordt de cache direct ongeldig gemaakt.
- De MQTT-publisher gebruikt dezelfde cache; HA ziet dus dezelfde cijfers als de UI.
- De UI doet nooit rechtstreeks een Toyota-call; alles komt uit de database.

# 4. Installatie

## 4.1 Vereisten

| Vereiste | Aanbevolen |
|----------|------------|
| Docker | Docker Engine of Docker Desktop |
| Docker Compose | v2 (`docker compose`) |
| Host | amd64 of arm64 (Raspberry Pi 4/5 met 64-bit OS, NAS, mini-PC) |
| RAM | 512 MB minimum, 1 GB comfortabel |
| Schijf | 1 GB plus historie; snapshots groeien met de syncfrequentie |
| Toyota-account | MyToyota / Toyota Connected Services Europe |
| MQTT | Optioneel: Mosquitto of een andere broker |
| Netwerk | Uitgaand HTTPS naar Toyota; optioneel MQTT naar je broker |

## 4.2 Gepubliceerde image

De image staat publiek op GitHub Container Registry en is multi-arch:

```bash
docker pull ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
```

| Tag | Betekenis |
|-----|-----------|
| `latest` | nieuwste build van `master` |
| `1.7.0` | versie uit de dashboard-csproj |
| `sha-<commit>` | onveranderlijke build van één commit |

De multi-arch index (amd64 + arm64) heeft digest
`sha256:c7d855b99cd82ad1fccaac2968d2f5bc6b6e76805fb0bdaa3910a097dab9e458`.
De package is publiek; je hebt geen registry-login nodig om hem te draaien.

## 4.3 Docker Compose

Maak een map met daarin `compose.yaml` en `.env`:

```yaml
services:
  toyota-dashboard:
    image: ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
    container_name: toyota-dashboard
    restart: unless-stopped
    ports:
      - "8080:8080"
    volumes:
      - toyota-data:/data
    env_file:
      - .env
    environment:
      HOMEASSISTANT__MQTT__HOST: mosquitto
      HOMEASSISTANT__MQTT__PORT: "1883"
      HOMEASSISTANT__MQTT__DISCOVERY_PREFIX: homeassistant
      HOMEASSISTANT__MQTT__BASE_TOPIC: toyota
    healthcheck:
      test: ["CMD", "dotnet", "SharpToyotaClient.Dashboard.dll", "--healthcheck"]
      interval: 30s
      timeout: 6s
      retries: 3
      start_period: 25s
    security_opt:
      - no-new-privileges:true

volumes:
  toyota-data:
```

Het named volume houdt de non-root eigenaar uit de image. Gebruik je een hostmap, geef die eerst
aan `1654:1654`.

`.env`:

```env
TOYOTA_USERNAME=you@example.com
TOYOTA_PASSWORD=your-password
SHARPCOREDB_PASSWORD=change-me-to-a-long-random-string
# Optioneel:
# DASHBOARD_PASSWORD=your-ui-password
# EV_BATTERY_CAPACITY_KWH=64
# ELECTRICITY_PRICE_PER_KWH=0.30
# EV_AC_EFFICIENCY=88
# EV_DC_EFFICIENCY=95
```

Start:

```bash
docker compose up -d
docker compose logs -f
```

Open daarna <http://localhost:8080>.

> **Let op:** de Home Assistant-image heeft een kleine entrypoint die de eigenaar van `/data` herstelt en
> de app daarna als non-root `app` start; Docker Compose gebruikt het named volume `toyota-data`. De app
> schrijft alleen naar `/data`. Zonder
> `SHARPCOREDB_PASSWORD` genereert de app een `master.key` in `/data`; met een eigen wachtwoord blijft de
> sleutel buiten het datavolume. Bewaar dat wachtwoord veilig: zonder sleutel is de database niet te openen.

## 4.4 Home Assistant-app (add-on)

1. Home Assistant → **Settings → Apps → Install app → ⋮ → Repositories** (oudere releases:
   **Settings → Add-ons → Add-on store → ⋮ → Repositories**).
2. Voeg de repository-URL toe: `https://github.com/MPCoreDeveloper/SharpToyotaClient`.
3. Installeer **Sharp Toyota Dashboard** (versie 1.7.0 of nieuwer).
4. Vul op het tabblad **Configuration** je Toyota-account, databasewachtwoord en optioneel MQTT in
   (`mqtt_host: core-mosquitto` voor de Mosquitto-app).
5. Start de app en klik **Open Web UI**. Zet **Show in sidebar** aan voor een vaste vermelding.

De app gebruikt een Home Assistant-variant van dezelfde multi-arch image en leest
`/data/options.json`; environment variables winnen nog steeds van de app-opties. De webinterface loopt
via **Home Assistant ingress**, dus er is standaard geen host-poort open en `dashboard_password` mag
leeg blijven. De optionele `8080/tcp`-poort staat uit;
stel een dashboardwachtwoord in voordat je die inschakelt. Back-ups gebruiken `backup: cold` voor een
consistente database. Zie [HOME_ASSISTANT.md](HOME_ASSISTANT.md) en
[`toyota_dashboard/DOCS.md`](../toyota_dashboard/DOCS.md) voor alle opties en topics.

## 4.5 Reverse proxy en TLS

De container luistert op **8080** met HTTP. Termineer TLS in Caddy, Traefik, nginx of HA-ingress. De app
vertrouwt `X-Forwarded-For` en `X-Forwarded-Proto`. Bij een proxy met een pathprefix leest hij ook
`X-Forwarded-Prefix` (en de oude Home Assistant-header `X-Ingress-Path`), zodat Blazor-links,
redirects en SignalR onder dat prefix blijven. HSTS, CSP `upgrade-insecure-requests` en de
`Secure`-flag op cookies voor UI-voorkeuren worden alleen ingeschakeld bij HTTPS-verzoeken (direct of
via `X-Forwarded-Proto`); gewoon HTTP op poort 8080 werkt zonder extra configuratie.

## 4.6 Eerste start

1. Controleer `docker compose logs` op `Application started` en `Now listening on`.
2. Open `/healthz`; die hoort `200` te geven (en `degraded` zonder Toyota-credentials).
3. Ga naar **Settings** en sla je Toyota-account op, of gebruik de env-variabelen.
4. Wacht de eerste sync af (enkele seconden) of druk **Refresh now**.
5. Stel daarna **EV energy** in: profiel per auto, capaciteit, prijs, AC/DC-rendement.
6. Optioneel: MQTT instellen voor Home Assistant.

# 5. Eerste configuratie

## 5.1 Toyota-account

Je kunt je account op twee manieren configureren:

1. **Settings → Toyota account** in de UI (aanbevolen): e-mail en wachtwoord worden versleuteld in de
   database opgeslagen, met een extra AES-256-GCM-laag bovenop de databaseversleuteling.
2. **Environment variables** in `.env`: `TOYOTA_USERNAME` en `TOYOTA_PASSWORD`.

De precedentie is:

```text
Settings (database)  >  environment  >  add-on options  >  appsettings.json
```

Het dashboard logt nooit wachtwoorden, tokens of de database-sleutel. Een opgeslagen wachtwoord wordt
nooit teruggetoond; "Remove stored account" laat de env/config-waarden weer gelden.

## 5.2 Database en master key

De SharpCoreDB-database (`/data/toyotaclient.scdb`) is versleuteld met AES-256-GCM. De master key komt
in deze volgorde:

1. `SHARPCOREDB_PASSWORD` (sterkste: sleutel buiten het datavolume).
2. De add-on-optie `database_password`.
3. `/data/master.key` (owner-only, gegenereerd of onthouden).
4. Anders start de app **locked** en vraag je het wachtwoord op `/unlock`; `/api/*` geeft dan `423`.

Zonder `SHARPCOREDB_PASSWORD` genereert een nieuwe installatie automatisch een sleutel in
`master.key`. Dat werkt, maar de sleutel staat dan naast de database. Voor productie: stel een lang
random wachtwoord in en verwijder `master.key`.

> **Back-up tip:** bewaar `SHARPCOREDB_PASSWORD` in je wachtwoordmanager. Zonder dat wachtwoord (of
> `master.key`) is de database definitief niet te openen.

## 5.3 EV-instellingen

Ga naar **Settings → EV energy**. Deze waarden bepalen elke kWh-, verlies- en kostenberekening.

| Instelling | Default | Betekenis |
|------------|---------|-----------|
| EV-profiel per auto | Automatic (modeldetectie) | Vult capaciteit, referentie en AC/DC; kies de exacte uitvoering |
| Bruikbare accucapaciteit | 64,0 kWh (bZ4X-profiel) | Netto kWh; de basis van alle berekeningen |
| Elektriciteitsprijs | € 0,30/kWh | Voor sessie- en €/100 km-kosten |
| AC-rendement | 88% | Schatting als er geen laadmeter is |
| DC-rendement | 95% | Schatting als er geen laadmeter is |

Kies bij **EV profile** bijvoorbeeld **bZ4X 2022 Launch Edition · 20" · glass roof** voor de vroege
1-fase auto met 19,4 kWh/100 km, of een **2025+ 73,1 kWh · 22 kW**-profiel voor de facelift. De
profielkeuze wordt per VIN opgeslagen als `energy.profile.<VIN>`; **Automatic** wist die keuze en
gebruikt de modelnaam. Het capaciteitsveld vult zich met de profielwaarde en blijft handmatig
overschrijfbaar. Zie [2.3](#23-ev-profielen-bz4x-bz4x-touring-c-hr) voor de volledige presetlijst.

Het profiel vult ook het referentieverbruik (18,3 kWh/100 km voor de standaard bZ4X), de maximum AC
(11 kW) en DC (150 kW) voor de vergelijking en de laadcurve-uitleg. Een override per voertuig wint
altijd.

> **Waarom handmatig?** Toyota levert via de API geen bruikbare netto capaciteit of kWh-tellers. Zonder
> de juiste capaciteit zijn kWh, verlies en kosten systematisch verkeerd. Een afwijking van 10% in
> capaciteit geeft 10% afwijking in elke kWh-berekening.

## 5.4 MQTT en Home Assistant

Vul in **Settings → Home Assistant MQTT** je broker in:

| Veld | Voorbeeld |
|------|-----------|
| Host | `core-mosquitto` (HA add-on) of `192.168.1.10` |
| Poort | `1883` |
| Gebruikersnaam/wachtwoord | je MQTT-credentials |
| Discovery prefix | `homeassistant` |
| State topic prefix | `toyota` |

De publisher herverbindt binnen ongeveer 15 seconden; een herstart is niet nodig. Zonder broker blijft
de rest van het dashboard gewoon werken.

## 5.5 Remote commands (optioneel en risicovol)

`ENABLE_REMOTE_COMMANDS=true` voegt slot-, klimaat- en `charge_now`-acties toe aan de UI, API en MQTT.
Standaard staat dit **uit**. De UI vraagt altijd een expliciete bevestiging en elke actie wordt in
`sync_runs` geaudit. Gebruik dit alleen als je de fysieke gevolgen begrijpt.

# 6. Het dashboard gebruiken

## 6.1 Overzicht (`/`)

Per voertuig één kaart met:

- SOC-ring, elektrische range, odometer en resttijd tot vol.
- Laadstatus, klimaatstatus, slotstatus en open deuren/ramen.
- Locatie met link naar OpenStreetMap.
- 30-daagse EV-metrics: verbruik, geladen kWh, laadverlies en energiekosten.
- **Refresh** (gateway-cache) en optioneel **Lock/Unlock/Climate** met bevestiging.

Een badge **Stale** verschijnt als de laatste snapshot ouder is dan 30 minuten. Het dashboard blijft dan
gewoon de laatst bekende waarden tonen.

## 6.2 Energie (`/energy`)

Deze pagina is het hart van het EV-dashboard.

1. **Kies voertuig en periode** (30 dagen, 90 dagen, 1 jaar) en druk eventueel **Recompute now**.
2. **Samenvatting**: afstand, kWh/100 km, geladen kWh, gemeten kWh, laadverlies, kosten en geschatte
   volle range.
3. **Profielvergelijking**: je verbruik naast de bZ4X-referentie, met het verschil in procent.
4. **Laadtijd**: bij een open sessie een schatting tot 80% en 100%.
5. **Waar de energie naartoe ging**: rijden, klimaat, standby en laadverlies, elk met kWh en percentage.
6. **AC vs DC**: sessies, accu-kWh, gemeten kWh, verlies, piekvermogen en hoeveel sessies gemeten zijn.
7. **Daggrafiek**: rijden versus laden per dag (laatste 60 dagen met data).
8. **Per maand**: afstand, verbruik, geladen kWh, verlies, kosten en €/100 km.
9. **Laadsessies**: SOC-start/eind, duur, accu-kWh, gemeten kWh met bronbadge, verlies, vermogen, kosten
   en een invulveld voor een handmatige meterstand. Met **Curve** open je de laadcurve.
10. **By temperature / By average speed**: verbruik in buckets.
11. **Battery condition**: geschatte volle range en een maandelijkse trend met sample-count.

> **Let op bij de laadcurve:** de auto rapporteert SOC in stappen van 1%. Daardoor is een AC-curve
> korrelig; de DC-taper van een bZ4X is juist goed zichtbaar omdat er per interval meerdere procenten
> bijkomen.

## 6.3 Ritten (`/trips`)

- Filter op voertuig en datumbereik.
- Tabel met afstand, duur, gemiddelde/maximale snelheid, energie (kWh) en kWh/100 km.
- **Map** op een rit: GPS-track over OpenStreetMap met start/eindmarkers.
- **Download CSV** met `energy_kwh` en `kwh_per_100km`.
- Deelbare link naar een rit (`/trips?trip=…&from=…&to=…`).
- **Vergelijkbare ritten** (SharpCoreDB vector-engine): elke rit wordt opgeslagen als een vector van
  13 kenmerken die de auto zelf al levert — afstand, duur, gemiddelde en maximale snelheid, verbruik,
  SOC-daling, uur van de dag, weekdag, startpositie en rijrichting. De HNSW-index rangschikt eerdere
  ritten op gelijkenis, dus je ziet de rit die het meest op deze lijkt (weer, wind, tempo) in plaats van
  een routegemiddelde. Geen AI-model, geen API-sleutel: alles blijft in het versleutelde `.scdb`-bestand.
  Vernieuwen kan met `POST /api/vehicles/{vin}/trips/vectors/refresh`, opvragen met
  `GET /api/vehicles/{vin}/trips/{tripId}/similar?limit=5`. Details en de gemelde engine-issues staan in
  [SharpCoreDB in dit project](SHARPCOREDB.md).

## 6.4 Statistieken (`/statistics`)

- Range-trend uit dagelijkse snapshots.
- Weektotalen (afstand en rijtijd).
- Serviceherinnering op basis van de odometer-trend en `SERVICE_INTERVAL_KM`.
- Terugkerende routes: ritten met dezelfde begin- en eindpunten (binnen 500 m), vergeleken op afstand,
  duur en kWh/100 km.

## 6.4b Routeplanner (`/planner`)

- Kies de auto, vul vertrek- en bestemmingscoördinaten in (of neem de laatste autopositie), en stel
  vertrektijd, start-SOC, reserve en klimaat in.
- De pagina rekent met **je eigen gemeten verbruik** per snelheids- en temperatuurbucket, met de
  weersverwachting (temperatuur en wind) op het moment dat je elk punt passeert, en met het
  hoogteprofiel van de route. Wind tegen telt zwaarder dan wind mee; dalen geeft maar een deel terug.
- Resultaat: afstand, energie, verbruik, aankomst-SOC, haalbaarheid tegen de reserve, de laadstops met
  vermogen (AC/DC) en laadtijd uit je **eigen gemeten laadcurve**, een tabel per traject (snelheid,
  tegenwind) en de SOC-curve met reservelijn naast de route op de kaart.
- Past de rit niet op één lading, dan zoekt de planner DC-laadpalen langs de route (OpenStreetMap,
  keyless; optioneel Open Charge Map met `OPENCHARGEMAP_API_KEY`), minimaal `PLANNING_MIN_DC_KW` en
  binnen `PLANNING_CORRIDOR_KM` van de route. Dezelfde berekening is beschikbaar als
  `POST /api/vehicles/{vin}/plan` en `GET /api/planning/providers`.
- Zonder genoeg gemeten ritten gebruikt de planner de profielreferentie en zegt dat in een
  waarschuwing; zonder weersverwachting of hoogteprofiel blijft de rest van de berekening werken en
  meldt de pagina wat er ontbreekt.
- Het model kan zichzelf ijken: **Settings → Route model** fit rolweerstand, frontaal oppervlak,
  hulpvermogen en verwarmingsvermogen op je eigen ritten (het weer van oudere ritten wordt historisch
  opgehaald en bewaard). Zolang er een plausibel model staat, rekenen plannen met `calibrated` en zie
  je de fout op achtergehouden ritten; met één klik verwijder je het model weer.

## 6.5 Instellingen (`/settings`)

- **Toyota account**: opslaan/verwijderen, effectieve bron en gemaskeerde gebruiker.
- **Home Assistant MQTT**: broker, prefixen en verbindingsstatus.
- **EV energy**: profiel en capaciteit per auto, prijs, AC/DC-rendement.
- **Runtime**: datamap, databasepad, master-key-origin, syncinterval, retentie en commandostatus.
- **Recent sync runs**: audit van de laatste vijftien cycli.
- **Integration endpoints**: overzicht van de beschikbare API-routes.

## 6.6 Login en unlock

- Met `DASHBOARD_PASSWORD` vraagt de UI om een wachtwoord (cookie, 12 uur sliding).
- Zonder wachtwoord draait het dashboard open op een vertrouwd netwerk; de UI zegt dat expliciet.
- Als de database bestaat maar er geen master key beschikbaar is, opent `/unlock`. Alleen `/unlock`,
  `/login`, `/healthz`, `/auth/*` en statische assets werken dan; de API geeft `423 Locked`.

## 6.7 Weergave, thema's en talen

Het dashboard gebruikt een responsieve cockpitlayout: een vaste zijbalk op desktop, een uitklapbare
drawer op mobiel en kaarten, metrieken, tabellen en knoppen die op elk scherm bruikbaar blijven.

### Thema's

Rechtsboven kies je **Systeem**, **Donker**, **Licht** of **Hoog contrast**. De keuze wordt per browser
opgeslagen en server-side toegepast, zodat de pagina niet eerst verkeerd oplicht. **Systeem** volgt de
voorkeur van het besturingssysteem. Hoog contrast gebruikt zwart, wit en geel met sterkere randen en
focusringen voor WCAG-leesbaarheid.

### Talen

De taalkeuze staat naast het thema. Zonder expliciete keuze gebruikt het dashboard de browsertaal als
die ondersteund is; anders wordt Engels gebruikt. Een keuze wordt in een cookie opgeslagen en wint bij
een volgend bezoek. Beschikbaar zijn **Engels, Nederlands, Duits, Frans en Spaans**. Datums, getallen
en de HTML-taal worden meegenomen.

### Screenshots

| Donker | Licht | Hoog contrast |
|:---:|:---:|:---:|
| ![Donker dashboard](screenshots/dashboard-dark.png) | ![Licht dashboard](screenshots/dashboard-light.png) | ![Hoog contrast](screenshots/dashboard-contrast.png) |

De schermafbeeldingen gebruiken een echt voertuig in de Engelse UI; VIN en locatielinks zijn
afgeschermd.

# 7. Het energiemodel

## 7.1 Wat Toyota wel en niet levert

De elektrische payload bevat onder meer:

- `batteryLevel` (SOC in %)
- `evRange` en `evRangeWithAc` (range)
- `chargingStatus` (bijvoorbeeld `CHARGING`, `NOT_CHARGING`, `CHARGE_COMPLETE`)
- `remainingChargeTime`
- `chargingSchedules` en `nextChargingEvent`

De trips-endpoint levert lengte, duur, snelheden en een `fuelConsumption`-veld. Dat laatste is
**brandstof**, geen elektrische energie; bij EV's is het meestal leeg. Er is dus **geen kWh-teller** en
geen laadsessie-object.

Het dashboard lost dat op met een expliciet model:

```text
batterij-energie (kWh) = ΔSOC% / 100 × bruikbare accucapaciteit (kWh)
```

Daarom is de capaciteit in Settings zo belangrijk. Alle kWh, verliezen, kosten en de range-trend hangen
eraan vast.

## 7.2 Laadsessies detecteren

Een sessie is een aaneengesloten reeks snapshots met een actieve laadstatus.

- **Start**: eerste snapshot met `CHARGING`.
- **Einde**: eerste niet-laadsnapshot (`NOT_CHARGING`, `CHARGE_COMPLETE`, `PLUGGED_IN`, …).
- **Gat**: meer dan zes uur zonder snapshots sluit de sessie als *incomplete* en een volgende
  laadsnapshot start een nieuwe sessie.
- **SOC**: het eerste en laatste punt mét SOC binnen de sessie. Zo gaat een sessie niet verloren als
  Toyota de eerste `CHARGING`-snapshot nog zonder SOC levert.
- **Duur**: van eerste tot laatste snapshot, minimaal één minuut.
- **Gemiddeld vermogen**: accu-kWh gedeeld door de duur.
- **Piekvermogen**: hoogste vermogen tussen twee opeenvolgende snapshots (maximaal twee uur uit elkaar).
- **AC/DC**: een sessie met een gemiddelde of piek van ≥ 30 kW wordt als DC geclassificeerd; anders AC.
  Dit is een heuristiek, geen uitlezing van de laadpaal.
- **Open sessie**: zolang de auto laadt is `EndedUtc` leeg en toont de UI een badge **live**.

Sessies worden bij elke analyse opnieuw uit de snapshots opgebouwd. Een handmatige meterstand staat in
een aparte overridetabel en overleeft die herberekening.

## 7.3 Laadverlies: gemeten of geschat

Het **accu-vermogen** is de SOC-stijging × capaciteit. Het **metervermogen** is wat er uit de laadpaal
kwam. Het verschil is laadverlies:

```text
verlies (kWh)     = metered − battery
rendement (%)     = battery / metered × 100
verlies (%)       = verlies / metered × 100
```

Drie bronnen, in deze volgorde:

1. **Handmatige override** per sessie (UI of API). Heeft voorrang.
2. **Wallbox-counter** via MQTT of API: een cumulatieve kWh-teller. Het dashboard pakt de laatste stand
   vóór de sessiestart en de eerste stand ná het sessie-einde. Een teller-reset of een gat van meer dan
   36 uur wordt afgekeurd.
3. **Schatting** met het AC/DC-rendement uit Settings. De sessie krijgt dan de badge `estimated`.

> **Eerlijkheid boven alles.** Een geschat verlies is geen meting. Zonder wallbox-counter is
> `estimated` de beste schatting, maar hij kan enkele procentpunten afwijken. De UI, de API en de
> JSON-dump vermelden daarom altijd de bron.

## 7.4 Rekenvoorbeeld (bZ4X)

Uitgangspunten: 64 kWh bruikbaar, van 30% naar 70%, 2 uur 35 minuten, wallbox 28,4 kWh, € 0,30/kWh.

```text
battery  = (70 - 30) / 100 × 64        = 25,6 kWh
metered  = 28,4 kWh (gemeten)
verlies  = 28,4 - 25,6                 = 2,8 kWh
rendement= 25,6 / 28,4 × 100           = 90,1%
verlies %= 2,8 / 28,4 × 100            = 9,9%
kosten   = 28,4 × 0,30                 = € 8,52
gem. vermogen = 25,6 / (155/60)        = 9,9 kW (AC)
```

Bij 19,4 kWh/100 km (Launch Edition-referentie) komt 25,6 kWh overeen met ongeveer **132 km** range.
De kosten per 100 km zijn dan ongeveer **€ 5,82**. Dit is precies het soort cijfer dat de auto-app
niet laat zien.

## 7.5 Energie per rit

Voor elke rit zoekt het dashboard:

- de laatste snapshot **vóór** de start (maximaal 6 uur oud);
- de eerste snapshot **na** het einde (maximaal 8 uur later).

Het verschil in SOC × capaciteit is de rit-energie. Die wordt alleen geaccepteerd als het implied
verbruik tussen **3 en 60 kWh/100 km** ligt. Anders is de SOC-stap te grof (korte rit) of de data te
oud, en valt het dashboard terug op afstand × de profielreferentie (18,3 standaard, 19,4 Launch
Edition). Die rij krijgt de methode `estimate`.

> **1%-resolutie.** De auto rapporteert SOC in hele procenten. Bij een korte rit is één procent al
> 0,64 kWh; de methode is dan minder nauwkeurig. Bij langere ritten en meerdere snapshots wordt het
> vanzelf beter.

## 7.6 Het energiebudget

Het budget verdeelt de energie over vier posten:

| Post | Herkomst |
|------|----------|
| **Rijden** | Som van de rit-energie |
| **Klimaat** | SOC-daling terwijl geparkeerd én climate actief |
| **Standby** | SOC-daling terwijl geparkeerd zonder climate (vampire drain) |
| **Laadverlies** | Gemeten of geschatte verliezen van laadsessies |

Een interval telt alleen als:

- er SOC aan beide kanten is;
- de tijd tussen snapshots positief en maximaal 12 uur is;
- er niet geladen wordt;
- de odometer niet meer dan 0,3 km is opgeschoven.

Daardoor worden rijdende kilometers niet dubbel geteld en blijven klimaat en standby zichtbaar. Dit is
een van de grootste verschillen met een routeplanner: die toont geen vampire drain of preconditioning.

## 7.7 Temperatuur- en snelheidsbuckets

- **Temperatuur**: per rit wordt de dichtstbijzijnde buitentemperatuur binnen 6 uur gezocht. Buckets:
  `< 0 °C`, `0–10 °C`, `10–20 °C`, `20–30 °C`, `≥ 30 °C`.
- **Snelheid**: op basis van de gemiddelde snelheid: `< 30`, `30–50`, `50–80`, `80–110`, `≥ 110 km/h`.

Zonder buitentemperatuur-input blijft de temperatuurtabel leeg; dat is normaal. Publiceer een
weersensor op `toyota/<vin>/input/ambient_temperature` om hem te vullen, of kies een provider in
**Settings → Buitentemperatuur**. Beschikbaar zijn **Open-Meteo** (standaard) en **MET Noorwegen** —
gratis, wereldwijd en zonder API-sleutel — **KNMI** met het Nederlandse 10-minutennetwerk,
**Bright Sky (DWD)**, dat alleen Duitsland dekt, en **OpenWeatherMap**. KNMI en OpenWeatherMap vragen
een gratis sleutel; die wordt per provider versleuteld in de database bewaard. De keuze in het scherm
wint van `WEATHER_PROVIDER` en werkt binnen vijf minuten zonder herstart. De nieuwste meting verschijnt
ook in Home Assistant als sensor **Outside temperature** (`toyota/<vin>/sensor/ambient_temperature`).

De dashboard-App haalt de luchttemperatuur op bij de laatste positie van de auto, afgerond op twee
decimalen (~1 km); met een vaste breedte- en lengtegraad gebruik je je huis en verlaat de autolocatie
de server helemaal niet. Er wordt maximaal één keer per `WEATHER_CACHE_MINUTES` (standaard 30) per
auto opgevraagd, en zolang er al een meting binnen dat venster is — bijvoorbeeld van je eigen sensor —
doet de weerdienst niets. Een storing wordt gelogd en bij de volgende ronde opnieuw geprobeerd.

## 7.8 Accuconditie en trend

De geschatte volle range is:

```text
geschatte range bij 100% = gerapporteerde range / (SOC / 100)
```

Het dashboard neemt de mediaan van de laatste 45 dagen, met alleen samples tussen 20% en 95% SOC en
uitkomsten tussen 100 en 1000 km. Dat filtert extreme schattingen bij 100% of bijna leeg.

De **maandelijkse trend** groepeert dezelfde samples per maand en toont alleen maanden met minstens drie
samples. Een langzame daling over maanden is een signaal; één koude week is dat niet. Dit is een
schatting op basis van range en SOC, **geen BMS State-of-Health-meting**.

## 7.9 EV-profiel, laadcurve en 80%-ETA

Het gekozen EV-profiel levert:

- 64 kWh bruikbaar / 71,4 kWh bruto voor de standaard bZ4X (of 54/57,7, 69/73,1, 71/74,7 of 72/77 kWh
  voor de facelift, Touring en C-HR+);
- 18,3 kWh/100 km referentie voor de standaard bZ4X, 19,4 voor de 2022 Launch Edition met 20" en
  glazen dak;
- 6,6 kW 1-fase of 11/22 kW 3-fase AC en 150 kW DC.

De Energy-pagina vergelijkt je periodeverbruik met de referentie en toont het verschil in procent. De
**laadcurve** rekent per interval het accuvermogen uit en zet dat tegen SOC. Bij een bZ4X DC-sessie zie
je de taper boven roughly 60–70%; bij AC is de lijn vlakker en korreliger.

Bij een open sessie schat het dashboard de resterende tijd:

```text
minuten tot doel = (doel% - huidig%) / 100 × capaciteit / gemiddeld vermogen × 60
```

De 80%-schatting is voor DC-praktijk vaak bruikbaarder dan de 100%-schatting van Toyota. Het is een
benadering op basis van het gemiddelde vermogen tot nu toe; de taper kan de resterende tijd verlengen.

# 8. Laadverlies meten in de praktijk

## 8.1 Zonder laadmeter

Zonder wallbox-counter of handmatige meting gebruikt het dashboard het AC/DC-rendement uit Settings:

- **AC** standaard 88% → ongeveer 12% verlies.
- **DC** standaard 95% → ongeveer 5% verlies.

De sessie krijgt de badge **estimated**. Dat is een aanname, geen meting. De waarden zijn bewust
realistisch gekozen, maar kunnen per laadpaal, kabel, temperatuur en SOC-traject afwijken.

## 8.2 Wallbox-counter via MQTT (aanbevolen)

Voorzie het dashboard van een **cumulatieve** kWh-teller van je laadpaal. Dat mag een Home Assistant-
sensor, een EVSE-integratie of een Modbus-uitlezing zijn.

Topic:

```text
toyota/<vin>/input/charger_energy
```

Payload: één getal in kWh, bijvoorbeeld `12453.7`.

Home Assistant-automatisering:

```yaml
automation:
  - alias: Toyota - feed wallbox counter
    trigger:
      - platform: time_pattern
        minutes: "/5"
    action:
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/charger_energy
          payload: "{{ states('sensor.wallbox_total_energy') }}"
```

Vereisten:

- De sensor moet **cumulatief** zijn (totaal kWh), niet het verbruik van de lopende sessie.
- De waarde moet in **kWh** zijn, niet in Wh.
- Update minimaal elke 5–15 minuten, zodat er een stand vóór en na de sessie is.
- Bij een teller-reset of een gat van meer dan 36 uur negeert het dashboard die delta en valt het terug
  op de schatting.

Het dashboard pakt de laatste stand **vóór** de sessiestart en de eerste stand **ná** het einde. Het
verschil is de metered energie. Zo werkt het ook als je de auto later pas aansluit of eerder loskoppelt.

## 8.3 Handmatige meterstand per sessie

Op `/energy` heeft elke sessie een invulveld **Meter (kWh)**. Typ de waarde die je laadpaal of
energiemeter voor die sessie rapporteerde en laat het veld leeg om weer de schatting te gebruiken.

Via de API:

```bash
curl -X POST http://localhost:8080/api/vehicles/<VIN>/charging/<SESSION_ID>/meter \
  -H "Content-Type: application/json" \
  -d '{"meterKwh": 28.4}'
```

De sessie krijgt dan de badge **manual** en het verlies wordt echt berekend. De override overleeft een
herberekening van de sessies.

## 8.4 Wat is normaal?

| Situatie | Typisch verlies | Opmerking |
|----------|-----------------|-----------|
| AC thuis, 11 kW | 8–15% | Laadpaal, kabel, boordlader, BMS, standby |
| AC 1-fase, 3,7 kW | 10–18% | Vaste overhead weegt relatief zwaar |
| DC snelladen | 3–10% | Koeling en laadstrategie; taper boven 60–70% |
| Koud pack | Hoger | Voorverwarmen kost energie; laadverlies stijgt |
| Zeer hoog SOC | Hoger | Balanceren en afkoppelen kosten tijd/energie |

Een negatief verlies kan niet; het dashboard klemt op nul. Een verdacht hoog verlies wijst vaak op een
verkeerde meter (Wh in plaats van kWh), een niet-cumulatieve sensor of een verkeerde accucapaciteit.

## 8.5 Checklist voor betrouwbaar laadverlies

- [ ] Bruikbare capaciteit klopt voor jouw auto/uitvoering.
- [ ] Wallbox-sensor is cumulatief en in kWh.
- [ ] De sensor update vaker dan de gemiddelde sessieduur.
- [ ] Geen teller-reset tijdens de meetperiode.
- [ ] AC- en DC-sessies worden niet door elkaar gehaald.
- [ ] Voor een eerlijke vergelijking gebruik je dezelfde bron (meter/manual/estimate).

# 9. Home Assistant en MQTT

## 9.1 Verbinden

Vul je broker in bij **Settings → Home Assistant MQTT** (aanbevolen) of via environment variables:

```env
HOMEASSISTANT__MQTT__HOST=core-mosquitto
HOMEASSISTANT__MQTT__PORT=1883
HOMEASSISTANT__MQTT__USERNAME=mqtt
HOMEASSISTANT__MQTT__PASSWORD=your-broker-password
HOMEASSISTANT__MQTT__DISCOVERY_PREFIX=homeassistant
HOMEASSISTANT__MQTT__BASE_TOPIC=toyota
```

Na verbinden verschijnen de entiteiten binnen enkele seconden onder **Settings → Devices & services →
MQTT**. De publisher herverbindt automatisch en schrijft zich na een reconnect opnieuw in op de
input-topics.

## 9.2 Entiteiten

| Entiteit | Type | Eenheid/class |
|----------|------|----------------|
| Battery level | sensor | `%`, battery |
| Electric range | sensor | `km`, distance |
| Odometer | sensor | `km`, distance, total_increasing |
| Charging status | sensor | ruwe Toyota-status |
| Minutes to full | sensor | `min`, duration |
| Charging power | sensor | `kW`, power (alleen tijdens een open sessie) |
| Climate target | sensor | `°C`, temperature |
| Outside temperature | sensor | `°C`, temperature (weerprovider of MQTT-input) |
| Location name | sensor | reverse-geocoded naam |
| Consumption | sensor | `kWh/100 km` (30 dagen) |
| Charging loss | sensor | `%` (30 dagen) |
| Energy cost | sensor | `€/100 km` (30 dagen) |
| Energy charged / driven / standby / climate | sensor | `kWh`, energy |
| Last charge energy / loss | sensor | `kWh` / `%` |
| Estimated full range | sensor | `km`, distance |
| Locked | binary_sensor | lock |
| Climate running | binary_sensor | power |
| Charging | binary_sensor | battery_charging |
| Door open / window open | binary_sensor | door / window |
| Location | device_tracker | GPS (`lat,lon`) |
| Doors (lock) | lock | alleen met remote commands |
| Climate control | switch | alleen met remote commands |
| Refresh | button | alleen met remote commands |

De afgeleide energiesensoren dekken de **laatste 30 dagen**. De volledige JSON-dump bevat dezelfde
samenvatting plus het berekeningstijdstip.

## 9.3 Topics en de JSON-dump

| Topic | Richting | Retained | Payload |
|-------|----------|----------|---------|
| `homeassistant/<component>/toyota_<vin>/<object>/config` | → | ja | discovery |
| `toyota/bridge/availability` | → | ja | `online` / `offline` |
| `toyota/<vin>/sensor/<object>` | → | ja | waarde |
| `toyota/<vin>/binary_sensor/<object>` | → | ja | `ON` / `OFF` |
| `toyota/<vin>/device_tracker/location` | → | ja | `lat,lon` |
| `toyota/<vin>/lock/state` | → | ja | `LOCKED` / `UNLOCKED` |
| `toyota/<vin>/lock/set` | ← | nee | `LOCK` / `UNLOCK` |
| `toyota/<vin>/switch/climate/set` | ← | nee | `ON` / `OFF` |
| `toyota/<vin>/state` | → | ja | volledige JSON-dump |
| `toyota/<vin>/input/charger_energy` | ← | nee | cumulatieve kWh |
| `toyota/<vin>/input/ambient_temperature` | ← | nee | °C |
| `toyota/<vin>/input/electricity_price` | ← | nee | €/kWh |

De JSON-dump is bedoeld voor templates en Node-RED. Verkorte vorm:

```json
{
  "schema": 1,
  "vin": "VIN",
  "name": "Mijn bZ4X",
  "capturedUtc": "2026-12-27T15:00:00+00:00",
  "batteryLevel": 62,
  "evRangeKm": 271,
  "odometerKm": 18432.1,
  "chargingStatus": "NOT_CHARGING",
  "locked": true,
  "energy": {
    "sessionCount": 6,
    "chargedKwh": 184.2,
    "meteredKwh": 202.8,
    "lossKwh": 18.6,
    "lossPercent": 9.2,
    "drivingKwh": 161.7,
    "kWhPer100Km": 17.9,
    "cost": 60.84,
    "costPer100Km": 6.73,
    "estimatedFullRangeKm": 436,
    "computedUtc": "2026-12-27T15:00:02+00:00"
  }
}
```

## 9.4 Input-topics

Drie topics voeden de analyse:

| Topic | Payload | Effect |
|-------|---------|--------|
| `toyota/<vin>/input/charger_energy` | cumulatieve kWh | Gemeten laadverlies per sessie |
| `toyota/<vin>/input/ambient_temperature` | °C | Temperatuurbuckets op de Energy-pagina |
| `toyota/<vin>/input/electricity_price` | €/kWh | Past de prijs voor kosten aan |

Voorbeeldautomatisering:

```yaml
automation:
  - alias: Toyota - feed wallbox and temperature
    trigger:
      - platform: time_pattern
        minutes: "/5"
    action:
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/charger_energy
          payload: "{{ states('sensor.wallbox_total_energy') | float(0) }}"
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/ambient_temperature
          payload: "{{ states('sensor.outdoor_temperature') | float(0) }}"
```

Vervang `VIN` door de VIN van je auto, precies zoals die in de state-topics staat.

## 9.5 Voorbeeldautomatiseringen

**Melding wanneer laden klaar is:**

```yaml
automation:
  - alias: Toyota - charge complete
    trigger:
      - platform: state
        entity_id: binary_sensor.mijn_bz4x_charging
        from: "on"
        to: "off"
        for: "00:02:00"
    action:
      - service: notify.mobile_app_phone
        data:
          title: "bZ4X"
          message: >-
            Laden klaar op {{ states('sensor.mijn_bz4x_battery_level') }}%.
            Laatste sessie: {{ states('sensor.mijn_bz4x_last_charge_kwh') }} kWh,
            verlies {{ states('sensor.mijn_bz4x_last_charge_loss_pct') }}%.
```

**Waarschuwing bij hoog laadverlies:**

```yaml
automation:
  - alias: Toyota - high charging loss
    trigger:
      - platform: numeric_state
        entity_id: sensor.mijn_bz4x_last_charge_loss_pct
        above: 15
        for: "00:05:00"
    action:
      - service: notify.mobile_app_phone
        data:
          message: "Laadverlies boven 15%. Controleer de wallbox-teller of de accucapaciteit."
```

**Voorverwarmen op werkdagen:**

```yaml
automation:
  - alias: Toyota - preheat before commute
    trigger:
      - platform: time
        at: "07:15:00"
    condition:
      - condition: time
        weekday: [mon, tue, wed, thu, fri]
      - condition: numeric_state
        entity_id: sensor.mijn_bz4x_battery_level
        above: 30
    action:
      - service: switch.turn_on
        target:
          entity_id: switch.mijn_bz4x_climate_control
```

**80%-herinnering tijdens DC laden:**

```yaml
automation:
  - alias: Toyota - 80 percent reached
    trigger:
      - platform: numeric_state
        entity_id: sensor.mijn_bz4x_battery_level
        above: 79
    condition:
      - condition: state
        entity_id: binary_sensor.mijn_bz4x_charging
        state: "on"
    action:
      - service: notify.mobile_app_phone
        data:
          message: "bZ4X is boven 80%. Stop met snelladen als dat je plan was."
```

## 9.6 MQTT-troubleshooting

| Symptoom | Controle |
|----------|----------|
| Geen apparaat | `docker logs` op `MQTT connected`; `mosquitto_sub -t 'homeassistant/#' -v` |
| Entiteiten unavailable | Container gestopt of broker weg; availability staat op `offline` |
| Geen lock/switch | `ENABLE_REMOTE_COMMANDS=true` en of de auto het ondersteunt |
| Meterstanden komen niet aan | Topic exact `toyota/<VIN>/input/charger_energy`; payload numeriek in kWh |
| Verlies blijft estimated | Geen stand vóór/na de sessie, of topic verkeerd; bekijk de sessiebron |
| Dubbele apparaten | Twee containers met dezelfde client-id; geef elke instantie een unieke id |

# 10. JSON-API

## 10.1 Authenticatie en fouten

- `/healthz` is altijd anoniem.
- Zonder `DASHBOARD_PASSWORD` is de API open op je vertrouwde netwerk.
- Met `DASHBOARD_PASSWORD` gelden dezelfde cookie-sessie en autorisatie als de UI.
- Een locked database geeft `423 Locked` met een korte JSON-melding.
- Fouten hebben de vorm `{"error":"code","message":"..."}`.
- Rate limiting: handmatige refresh is 60 seconden per voertuig; Toyota-limieten blijven gerespecteerd.

## 10.2 Endpoints

| Methode | Pad | Doel |
|---------|-----|------|
| GET | `/healthz` | liveness, `status`, master-key-origin |
| GET | `/api/vehicles` | opgeslagen voertuigen |
| GET | `/api/vehicles/{vin}/latest` | nieuwste snapshot |
| GET | `/api/vehicles/{vin}/trips?from=&to=&limit=` | ritten met energie |
| GET | `/api/vehicles/{vin}/trips.csv?from=&to=` | CSV-export |
| GET | `/api/vehicles/{vin}/energy?days=30` | energie-rapport |
| GET | `/api/vehicles/{vin}/charging/sessions?days=90&limit=` | laadsessies |
| GET | `/api/vehicles/{vin}/charging/{sessionId}/curve` | laadcurve |
| POST | `/api/vehicles/{vin}/charging/{sessionId}/meter` | handmatige meterstand |
| POST | `/api/vehicles/{vin}/energy/charger` | cumulatieve laadmeter |
| POST | `/api/vehicles/{vin}/energy/ambient` | buitentemperatuur |
| POST | `/api/vehicles/{vin}/refresh?wake=true` | handmatige refresh |
| POST | `/api/vehicles/{vin}/commands` | remote command (opt-in) |

Datums zijn `YYYY-MM-DD`; `from` en `to` zijn inclusief. `days` is een periode in dagen (1–365).

## 10.3 Voorbeelden

**Voertuigen en laatste status:**

```bash
curl -s http://localhost:8080/api/vehicles | jq
curl -s http://localhost:8080/api/vehicles/VIN/latest | jq
```

**Ritten met energie:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/trips?from=2026-12-01&to=2026-12-27&limit=50" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/trips.csv?from=2026-12-01&to=2026-12-27" -o trips.csv
```

**Energierapport:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/energy?days=30" | jq '.summary, .budget'
```

Verkorte response:

```json
{
  "summary": {
    "sessionCount": 6,
    "chargedKwh": 184.2,
    "meteredKwh": 202.8,
    "lossKwh": 18.6,
    "lossPercent": 9.2,
    "drivingKwh": 161.7,
    "distanceKm": 903.4,
    "kwhPer100Km": 17.9,
    "cost": 60.84,
    "costPer100Km": 6.73,
    "lastSessionKwh": 25.6,
    "lastSessionLossPercent": 9.9,
    "lastSessionPowerKw": 9.9,
    "estimatedFullRangeKm": 436,
    "lastSessionIsOpen": false
  },
  "budget": {
    "drivingKwh": 161.7,
    "climateKwh": 4.8,
    "standbyKwh": 9.1,
    "chargingLossKwh": 18.6,
    "totalKwh": 194.2
  }
}
```

**Sessies en curve:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/charging/sessions?days=90&limit=20" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/curve" | jq '.count, .points[0:3]'
```

**Meterstanden en temperatuur:**

```bash
curl -X POST http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/meter \
  -H "Content-Type: application/json" -d '{"meterKwh": 28.4}'

curl -X POST http://localhost:8080/api/vehicles/VIN/energy/charger \
  -H "Content-Type: application/json" -d '{"kwh": 12453.7, "source": "charger"}'

curl -X POST http://localhost:8080/api/vehicles/VIN/energy/ambient \
  -H "Content-Type: application/json" -d '{"tempC": 7.5}'
```

**Refresh en commands:**

```bash
curl -X POST "http://localhost:8080/api/vehicles/VIN/refresh?wake=false"
curl -X POST http://localhost:8080/api/vehicles/VIN/commands \
  -H "Content-Type: application/json" -d '{"command":"lock"}'
```

Remote commands geven `403` als `ENABLE_REMOTE_COMMANDS` niet aan staat en `502` bij een Toyota-fout.

# 11. Configuratiereferentie

## 11.1 Environment variables

| Variabele | Default | Betekenis |
|-----------|---------|-----------|
| `TOYOTA_USERNAME` | — | MyToyota e-mail |
| `TOYOTA_PASSWORD` | — | MyToyota wachtwoord |
| `TOYOTA_API_KEY` | publieke OneApp-key | Overschrijven als Toyota roteert |
| `TOYOTA_TIMEOUT_SECONDS` | `60` | HTTP-timeout |
| `DASHBOARD_DATA_DIR` | `/data` | Database, token-cache en master.key |
| `SHARPCOREDB_PASSWORD` | unset | Master key; sterkste optie |
| `DASHBOARD_PASSWORD` | unset | UI/API-login |
| `ENABLE_REMOTE_COMMANDS` | `false` | Slot/klimaat/charge_now |
| `SYNC_INTERVAL_MINUTES` | `5` | Pollinterval |
| `TRIP_LOOKBACK_DAYS` | `30` | Rit-importvenster |
| `SNAPSHOT_RETENTION_DAYS` | `365` | Bewaartermijn snapshots |
| `SERVICE_INTERVAL_KM` | `15000` | Serviceherinnering |
| `EV_BATTERY_CAPACITY_KWH` | `64` | Fallback-capaciteit |
| `ELECTRICITY_PRICE_PER_KWH` | `0.30` | Prijs per kWh |
| `EV_AC_EFFICIENCY` | `88` | AC-rendement (%) |
| `EV_DC_EFFICIENCY` | `95` | DC-rendement (%) |
| `ENERGY_LOOKBACK_DAYS` | `90` | Analysevenster (max. 120) |
| `MAP_TILES` | `true` | OSM-tegels onder de routekaart |
| `HOMEASSISTANT__MQTT__HOST` | unset | Brokerhost; leeg = uit |
| `HOMEASSISTANT__MQTT__PORT` | `1883` | Brokerpoort |
| `HOMEASSISTANT__MQTT__USERNAME` | unset | Brokergebruiker |
| `HOMEASSISTANT__MQTT__PASSWORD` | unset | Brokerwachtwoord |
| `HOMEASSISTANT__MQTT__DISCOVERY_PREFIX` | `homeassistant` | Discovery-prefix |
| `HOMEASSISTANT__MQTT__BASE_TOPIC` | `toyota` | State-prefix |
| `TZ` | systeem | Weergave van lokale tijd |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Luisterpoort in de container |

Alleen voor ontwikkeling: `TOYOTA_CREDENTIALS_DIR` wijst naar een map met
`ToyotaClientUsername.txt` en `ToyotaClientPassword.txt`; in Productie wordt dit genegeerd.

## 11.2 Add-on-opties

| Optie | Type | Default |
|-------|------|---------|
| `toyota_username` / `toyota_password` | str/password | leeg |
| `database_password` | password | leeg |
| `dashboard_password` | password | leeg |
| `enable_remote_commands` | bool | `false` |
| `sync_interval_minutes` | int 1–1440 | `5` |
| `trip_lookback_days` | int 1–120 | `30` |
| `snapshot_retention_days` | int 7–3650 | `365` |
| `service_interval_km` | int | `15000` |
| `ev_battery_capacity_kwh` | float 5–250 | `64` |
| `electricity_price_per_kwh` | float 0–10 | `0.30` |
| `ev_ac_efficiency` | float 50–100 | `88` |
| `ev_dc_efficiency` | float 50–100 | `95` |
| `energy_lookback_days` | int 7–120 | `90` |
| `mqtt_host` | str | leeg |
| `mqtt_port` | port | `1883` |
| `mqtt_username` / `mqtt_password` | str/password | leeg |
| `mqtt_discovery_prefix` | str | `homeassistant` |

De appversie is `1.7.0`; de UI loopt via Home Assistant ingress. Gebruik
`mqtt_host: core-mosquitto` voor de Mosquitto-app. De optionele `8080/tcp`-poort staat standaard uit;
stel `dashboard_password` in voordat je directe toegang inschakelt.

## 11.3 Precedentie

```text
Settings in de database
    > environment variables
        > add-on options (/data/options.json)
            > appsettings.json
```

De UI toont bij **Toyota account** welke bron effectief is. Een opgeslagen account overschrijft de
env-waarden; "Remove stored account" zet ze weer uit.

## 11.4 Retentie en opslag

| Data | Retentie |
|------|----------|
| Snapshots | `SNAPSHOT_RETENTION_DAYS` (365) |
| Sync-runs | 30 dagen |
| Sessies, meterstanden, temperaturen | mee met snapshot-retentie |
| Ritten | oneindig (klein) |
| Overrides | blijven staan |

Bij 5 minuten pollen ontstaan ongeveer 288 snapshots per dag. Verhoog het interval naar 10–15 minuten
als je Toyota-limieten of schijfruimte wilt sparen; laadsessies en ritten blijven werken, alleen de
resolutie wordt grover.

## 11.5 Aanbevolen tuning

| Situatie | Advies |
|----------|--------|
| Raspberry Pi / NAS | `SYNC_INTERVAL_MINUTES=10`, retentie 365 |
| Alleen energie-analyse | `ENERGY_LOOKBACK_DAYS=90`, `MAP_TILES=false` |
| Grootverbruiker / veel ritten | retentie 730, maar let op DB-grootte |
| Toyota rate limit | interval 10–15 min; geen `wake` in achtergrond |
| Twee auto's | één account, beide VIN's; aparte capaciteit per auto |
| Prijs verandert vaak | publiceer `electricity_price` via MQTT |

# 12. Beheer, back-up en upgrades

## 12.1 Logs en health

```bash
docker compose logs -f --tail=200
curl -s http://localhost:8080/healthz | jq
```

`/healthz` meldt onder meer:

- `status`: `healthy`, `degraded` of `locked`;
- de master-key-origin (`Environment`, `Configuration`, `KeyFile`, `GeneratedKeyFile`, `Missing`);
- of de database bereikbaar is.

De container-healthcheck gebruikt dezelfde route via `dotnet … --healthcheck`; er is geen curl in de image.

## 12.2 Back-up en herstel

Stop de container zodat het databasebestand consistent is:

```bash
docker compose stop
rm -rf toyota-data-backup && mkdir toyota-data-backup
docker cp toyota-dashboard:/data/. toyota-data-backup/
docker compose start
```

Terugzetten:

```bash
docker compose stop
docker cp toyota-data-backup/. toyota-dashboard:/data/
docker compose start
```

De database is AES-256-GCM versleuteld. Zonder `SHARPCOREDB_PASSWORD` of `master.key` is een back-up
niet te openen. Bewaar de sleutel apart van de back-up.

## 12.3 Upgraden

```bash
docker compose pull
docker compose up -d
```

Het schema wordt bij het starten idempotent toegepast. Nieuwe tabellen verschijnen automatisch; bestaande
snapshots en ritten blijven behouden. Maak vóór een grote sprong altijd een back-up.

De gepubliceerde image heeft tags:

- `latest` — nieuwste `master`;
- `1.7.0` — versie;
- `sha-<commit>` — reproduceerbaar.

Voor productie kun je het beste een versie-tag of digest gebruiken in plaats van `latest`.

## 12.4 Resourcegebruik en databasesrootte

- Image: ongeveer 398 MB.
- RAM: 150–400 MB in normaal gebruik, afhankelijk van Blazor-sessies.
- Database: vooral snapshots. 5 minuten pollen ≈ 288 rijen per dag; 365 dagen ≈ 105k rijen.
- Verhoog het interval of verlaag de retentie als schijfruimte een probleem is.
- Draai geen twee containers op dezelfde `/data`-map; SharpCoreDB is single-writer.

## 12.5 Resetten

Verwijder bij een volledige reset de stack en het named datavolume. Dit is onomkeerbaar:

```bash
docker compose down -v   # let op: database + master.key weg
docker compose up -d
```

# 13. Beveiliging en privacy

## 13.1 Database en secrets

- SharpCoreDB-bestand: AES-256-GCM.
- Toyota- en MQTT-wachtwoorden: extra AES-256-GCM-laag met PBKDF2-SHA256 (210.000 iteraties,
  per-install salt), bovenop de databaseversleuteling.
- Wachtwoorden worden nooit gelogd, nooit teruggetoond en niet door de API teruggegeven.
- De master key komt uit env, add-on-optie, `master.key` of het unlock-scherm.
- Zonder key start de app **locked**; de API antwoordt `423`.

## 13.2 Webbeveiliging

- SafeWebCore Blazor/WebSocket-preset: CSP met nonce, HSTS, frame-ancestors, A+ headers.
- Geen third-party assets behalve optionele OpenStreetMap-tegels.
- `MAP_TILES=false` verwijdert de CSP-uitzondering en de externe tile-requests.
- Geen inline styles; de gauge en charts zijn SVG/progress-elementen.
- Optionele cookie-login met constante-tijd vergelijking en 12 uur sliding expiry.
- Remote commands zijn opt-in en vragen een bevestiging.

## 13.3 Wat verlaat de container?

| Doel | Wanneer | Data |
|------|---------|------|
| Toyota | elke sync | account, VIN, status |
| MQTT-broker | bij publicatie | status, energie, locatie in de JSON-dump |
| OpenStreetMap | als je een route opent en `MAP_TILES=true` | tile-verzoeken met het ruwe kaartgebied |
| Weer/laadpaal | alleen als jij het publiceert | temperatuur/kWh via MQTT |

Er is geen analytics-, telemetry- of cloudservice van de makers. De JSON-dump bevat locatie en energie;
zet MQTT dus alleen op een broker die je vertrouwt.

## 13.4 Toyota-API en 12V-batterij

- Het dashboard leest standaard de gateway-cache; het wekt de auto niet voor elke poll.
- Alleen een handmatige refresh met `wake=true` vraagt een echte wake aan.
- Te agressief pollen kan Toyota-rate-limits of 12V-drain veroorzaken. Gebruik 5–15 minuten.
- Remote commands kunnen de auto fysiek bedienen; gebruik ze bewust.

## 13.5 Kwetsbaarheden melden

Meld beveiligingsproblemen privé via
<https://github.com/MPCoreDeveloper/SharpToyotaClient/security/advisories/new>, niet in een publieke
issue. Zie [SECURITY.md](../SECURITY.md).

# 14. Troubleshooting

## 14.1 Symptomen en oplossingen

| Symptoom | Waarschijnlijke oorzaak | Oplossing |
|----------|-------------------------|-----------|
| Login bij Toyota mislukt | verkeerd wachtwoord, MFA, regio | controleer MyToyota-web; gebruik EU-account; bekijk logs |
| Geen voertuigen | account zonder auto of API-fout | `/api/vehicles`, logs op 401/403 |
| Alles blijft leeg | eerste sync nog niet klaar | wacht of druk **Refresh now** |
| `Stale`-badge | auto slaapt of gateway-cache oud | handmatige refresh; geen 12V-wake forceren |
| Database locked | geen master key | `SHARPCOREDB_PASSWORD` of `/unlock` |
| Verkeerd master-wachtwoord | andere key dan bij aanmaak | gebruik de oorspronkelijke sleutel; database is niet te openen zonder |
| API `423` | database locked | unlock in de UI |
| API `401` | login vereist | log in of verwijder `DASHBOARD_PASSWORD` |
| Refresh `429` | throttle | wacht 60 seconden |
| Geen MQTT-apparaat | broker/credentials/discovery | logs op `MQTT connected`; `mosquitto_sub` |
| Geen laadsessies | geen actieve `CHARGING`-snapshot | controleer syncinterval en Toyota-status |
| Verlies blijft `estimated` | geen meterstand vóór/na sessie | wallbox-counter of handmatige waarde |
| Geen temperatuurbuckets | geen ambient-input | publiceer `input/ambient_temperature` |
| Geen laadcurve | te weinig snapshots/SOC-stappen | kijk na een langere sessie; DC werkt beter |
| Container unhealthy | app start niet of DB/poort | `docker logs`, `/healthz`, datadirrechten |
| Poort onbereikbaar | host-poort bezet/firewall | kies andere hostpoort, controleer firewall |
| Hoog CPU/geheugen | te korte sync, grote DB, veel tabs | interval omhoog, retentie omlaag, container herstarten |
| Remote command `403` | commands uit | `ENABLE_REMOTE_COMMANDS=true` |
| HA add-on geen UI | ingress/poort | Open Web UI; controleer add-on-log |

## 14.2 Nuttige commando's

```bash
docker compose ps
docker compose logs -f --tail=200
docker exec -it toyota-dashboard dotnet SharpToyotaClient.Dashboard.dll --healthcheck
curl -s http://localhost:8080/healthz | jq
curl -s http://localhost:8080/api/vehicles | jq
mosquitto_sub -h <broker> -t 'homeassistant/#' -v
mosquitto_sub -h <broker> -t 'toyota/<vin>/state' -v
```

## 14.3 Veelgemaakte denkfouten

- **"Het verlies is 0%"** — dan is er geen meter en is de schatting (bijna) gelijk aan de accu-energie;
  kijk naar de bronbadge.
- **"Mijn verbruik is 12 kWh/100 km"** — controleer de capaciteit; een te lage capaciteit geeft te lage
  kWh en dus te laag verbruik.
- **"De curve is leeg"** — SOC verandert in hele procenten; bij een korte AC-sessie zijn er te weinig
  positieve intervallen.
- **"De auto is offline"** — Toyota's gateway-cache kan verouderd zijn; het dashboard toont dat als
  stale, niet als fout.

# 15. Development en tests

## 15.1 Vereisten

- .NET SDK **11.0.101** (zie `global.json`)
- C# 15
- Node is niet nodig voor de dashboard-UI
- Python 3 met `markdown`, `pypdf` en `fpdf2` voor de PDF-handleiding
- Chrome of Edge voor de PDF-generatie

## 15.2 Bouwen en testen

```bash
dotnet build SharpToyotaClient.slnx
dotnet test tests/SharpToyotaClient.Dashboard.Tests
dotnet test tests/SharpToyotaClient.Tests --filter "FullyQualifiedName~OfflineUnitTests"
```

De dashboard-suite bevat 119 offline tests (EV-engine, repositories, MQTT-payloads, pagina-rendering,
security). De client-suite heeft 10 offline unittests; integratietests vragen Toyota-credentials.

## 15.3 Lokaal draaien

```powershell
.\scripts\run-dashboard-dev.ps1
```

Of handmatig:

```powershell
$env:SHARPCOREDB_PASSWORD = "local-dev-password"
$env:DASHBOARD_DATA_DIR   = "$env:TEMP\toyota-dash-data"
dotnet run --project src/SharpToyotaClient.Dashboard
```

Zonder Toyota-credentials start de app toch; `/healthz` is `degraded` en de sync faalt met een duidelijke
melding.

## 15.4 Projectstructuur

```text
src/
  SharpToyotaClient/                 # Toyota-clientbibliotheek
  SharpToyotaClient.Dashboard/       # Blazor + SharpCoreDB + MQTT
    Components/Pages/                # Home, Energy, Trips, Statistics, Settings
    Data/                            # records, schema, repositories, EV-profiel
    Services/                        # sync, EV-engine, analytics, HA
    Endpoints/                       # JSON-API en health
  SharpToyotaClient.Demo.Console.App/
tests/
  SharpToyotaClient.Tests/
  SharpToyotaClient.Dashboard.Tests/
docs/
  MANUAL.md                          # bron van deze handleiding
  manual.css                         # print-stylesheet
  *.md                               # detaildocumentatie
scripts/
  build-manual.py                    # Markdown -> HTML -> PDF
  build-manual.ps1
```

## 15.5 De handleiding opnieuw genereren

```powershell
python scripts/build-manual.py              # Nederlands
python scripts/build-manual.py --language en # Engels
# of:
.\scripts\build-manual.ps1
```

Het script leest de versie uit de dashboard-csproj, maakt `docs/manual.html` (of
`docs/manual-en.html`), print met Chrome/Edge naar PDF, stampt paginanummers en schrijft
`docs/SharpToyotaDashboard-Manual-<versie>.pdf` of
`docs/SharpToyotaDashboard-Manual-EN-<versie>.pdf`.

Opties:

```bash
python scripts/build-manual.py --output docs/manual-preview.pdf --no-stamp
python scripts/build-manual.py --language en --output docs/manual-en-preview.pdf --no-stamp
python scripts/build-manual.py --browser "C:\Program Files\Google\Chrome\Application\chrome.exe"
```

## 15.6 Container publiceren

De workflow `.github/workflows/container.yml` bouwt en pusht bij een push naar `master`:

- platforms `linux/amd64` en `linux/arm64`;
- tags `latest`, versie en `sha-<commit>`;
- GHCR-package wordt publiek gemaakt;
- buildx-cache via GitHub Actions.

Lokaal:

```bash
docker build -t ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev .
docker run --rm -p 8080:8080 -e SHARPCOREDB_PASSWORD=test ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev
```

## 15.7 Conventies

- Async all the way, `CancellationToken` op alle I/O.
- Nullable reference types aan.
- XML-docs op publieke typen/methoden.
- Pure berekeningen in `EvEnergy`; geen database/network in die klasse.
- Nieuwe afgeleide data hoort in een repository en moet idempotent te reconstrueren zijn.
- Nieuwe MQTT-payloads en pagina's krijgen offline tests.

# 16. FAQ en begrippen

## 16.1 Veelgestelde vragen

**Werkt dit met een andere Toyota EV dan een bZ4X?**
Ja, zolang de MyToyota-API bruikbare EV-status levert. Het dashboard gebruikt een generiek model; het
EV-profiel vult alleen defaults (kies de juiste uitvoering of stel de bruikbare capaciteit per auto in).

**Werkt het met een hybride of benzineauto?**
Technisch kan de client data ophalen, maar het dashboard is EV-first: brandstofvelden worden niet getoond
of geëxporteerd. Zonder SOC/laaddata blijven de energieterzichten leeg.

**Plant het routes zoals ABRP?**
Nee. Het meet en analyseert je werkelijke gebruik, laadverlies, laadcurve en accuconditie. Het is een
dashboard, geen routeplanner.

**Hoe nauwkeurig is het?**
De grootste onzekerheid is de accucapaciteit en de 1%-SOC-resolutie. Met een correcte capaciteit en een
wallbox-counter is het laadverlies goed meetbaar; zonder meter is het een schatting.

**Verstuurt het data naar de cloud?**
Alleen naar Toyota (voor de API), je eigen MQTT-broker en optioneel OpenStreetMap voor kaarttiles. Er is
geen analytics- of telemetrydienst van de makers.

**Verhoogt het de 12V-drain?**
Het dashboard leest standaard de gateway-cache en wekt de auto niet voor elke poll. Alleen een handmatige
refresh met `wake=true` vraagt een echte wake. Te frequent pollen is sowieso onverstandig.

**Waarom is mijn laadverlies 0 of estimated?**
Zonder wallbox-counter of handmatige meterstand is er geen gemeten energie. De badge toont de bron. Zie
hoofdstuk 8.

**Kan ik meerdere auto's volgen?**
Ja, op één Toyota-account. Elk voertuig krijgt eigen snapshots, sessies, profiel en MQTT-apparaat.

**Werkt het als Home Assistant-app?**
Ja, als add-on én als losse Docker-container met MQTT-discovery.

**Kan ik zonder MQTT?**
Ja. De webapp en API werken volledig; alleen de HA-integratie en input-topics vervallen.

**Hoe exporteer ik data?**
Ritten als CSV via de knop of `/api/vehicles/{vin}/trips.csv`. De volledige JSON-state staat op MQTT.

**Hoe verwijder ik alles?**
Stop de container en verwijder de datamap. Dat wist database, sleutel en historie. Maak eerst een back-up.

**Moet ik de container elke keer updaten?**
Nee. `docker compose pull && docker compose up -d` volstaat; de workflow publiceert nieuwe images.

**Waarom staat het benzineverbruik niet in de CSV?**
Omdat het dashboard EV-first is. De CSV bevat `energy_kwh` en `kwh_per_100km`.

## 16.2 Begrippen

| Begrip | Betekenis |
|--------|-----------|
| **SOC** | State of Charge: accupercentage |
| **Bruikbaar / bruto** | Netto kWh dat je kunt gebruiken vs. totale pakketcapaciteit |
| **kWh/100 km** | Energieverbruik, de EV-tegenhanger van l/100 km |
| **AC / DC** | Wisselstroom (thuis/wallbox) vs. gelijkstroom (snelladen) |
| **Laadverlies** | Energie die de laadpaal levert maar niet in de accu aankomt |
| **Meterstand** | Cumulatieve kWh-teller van de laadpaal |
| **Vampire drain / standby** | Energieverlies terwijl de auto geparkeerd staat |
| **Preconditioning** | Klimaat/accu voorbereiden vóór vertrek of snelladen |
| **Taper** | Afname van laadvermogen bij hogere SOC |
| **MQTT** | Lichtgewicht berichtenprotocol voor HA en IoT |
| **Retained** | Broker bewaart het laatste bericht voor nieuwe abonnees |
| **Discovery** | HA maakt entiteiten automatisch aan uit een config-topic |
| **JSON-dump** | Volledige state van één auto op één topic |
| **Snapshot** | Eén statusmeting op een tijdstip |
| **Sessie** | Aaneengesloten laadperiode |
| **Bucket** | Gegroepeerde temperatuur- of snelheidsklasse |
| **Master key** | Wachtwoord dat de database ontsleutelt |
| **Retentie** | Hoe lang historie bewaard blijft |
| **WLTP / referentie** | Gestandaardiseerd verbruik als vergelijkingspunt |
| **BMS / SoH** | Battery Management System / State of Health; het dashboard schat alleen indirect |

# Bijlage A — Checklist eerste installatie

- [ ] Docker/Compose aanwezig; juiste architectuur (amd64/arm64).
- [ ] `.env` met Toyota-account en sterk `SHARPCOREDB_PASSWORD`.
- [ ] `docker compose up -d` en `/healthz` = 200.
- [ ] Eerste sync levert een voertuig en een snapshot.
- [ ] **Settings → EV energy**: profiel, capaciteit, prijs, AC/DC-rendement.
- [ ] Optioneel: MQTT ingesteld en HA-apparaat verschenen.
- [ ] Optioneel: wallbox-counter op `input/charger_energy`.
- [ ] Optioneel: buitentemperatuur op `input/ambient_temperature`.
- [ ] Back-up van het `toyota-data`-volume en de master key gemaakt.
- [ ] Remote commands alleen aan als je ze echt nodig hebt.

# Bijlage B — MQTT quick reference

```text
State:     toyota/<vin>/sensor/<object>
Binary:    toyota/<vin>/binary_sensor/<object>
Location:  toyota/<vin>/device_tracker/location
Lock:      toyota/<vin>/lock/state  /  set
Climate:   toyota/<vin>/switch/climate/state  /  set
Refresh:   toyota/<vin>/button/refresh/set
Dump:      toyota/<vin>/state
Inputs:    toyota/<vin>/input/charger_energy
           toyota/<vin>/input/ambient_temperature
           toyota/<vin>/input/electricity_price
Bridge:    toyota/bridge/availability
```

# Bijlage C — API quick reference

```text
GET  /healthz
GET  /api/vehicles
GET  /api/vehicles/{vin}/latest
GET  /api/vehicles/{vin}/trips?from=&to=&limit=
GET  /api/vehicles/{vin}/trips.csv?from=&to=
GET  /api/vehicles/{vin}/energy?days=30
GET  /api/vehicles/{vin}/charging/sessions?days=90&limit=
GET  /api/vehicles/{vin}/charging/{sessionId}/curve
POST /api/vehicles/{vin}/charging/{sessionId}/meter     {"meterKwh": 28.4}
POST /api/vehicles/{vin}/energy/charger                 {"kwh": 12453.7, "source": "charger"}
POST /api/vehicles/{vin}/energy/ambient                 {"tempC": 7.5}
POST /api/vehicles/{vin}/refresh?wake=true
POST /api/vehicles/{vin}/commands                       {"command": "lock"}
```

# Bijlage D — Links en disclaimer

- Repository: <https://github.com/MPCoreDeveloper/SharpToyotaClient>
- Container: <https://github.com/MPCoreDeveloper/SharpToyotaClient/pkgs/container/sharp-toyota-dashboard>
- Issues: <https://github.com/MPCoreDeveloper/SharpToyotaClient/issues>
- Security: <https://github.com/MPCoreDeveloper/SharpToyotaClient/security/advisories/new>
- Home Assistant: <https://www.home-assistant.io/>
- OpenStreetMap: <https://www.openstreetmap.org/copyright>

Dit is een onafhankelijk communityproject en is niet verbonden aan, goedgekeurd door of ondersteund door
Toyota Motor Corporation. Alle productnamen en handelsmerken zijn eigendom van hun respectievelijke
eigenaren. Gebruik op eigen risico en binnen de voorwaarden van Toyota Connected Services.
















