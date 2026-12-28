# Native SharpCoreDB â€” what this dashboard should stop borrowing from SQLite

> Companion to [`SHARPCOREDB.md`](SHARPCOREDB.md). That document explains *why* the dashboard runs on
> SharpCoreDB; this one records *how* it should talk to the engine now that there is **no backwards-compatibility
> requirement**. SharpCoreDB speaks SQLite, PostgreSQL and T-SQL **for users who migrate to it**; the project that
> owns the engine is free to use the native surface, and that surface is larger than any of the three dialects.

Every claim below was measured on **2026-12-28** against **SharpCoreDB 2.3.21**, on a **`.scdb` single-file
database opened with the default (Native) dialect** â€” the exact configuration this dashboard ships. The probe is a
small console app (`AddSharpCoreDB()` + `AddVectorSupport()`, `factory.Create("probe.scdb", password)`) that prints
`OK`/`FAIL` per feature; the numbers are copied from its output, not from documentation.

## 1. The dialect model, in one paragraph

`DatabaseConfig.SqlDialect` selects one of four profiles: `Native` (the default), `Sqlite`, `Postgres`, `TSql`.
The three non-native profiles exist to make a migration land softly â€” the `Sqlite` profile adds 64-bit `INTEGER`
affinity and SQLite's error wording and refuses what SQLite refuses; the `TSql` profile refuses the SQLite
spellings (`LIMIT`, `RETURNING`, `ON CONFLICT`, `PRAGMA`) by name. This application never sets `SqlDialect`, so
every `ON CONFLICT`, `datetime(â€¦)` and `sqlite_master` in our repositories is answered by the **compatibility
surface of the native engine**, not by a second engine. That is fine for SQLite-shaped SQL, but it is not where the
engine's own capabilities live.

## 2. What the engine answered on our layout

| Probe | Result |
|---|---|
| `db.StorageMode` | `SingleFile` |
| `INSERT â€¦ ON CONFLICT (id) DO UPDATE â€¦` | **works** (`updated`) |
| ANSI `MERGE INTO â€¦ WHEN MATCHED THEN UPDATE â€¦` | **works** (`merged`) |
| `CREATE VECTOR INDEX â€¦ ON t (v) USING HNSW` | **works** |
| `SELECT id FROM t ORDER BY vec_distance_cosine(v, '[â€¦]') LIMIT 2` **with** an index | correct order (`a, c`) |
| the same query **without** an index | **insertion order** (`a, b`, while `a, c` is correct) â€” silent, no error |
| `SELECT id, vec_distance_cosine(â€¦) AS d â€¦` | returns **every column** (`id, v, started, note`) and no distance (#1056) |
| `CREATE VECTOR INDEX IF NOT EXISTS â€¦` | refused: `CREATE VECTOR INDEX requires: CREATE VECTOR INDEX name ON table(column) [USING FLAT\|HNSW\|DISKANN]` |
| index on an **empty** `VECTOR(5)` column | builds for **1536** dimensions â†’ `Query vector has 5 dimensions, index requires 1536` |
| `SELECT â€¦ FROM information_schema.indexes` | **works**: `id:BTREE`, `id:BTREE`, `idx_trips_v:HNSW` |
| `information_schema.tables` / `sqlite_master` / `PRAGMA table_info` | all work |
| `SELECT ULID() AS u` + `ULID_TIMESTAMP(u)` | `01MAXY5EG0KE688CVC1Z97GN22 â†’ 2026-12-28T09:02:07.872Z` |
| `EXPLAIN SELECT â€¦` | JSON plan (`version`, `format`, `plan`) |
| `db.ExecuteQueryStruct(sql)` | **`NotSupportedException`** â€” single-file storage only offers the dictionary path |
| `db.ExecuteBatchPrepared(template, sets)` | **`NotSupportedException`** â€” "supported on multi-file (directory) storage" |
| `db.FindByPrimaryKey` / `UpdateByPrimaryKey` / `DeleteByPrimaryKey` | all work (no SQL parsed) |
| `db.Prepare(sql)` + `db.ExecutePrepared(stmt, â€¦)` | works |
| `db.GetLastChanges()` | `1` (after an `UPDATE`) |
| `db.GetStorageStatistics()` | `TotalSize=6 369 280`, `UsedSpace=4 534 272`, `Fragmentation=0 %` |
| `db.VacuumAsync(VacuumMode.Full)` | returns `VacuumResult`, **file stays 6 369 280 B** |
| `db.GetCryptoInfo()` | `FormatVersion=2`, `Aead=Aes256GcmV1`, `Kdf=Pbkdf2Sha256V1`, `KeyId=1` |
| `VectorIndexManager.GetIndex("trips","v")` after the SQL `CREATE VECTOR INDEX` | **`null`** in a plain DI probe (the engine used its own manager instance) |

### The one number that matters most: batched writes

`ExecuteSQL` per row rewrites the table's block on every flush, so it is **quadratic** in the row count. Measured
on the same `.scdb` file, 3 columns, one statement versus `ExecuteBatchSQL`:

| Rows | per statement | `ExecuteBatchSQL` | speed-up |
|---:|---:|---:|---:|
| 200 | 233 ms | 141 ms | 1.7Ã— |
| 800 | 2 213 ms | 43 ms | 51Ã— |
| 2 000 | 6 186 ms | 49 ms | **125.6Ã—** |

A sync that writes a few hundred snapshots and trips currently pays the left column.


## 3. The changes worth making, in order

| # | Change | Where | Why |
|---|---|---|---|
| 1 | `ExecuteBatchSQL` / `ExecuteBatchSQLAsync` for every multi-row write | `SyncCoordinator`, `SnapshotRepository`, `TripRepository`, `EnergyRepository`, `TripWeatherRepository` | measured 51â€“125Ã— at realistic batch sizes; removes the quadratic term |
| 2 | Read `information_schema.indexes` instead of probing `sqlite_master` | `TripVectorRepository.EnsureVectorIndex` | native catalog that also reports `FLAT`/`HNSW`/`DISKANN` and `included_columns` |
| 3 | `FindByPrimaryKey` / `UpdateByPrimaryKey` / `DeleteByPrimaryKey`, `Prepare` + `ExecutePrepared` on the hot single-row paths | `VehicleRepository`, `SecretRepository`, `SettingsRepository` | no parse, no SQL string building, no injection surface |
| 4 | An engine card in Settings: `GetStorageStatistics`, `GetQueryCacheStatistics`, `GetCryptoInfo`, a `VacuumAsync` button | new `EngineEndpoints`, Settings page | native calls we never showed; the owner can see file size, cache hit rate and the active AEAD/KDF |
| 5 | Master-password rotation: `ChangeEncryptionPasswordAsync` (re-wrap, O(1)), `RotateEncryptionKeyAsync` (full re-key), `UpgradeCryptoSuiteAsync` (crypto agility) | Settings page, `DashboardDatabase` | the dashboard can *set* a master password but never rotate it, while the engine has supported both since 2.3.x |
| 6 | `EXPLAIN` JSON plan behind a diagnostics endpoint | `ApiEndpoints` | the plan model is a contract (`version`/`format`/`plan`); we ship no way to see it |
| 7 | `ULID()` / `ULID_TIMESTAMP()` for ids we generate ourselves (energy sessions) | new tables | sortable, coordination-free keys instead of `DateTime.UtcNow.Ticks` strings |

Caveats the probe forced onto the list:

- **`ExecuteBatchSQL` takes literal SQL only** (no parameter dictionary), and `ExecuteBatchPrepared` â€” the
  parameterised form â€” is **directory storage only**. Change #1 therefore needs a value formatter (`'` â†’ `''`,
  ISO-8601 for `DateTimeOffset`, `InvariantCulture` for numbers) plus a unit test that round-trips a value
  containing a quote.

