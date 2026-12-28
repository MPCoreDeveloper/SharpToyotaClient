# SharpCoreDB in this project

SharpToyotaDashboard is deliberately built as the reference application ("dogfood") for
[SharpCoreDB](https://github.com/MPCoreDeveloper/SharpCoreDB). This page records **what we use, why it
matters, and what we found** — including the parts that did not work on the first try, because those
are the most useful thing a reference application can publish.

---

## 1. Why an encrypted single file

The dashboard collects the most sensitive data a household owns: where the car is, when it drives,
how much energy it uses, and the MyToyota credentials that can unlock and start it.

| Requirement | How SharpCoreDB meets it |
|---|---|
| No plaintext on disk | page-level **AES-256-GCM**; a hex dump of `toyota.scdb` shows ciphertext, not trips |
| No native dependency | the storage and crypto layers are managed .NET — the container stays `linux/amd64` + `linux/arm64` with no SQLCipher build |
| Crash safety | ACID transactions, WAL and crash-atomic commits; an interrupted sync is replayed, not half-applied |
| One volume | `/data` holds the database, `master.key`, and the cached OpenStreetMap tiles — a backup is a file copy |
| Growth path | the same data model runs embedded, over ADO.NET/EF Core, or against `SharpCoreDB.Server` (gRPC / PostgreSQL wire) without a rewrite |

Nothing else in the stack would give us encryption **and** a single file **and** no native binaries at
the same time: SQLite needs SQLCipher (native, per-architecture) for the first, and a server database
gives up the second.

---

## 2. What we store

| Table | Content | Engine feature it exercises |
|---|---|---|
| `vehicles`, `vehicle_snapshots` | fleet and the 5-minute telemetry history | `ON CONFLICT` upserts, composite indexes, range scans |
| `trips`, `trip_energy` | trips and the derived kWh | joins in the repository layer, `COALESCE`, aggregate queries |
| `ambient_temperatures`, `trip_weather` | outside temperature per hour and per trip | time-range indexes, idempotent backfill |
| `app_settings`, `app_secrets` | configuration and **encrypted** credentials | `SecretProtector` on top of the encrypted file |
| `trip_vectors` | 13-dimension trip feature vectors | **`VECTOR(13)` column + HNSW index + `vec_distance_cosine`** |

The schema is applied from `Data/DashboardSchema.cs` on every start, so an existing database is
upgraded in place.

---

## 3. The vector engine: "similar trips"

### 3.1 Why a vector at all

The Trips page already compares a trip with the *average* of its recurring route. That answers "is this
commute normal?", not "which trips feel like this one?". Averages hide the interesting cases: a winter
motorway run with headwind at 5 °C is not the average of a summer holiday drive, even on the same road.

A feature vector solves that with the data the car already reports — **no embedding model, no API key,
no data leaving the house**:

| # | Dimension | Source | Normalisation |
|---:|---|---|---|
| 1 | distance | `trips.distance_km` | `log10(1+km)/3` |
| 2 | duration | `trips.duration_minutes` | `min(1, min/240)` |
| 3 | average speed | `trips.avg_speed_kmh` | `min(1, v/130)` |
| 4 | maximum speed | `trips.max_speed_kmh` | `min(1, v/160)` |
| 5 | consumption | `trip_energy.kwh_per_100km` | `min(1, c/40)` |
| 6 | SOC drop | `trip_energy.start_soc - end_soc` | `min(1, abs/100)` |
| 7–8 | hour of day | `trips.started_utc` | `sin`, `cos` of the 24 h angle |
| 9 | weekday | `trips.started_utc` | `dayOfWeek/6` |
| 10–11 | start position | `trips.start_lat/lon` | `/90`, `/180` |
| 12–13 | driving bearing | start → end | `sin`, `cos` of the compass angle |

Every component is bounded, so cosine similarity is meaningful and a single dimension cannot dominate.
The implementation is `Services/Planning/TripEmbedding.cs` (`TripFeatureVector`).

### 3.2 Schema

```sql
CREATE TABLE IF NOT EXISTS trip_vectors (
    trip_id       TEXT PRIMARY KEY,
    vin           TEXT,
    embedding     VECTOR(13),
    features_json TEXT,
    computed_utc  TEXT
);
```

The HNSW index is **not** part of the schema. It is created by
`TripVectorRepository.EnsureVectorIndexAsync` once the table holds rows, for the reason in §4.1:

```sql
CREATE VECTOR INDEX ix_trip_vectors_embedding ON trip_vectors (embedding) USING HNSW;
```


### 3.3 The ranking query

```sql
SELECT trip_id
FROM   trip_vectors
ORDER  BY vec_distance_cosine(embedding, '[0.52,0.29,0.69,…]')
LIMIT  100;
```

Two deliberate choices:

* **No `WHERE`.** The optimizer rewrites exactly the `ORDER BY vec_distance_*(col, vector) LIMIT k`
  shape into an HNSW top-k search. A filtered variant falls back to a table scan, and (see §4.2) that
  scan returns rows *unordered* instead of sorted. The vehicle filter is therefore applied in C# over
  the ranked ids; with one or two cars in a household a budget of 50–200 ids costs nothing.
* **The query vector is inlined** as a bracketed literal produced by `TripFeatureVector.ToLiteral`
  (invariant decimals only, no user input), because the SQL function expects a literal.

The similarity **score** is recomputed in managed code (`TripFeatureVector.Cosine`) for the returned
neighbours, per §4.2.

### 3.4 API

| Endpoint | Purpose |
|---|---|
| `POST /api/vehicles/{vin}/trips/vectors/refresh` | rebuild the last 180 days of vectors and ensure the HNSW index; returns `{ vectors, indexed, windowDays }` |
| `GET /api/vehicles/{vin}/trips/{tripId}/similar?limit=5` | the nearest trips, with `similarity` (0–1), distance, duration and consumption |

The service behind it is `Services/Planning/TripSimilarityService.cs`; the storage layer is
`Data/TripVectorRepository.cs`.

---

## 4. What we found (and reported upstream)

Both findings were reproduced against `SharpCoreDB` **2.3.21** + `SharpCoreDB.VectorSearch` **2.3.21**
on .NET 11 and are filed as
[MPCoreDeveloper/SharpCoreDB#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056).

### 4.1 An index on an empty table guesses 1536 dimensions

```sql
CREATE TABLE t (id TEXT PRIMARY KEY, embedding VECTOR(3));
CREATE VECTOR INDEX ix ON t (embedding) USING HNSW;   -- succeeds …
INSERT INTO t VALUES ('a', '[1,0,0]');                -- stored as Single[3]
SELECT id FROM t ORDER BY vec_distance_cosine(embedding, '[1,0,0]') LIMIT 3;
-- ArgumentException: Query vector has 3 dimensions, index requires 1536
```

The engine falls back to the OpenAI embedding size when it cannot detect a dimension, instead of using
the `VECTOR(n)` declaration that the DDL already carries. The error arrives long after the DDL that
caused it.

**Workaround here:** the index is created lazily, after the first batch of vectors exists. If the shape
of the table ever changes, drop `ix_trip_vectors_embedding` and re-run the refresh endpoint.

### 4.2 A distance function in a `SELECT` list is not evaluated

```sql
SELECT id, vec_distance_cosine(embedding, embedding) AS d FROM probe_vectors;
-- returns: id, label, embedding   ← every column, no `d` at all
```

`SELECT id, label FROM probe_vectors` projects correctly, and the same distance expression **inside
`ORDER BY` does order correctly** — so the metric works, but it cannot be read back as a value. Without
an index the `ORDER BY` form silently returns unordered rows instead of failing, which is the more
dangerous half of the same problem.

**Workaround here:** ranking comes from the `ORDER BY … LIMIT` path (index-backed), the score is
computed in C# for the handful of returned neighbours, and every test asserts the ordering so a silent
regression fails the build.

### 4.3 Smaller things

* `CREATE VECTOR INDEX IF NOT EXISTS …` raises
  `InvalidOperationException: CREATE VECTOR INDEX requires: …`. There is no idempotent form, so the
  repository checks `sqlite_master` before creating the index.
* `SqlParser.SetVectorQueryOptimizer` is internal while `VectorQueryOptimizer.CreateScoped(database)`
  is public, so a host with more than one database (our integration tests) cannot scope indexes. The
  tests therefore register `AddVectorSupport()` and accept the process-wide optimizer.

---

## 5. Configuration in this app

```csharp
// Program.cs
builder.Services.AddSharpCoreDB();
builder.Services.AddVectorSupport();          // VECTOR(n) + vec_distance_* + optimizer
builder.Services.AddSingleton<TripVectorRepository>();
builder.Services.AddSingleton<TripSimilarityService>();
```

`AddVectorSupport()` is **not optional** here: without it the `VECTOR(13)` column cannot store an
embedding and the ranking query degrades to an unordered scan. The tests register it in
`TestDatabase` for the same reason.

`VectorSearchOptions` keeps the defaults (`DefaultM`, `EfConstruction`, `EfSearch`, 256 MB index budget)
— a household has a few thousand trips, far below the point where HNSW settings matter.

---

## 6. Roadmap for this integration

| Idea | SharpCoreDB capability | Status |
|---|---|---|
| Similar trips | `VECTOR(n)` + HNSW + `vec_distance_cosine` | **shipped** |
| Search trips by place *and* shape ("Zeeland, windy, ~200 km") | `SharpCoreDB.Search` (BM25) + `SharpCoreDB.HybridSearch` (reciprocal-rank fusion) | next |
| Recurring routes as a graph, "which trips share a corridor?" | `SharpCoreDB.Graph` / `Graph.Advanced` | candidate |
| Multi-process or remote readers (a second dashboard, Grafana) | `SharpCoreDB.Server` (gRPC / PostgreSQL wire) | candidate |
| Planner feedback loop: compare a plan with the closest measured trips | vector engine + `RouteCalibrationModel` | candidate |

The rule we follow: a feature only lands here when it is **useful to an owner of the car**, tested
against a real encrypted database, and documented with its limitations — including the ones above.

## 7. Native versus compatibility

Everything in this page until now talks to SharpCoreDB in **SQLite-shaped SQL**. That is a migration aid the engine
offers its users, not its ceiling. [`SHARPCOREDB-NATIVE.md`](SHARPCOREDB-NATIVE.md) records what the native dialect
and API add on our exact layout (`.scdb`, Native dialect), measured on 2.3.21: batched writes that are 51–125×
faster than per-row statements, `information_schema.indexes`, no-SQL point CRUD, engine telemetry
(`GetStorageStatistics`, `GetCryptoInfo`, `VacuumAsync`), master-password rotation, `EXPLAIN`, `ULID()`, and the
native-only packages (Analytics, BM25 + RRF, Graph, time series, projections) we have not used yet.
