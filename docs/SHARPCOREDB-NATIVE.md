# Native SharpCoreDB — what this dashboard should stop borrowing from SQLite

> Companion to [`SHARPCOREDB.md`](SHARPCOREDB.md). That document explains *why* the dashboard runs on
> SharpCoreDB; this one records *how* it should talk to the engine now that there is **no backwards-compatibility
> requirement**. SharpCoreDB speaks SQLite, PostgreSQL and T-SQL **for users who migrate to it**; the project that
> owns the engine is free to use the native surface, and that surface is larger than any of the three dialects.

Every claim below was measured on **2026-12-28** against **SharpCoreDB 2.3.21**, on a **`.scdb` single-file
database opened with the default (Native) dialect** — the exact configuration this dashboard ships. The probe is a
small console app (`AddSharpCoreDB()` + `AddVectorSupport()`, `factory.Create("probe.scdb", password)`) that prints
`OK`/`FAIL` per feature; the numbers are copied from its output, not from documentation.

## 1. The dialect model, in one paragraph

`DatabaseConfig.SqlDialect` selects one of four profiles: `Native` (the default), `Sqlite`, `Postgres`, `TSql`.
The three non-native profiles exist to make a migration land softly — the `Sqlite` profile adds 64-bit `INTEGER`
affinity and SQLite's error wording and refuses what SQLite refuses; the `TSql` profile refuses the SQLite
spellings (`LIMIT`, `RETURNING`, `ON CONFLICT`, `PRAGMA`) by name. This application never sets `SqlDialect`, so
every `ON CONFLICT`, `datetime(...)` and `sqlite_master` in our repositories is answered by the **compatibility
surface of the native engine**, not by a second engine. That is fine for SQLite-shaped SQL, but it is not where the
engine's own capabilities live.

## 2. What the engine answered on our layout