- `ExecuteQueryStruct` is **not** available on `.scdb`, so the zero-allocation read path is off the table for this
  application until single-file storage implements it. Reported, not worked around.

## 4. The vector engine, done natively

- **Index type:** our corpus is a few thousand trips, so `FLAT` is the honest choice â€” exact ranking, no recall
  loss, still SIMD. `HNSW` and `DISKANN` earn their keep at 10âµ+ vectors. The index artifact is persisted with the
  table and restored on reopen, which our lazy-create workaround already benefits from.
- **Knobs:** `AddVectorSupport(o => â€¦)` exposes `MaxDimensions` (set it small â€” 64 covers a trip vector and closes
  the memory-abuse door), `DefaultM`, `DefaultEfConstruction`, `DefaultEfSearch`,
  `DefaultDiskAnnMaxNeighbors`, `DefaultDiskAnnConstructionListSize`, `DefaultDiskAnnQueryListSize`.
- **Scores:** today the only working source of a distance is `ORDER BY vec_distance_*`, so we recompute the score in
  managed code. The native alternative is `IVectorIndex.Search(query, k)` â†’ `VectorSearchResult(long Id, float
  Distance)`, but the probe showed `VectorIndexManager.GetIndex(...)` answering `null` for an index created through
  SQL, because the engine resolves its own manager instance. Until that is one instance (or a documented accessor)
  we keep the `ORDER BY` + recompute path.
- **Correctness precondition:** without an index the same statement silently returns **insertion order**. Our tests
  assert the ranking order, which is the only reason a missing index cannot ship unnoticed.

## 5. Native capabilities we are not using yet

These have **no counterpart** in SQLite, and they are where a migration story ends and a selling point begins. None
is a SQL function â€” they are package APIs (`SharpCoreDB.Analytics`, `.Search`, `.HybridSearch`, `.Graph`,
`.Graph.Advanced`, `.Projections`, `.CQRS`, `.EventSourcing`).

