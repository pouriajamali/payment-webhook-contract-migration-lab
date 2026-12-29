# v1.2.0 · SQLite recovery

The durable CLI accepts the original fixture format, including the two contract versions and rollout controls. The database stores ordered input steps and simulated capture rows in one local transaction. It serializes competing writers using SQLite's immediate transactions. Reopening the database after a killed process restores the same contract and routing decisions.

The release tests use the published repeated-delivery fixture as their starting point. An independently queried database retains exactly one EUR 1,250-minor-unit row for `pay-A` after a post-commit kill and two fresh-ID retries. The pre-commit kill preserves the original journal and permits a subsequent eligible retry. The suite also checks payload conflicts, repeated delivery IDs, read-only replay and the existing rollout semantics.

See the [README](../README.md#sqlite-quickstart) for exact restore and local reproduction commands and [ADR 0003](adr/0003-sqlite-local-transaction.md) for the limitations.

The release pins Microsoft.Data.Sqlite and SQLitePCLRaw through the NuGet lock files. See the package and upstream license records for [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.15), [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) and [SQLite](https://www.sqlite.org/copyright.html).