| Probe | Result |
|---|---|
| `db.StorageMode` | `SingleFile` |
| `INSERT ... ON CONFLICT (id) DO UPDATE ...` through `ExecuteSQL` | **works** (`updated`) |
| ANSI `MERGE INTO ... WHEN MATCHED THEN UPDATE ...` through `ExecuteSQL` | **works** (`merged`) |
| `CREATE VECTOR INDEX ... ON t (v) USING HNSW` | **works** |
| `SELECT id FROM t ORDER BY vec_distance_cosine(v, '[...]') LIMIT 2` **with** an index | correct order (`a, c`) |
| the same query **without** an index | **insertion order** (`a, b`, while `a, c` is correct) — silent, no error |
| `SELECT id, vec_distance_cosine(...) AS d ...` | returns **every column** (`id, v, started, note`) and no distance (#1056) |
| `CREATE VECTOR INDEX IF NOT EXISTS ...` | refused: `CREATE VECTOR INDEX requires: CREATE VECTOR INDEX name ON table(column) [USING FLAT\|HNSW\|DISKANN]` |
| index on an **empty** `VECTOR(5)` column | builds for **1536** dimensions → `Query vector has 5 dimensions, index requires 1536` |
| `SELECT ... FROM information_schema.indexes` | **works**: `id:BTREE`, `id:BTREE`, `idx_trips_v:HNSW` |
| `information_schema.tables` / `sqlite_master` / `PRAGMA table_info` | all work |
| `SELECT ULID() AS u` + `ULID_TIMESTAMP(u)` | `01MAXY5EG0KE688CVC1Z97GN22` → `2026-12-28T09:02:07.872Z` |
| `EXPLAIN SELECT ...` | JSON plan (`version`, `format`, `plan`) |
| `db.ExecuteQueryStruct(sql)` | **`NotSupportedException`** — single-file storage only offers the dictionary path |
| `db.ExecuteBatchPrepared(template, sets)` | **`NotSupportedException`** — "supported on multi-file (directory) storage" |
| `db.FindByPrimaryKey` / `UpdateByPrimaryKey` / `DeleteByPrimaryKey` | all work (no SQL parsed) |
| `db.Prepare(sql)` + `db.ExecutePrepared(stmt, ...)` | works |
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
| 200 | 233 ms | 141 ms | 1.7x |
| 800 | 2 213 ms | 43 ms | 51x |
| 2 000 | 6 186 ms | 49 ms | **125.6x** |

A sync that writes a few hundred snapshots and trips currently pays the left column — but see §7: the batch path
is not ready for the statements this application writes.


## 3. The changes worth making, in order

| # | Change | Where | Why |
|---|---|---|---|
| 1 | `ExecuteBatchSQL` / `ExecuteBatchSQLAsync` for every multi-row write | `SyncCoordinator`, `SnapshotRepository`, `TripRepository`, `EnergyRepository`, `TripWeatherRepository` | measured 51-125x at realistic batch sizes; removes the quadratic term — **blocked, see §7.5** |
| 2 | Read `information_schema.indexes` instead of probing `sqlite_master` | `TripVectorRepository.EnsureVectorIndex` | native catalog that also reports `FLAT`/`HNSW`/`DISKANN` and `included_columns` |
| 3 | `FindByPrimaryKey` / `UpdateByPrimaryKey` / `DeleteByPrimaryKey`, `Prepare` + `ExecutePrepared` on the hot single-row paths | `VehicleRepository`, `SecretRepository`, `SettingsRepository` | no parse, no SQL string building, no injection surface |
| 4 | An engine card in Settings: `GetStorageStatistics`, `GetQueryCacheStatistics`, `GetCryptoInfo`, a `VacuumAsync` button | new `EngineEndpoints`, Settings page | native calls we never showed; the owner can see file size, cache hit rate and the active AEAD/KDF |
| 5 | Master-password rotation: `ChangeEncryptionPasswordAsync` (re-wrap, O(1)), `RotateEncryptionKeyAsync` (full re-key), `UpgradeCryptoSuiteAsync` (crypto agility) | Settings page, `DashboardDatabase` | the dashboard can *set* a master password but never rotate it, while the engine has supported both since 2.3.x |
| 6 | `EXPLAIN` JSON plan behind a diagnostics endpoint | `ApiEndpoints` | the plan model is a contract (`version`/`format`/`plan`); we ship no way to see it |
| 7 | `ULID()` / `ULID_TIMESTAMP()` for ids we generate ourselves (energy sessions) | new tables | sortable, coordination-free keys instead of `DateTime.UtcNow.Ticks` strings |

Change #1 is the only one that has to render values into SQL, because `ExecuteBatchSQL` takes statement text and no
parameter dictionary (`ExecuteBatchPrepared`, the parameterised form, is directory storage only). That renderer now
exists and is pinned: `Data/SqlLiteral.cs` plus `SqlLiteralTests` (10 cases: `NULL`, booleans, doubled quotes,
newlines, invariant numbers, scientific notation, refusal of `NaN`/infinity), and
`DashboardDatabase.WriteBatchAsync` wrapped in one gate acquisition. What is *not* enabled is the use of it from the
repositories, for the reasons in §7.

## 4. The vector engine, done natively

- **Index type:** our corpus is a few thousand trips, so `FLAT` is the honest choice — exact ranking, no recall
  loss, still SIMD. `HNSW` and `DISKANN` earn their keep at 10^5+ vectors. The index artifact is persisted with the
  table and restored on reopen, which our lazy-create workaround already benefits from.
- **Knobs:** `AddVectorSupport(o => ...)` exposes `MaxDimensions` (set it small — 64 covers a trip vector and closes
  the memory-abuse door), `DefaultM`, `DefaultEfConstruction`, `DefaultEfSearch`, `DefaultDiskAnnMaxNeighbors`,
  `DefaultDiskAnnConstructionListSize`, `DefaultDiskAnnQueryListSize`.
- **Scores:** today the only working source of a distance is `ORDER BY vec_distance_*`, so we recompute the score in
  managed code. The native alternative is `IVectorIndex.Search(query, k)` → `VectorSearchResult(long Id, float
  Distance)`, but the probe showed `VectorIndexManager.GetIndex(...)` answering `null` for an index created through
  SQL, because the engine resolves its own manager instance. Until that is one instance (or a documented accessor)
  we keep the `ORDER BY` + recompute path.
- **Correctness precondition:** without an index the same statement silently returns **insertion order**. Our tests
  assert the ranking order, which is the only reason a missing index cannot ship unnoticed.

## 5. Native capabilities we are not using yet

These have **no counterpart** in SQLite, and they are where a migration story ends and a selling point begins. None
is a SQL function — they are package APIs (`SharpCoreDB.Analytics`, `.Search`, `.HybridSearch`, `.Graph`,
`.Graph.Advanced`, `.Projections`, `.CQRS`, `.EventSourcing`).

| Capability | What it would give this dashboard |
|---|---|
| `SharpCoreDB.Analytics` — 100+ aggregates, `STDDEV`/`VARIANCE`/`PERCENTILE`/`CORRELATION`, OLAP cube + pivot, ML model storage, time-series bucketing | trip statistics without hand-written C# loops; the planner's fit-quality report; consumption percentiles per season |
| TimeSeries engine (`BucketManager`, `Gorilla`/`Delta-of-Delta` codecs, retention, downsampling, time-range pushdown) | `snapshots` is a time series growing with every poll — bucketing, compression and retention are its shape |
| `SharpCoreDB.Search` (BM25) and `SharpCoreDB.HybridSearch` (RRF) | "find the trip where I wrote *charging in Utrecht*" next to the vector search (open task T036) |
| `SharpCoreDB.Graph` / `.Graph.Advanced` + `GRAPH_TRAVERSE(table, start, relationship, depth[, strategy])` in SQL | charge-point and route graphs, GraphRAG over trips — the traversal is a **SQL table function**, not a C# loop |
| `SharpCoreDB.Projections`, `.CQRS`, `.EventSourcing` | durable read models and an outbox for Home Assistant publishing instead of ad-hoc caching |
| `SharpCoreDB.Server` (gRPC, PostgreSQL wire, REST) | only if the dashboard ever has to serve more than one process |

Two constraints keep this honest: a `.scdb` file has **one storage layout** (`STORAGE = COLUMNAR` is accepted and
ignored — SIMD columnar analytics need directory storage), and `STDDEV(...)` is **not** evaluated by the SQL engine,
only by the Analytics API.

## 6. What `.scdb` cannot do (do not design against it)

- No physical index on declared indexes (they are catalogue entries; `UNIQUE` is still enforced) — the **vector**

## 7. Findings for the engine

Everything here was reproduced on 2.3.21 while building the batched write path. Items 1, 5, 6 and 7 are what
stopped that work. Filed upstream: [#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056) (vector engine
and SQL projection), [#1059](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1059) (the batch path),
[#1060](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1060) (manual drift) and
[#1061](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1061) (single-file catalogue and API gaps).

1. **Silent unordered fallback** (reproduced twice): a vector `ORDER BY` without an index returns insertion order
   instead of failing — a similarity search becomes an arbitrary `LIMIT`. Reported on
   [#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056).
2. **`SELECT id, vec_distance_cosine(...) AS d` returns every column** and no distance (#1056).
3. **`CREATE VECTOR INDEX` on an empty `VECTOR(5)` column builds for 1536 dimensions**, and
   `CREATE VECTOR INDEX IF NOT EXISTS` is refused outright (#1056).
4. **`information_schema.indexes` reports the primary key twice** (`id:BTREE`, `id:BTREE`) — harmless for us,
   suspicious for a tool that lists indexes.
5. **`ExecuteBatchSQL` does not honour `ON CONFLICT`.** One statement per call through `ExecuteSQL` upserts
   correctly, but the same statement inside a batch fails with `UNIQUE constraint failed: trips.trip_id` when the
   key already exists, and a duplicate key *inside* one batch can be stored **mangled** (a row's `note` came back as
   `new4') ON CONFLICT (id`). That is silent data corruption on a path that looks like the fast one.
6. **A batched `DELETE` is applied after the batched inserts.** `DELETE FROM t WHERE id='a'` followed by
   `INSERT ... ('a', ...)` in one batch fails with `UNIQUE constraint failed`, i.e. statement order is not
   preserved inside the batch.
7. **`ExecuteBatchSQL` hangs** (100 % CPU, no timeout) on a second `INSERT OR REPLACE` of an existing row whose
   nullable columns become `NULL`: `trip_energy` gets `start_soc`/`end_soc` with values on the first sync and
   `NULL` when the energy is later estimated. The hang is inside `SingleFileDatabaseBatchExtension.ExecuteBatchSQLOptimized`
   (stack captured from a `--blame-hang` dump). Standalone tables of the same shape did **not** reproduce it, so the
   trigger is still unidentified — it is reproducible only against the dashboard's schema, which is why the batched
   rewrites were pulled back out of this codebase.
8. **`INSERT OR REPLACE` in a batch does work** for full-row replacement (existing and new keys, 60-row batches,
   `REPLACE` in a batch of three) — the half of the batch path that is usable.
9. **`MERGE` inside a batch throws "Transaction already in progress"**, while `MERGE` as a single statement works.
10. **The Native dialect parses leniently without saying so:** an unterminated string literal in a batch is accepted
    and stored (`txt` became `unterminated, 1, 1`). Anything that builds SQL has to be exact, because a typo does
    not fail — it writes.
11. **Documentation drift** in `docs/manual/overview.md` §2.3: it claims upserts are absent ("`INSERT OR IGNORE`/
    `INSERT OR REPLACE` are refused, `ON CONFLICT` is parsed but not honoured") and that window functions are only
    the Analytics C# API. Both are contradicted by `CONFORMANCE.md` (D13 upserts, T611 window functions), by
    `docs/storage/SINGLE_FILE_SQL_LIMITATIONS.md` (`ON CONFLICT` ✅, window functions ✅) and by this probe.
12. `ExecuteQueryStruct` and `ExecuteBatchPrepared` answer `NotSupportedException` on single-file storage —
    implement them there or state it in the SQL matrix, because both names sound layout-independent.

## 8. Plan

| Phase | Work | State |
|---|---|---|
| P1 | value renderer for literal SQL (`SqlLiteral`) + `WriteBatchAsync` | **shipped** (10 unit tests + one batch test on a test-owned table) |
| P1 | batched repository writes | **blocked on §7.5-7.7** — the upsert statements this app writes cannot go through `ExecuteBatchSQL` today; every repository carries a remark pointing here |
| P1 | `information_schema.indexes` in the vector repository | open |
| P2 | point CRUD + prepared statements on the hot paths | open |
| P2 | engine card (storage, cache, crypto, vacuum) | open |
| P3 | password rotation + crypto agility | open |
| P3 | `EXPLAIN` diagnostics endpoint | open |
| P4 | Search/HybridSearch on trips; Analytics for trip statistics | open |

Nothing here is a release note: this is the research that decides what the next version contains.