| Capability | What it would give this dashboard |
|---|---|
| `SharpCoreDB.Analytics` â€” 100+ aggregates, `STDDEV`/`VARIANCE`/`PERCENTILE`/`CORRELATION`, OLAP cube + pivot, ML model storage, time-series bucketing | trip statistics without hand-written C# loops; the planner's fit-quality report; consumption percentiles per season |
| TimeSeries engine (`BucketManager`, `Gorilla`/`Delta-of-Delta` codecs, retention, downsampling, time-range pushdown) | `snapshots` is a time series growing with every poll â€” bucketing, compression and retention are its shape |
| `SharpCoreDB.Search` (BM25) and `SharpCoreDB.HybridSearch` (RRF) | "find the trip where I wrote *charging in Utrecht*" next to the vector search (open task T036) |
| `SharpCoreDB.Graph` / `.Graph.Advanced` + `GRAPH_TRAVERSE(table, start, relationship, depth[, strategy])` in SQL | charge-point and route graphs, GraphRAG over trips â€” the traversal is a **SQL table function**, not a C# loop |
| `SharpCoreDB.Projections`, `.CQRS`, `.EventSourcing` | durable read models and an outbox for Home Assistant publishing instead of ad-hoc caching |
| `SharpCoreDB.Server` (gRPC, PostgreSQL wire, REST) | only if the dashboard ever has to serve more than one process |

Two constraints keep this honest: a `.scdb` file has **one storage layout** (`STORAGE = COLUMNAR` is accepted and
ignored â€” SIMD columnar analytics need directory storage), and `STDDEV(â€¦)` is **not** evaluated by the SQL engine,
only by the Analytics API.

## 6. What `.scdb` cannot do (do not design against it)

- No physical index on declared indexes (they are catalogue entries; `UNIQUE` is still enforced) â€” the **vector**
  index is the exception and does build.
- `ExecuteQueryStruct` and `ExecuteBatchPrepared`: directory storage only.
- `BEGIN` / `COMMIT` / `ROLLBACK` / `SAVEPOINT` as SQL text: rejected by name â€” use the API (`WriteAsync` in
  `DashboardDatabase` already does).
- `STORAGE = COLUMNAR`: accepted, ignored.
- The file has a minimum extension (6 369 280 B for the probe database) and `VacuumAsync(Full)` did not shrink it.

## 7. Findings for the engine (beyond issue #1056)

1. **Silent unordered fallback** (reproduced twice): a vector `ORDER BY` without an index returns insertion order
   instead of failing â€” a similarity search becomes an arbitrary `LIMIT`. Already added to
   [#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056).
2. **`information_schema.indexes` reports the primary key twice** (`id:BTREE`, `id:BTREE` in the probe) â€” harmless
   for us, suspicious for a tool that lists indexes.
3. **Documentation drift** in `docs/manual/overview.md` Â§2.3: it claims upserts are absent ("`INSERT OR IGNORE`/
   `INSERT OR REPLACE` are refused, `ON CONFLICT` is parsed but not honoured") and that window functions are only the
   Analytics C# API. Both are contradicted by `CONFORMANCE.md` (D13 upserts, T611 window functions), by
   `docs/storage/SINGLE_FILE_SQL_LIMITATIONS.md` (window functions âœ…, `ON CONFLICT` âœ…) and by this probe
   (`ON CONFLICT â€¦ DO UPDATE` updated a row on a `.scdb` file). The manual is the first thing a new user reads.
4. `ExecuteQueryStruct` and `ExecuteBatchPrepared` answer `NotSupportedException` on single-file storage â€” implement
   them there or state it in the SQL matrix, because both names sound layout-independent.

## 8. Plan

| Phase | Work | Done when |
|---|---|---|
| P1 | batched sync writes + value formatter | suite green, a 2 000-row sync under 100 ms, and a test that round-trips a quoted string |
| P1 | `information_schema.indexes` in the vector repository | the lazy HNSW test still passes and no `sqlite_master` probe is left in `src/` |
| P2 | point CRUD + prepared statements on the hot paths | repository tests unchanged, no single-row `UPDATE â€¦ WHERE id = â€¦` left |
| P2 | engine card (storage, cache, crypto, vacuum) | endpoint + Settings panel + manual section (NL/EN) |
| P3 | password rotation + crypto agility | an integration test that rotates the password and reopens the file |
| P3 | `EXPLAIN` diagnostics endpoint | the endpoint returns `version`/`format`/`plan` for a caller-supplied SELECT |
| P4 | Search/HybridSearch on trips; Analytics for trip statistics | both behind the same API style as the vector endpoints |

Nothing here is a release note: this is the research that decides what the next version contains, and it is
committed before any of it is built.
