# Payment Webhook Contract Migration Lab

Maintained by [Pouria Jamali](https://github.com/pouriajamali) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

C# / .NET 10 · Offline · Synthetic payment events

Two webhook deliveries can both parse while disagreeing on whether a payment was authorized or captured. This lab checks the meaning of two contracts before recording a simulated capture. It also shows how a parse-only policy can accept an unsafe case.

![Offline demo for a capture versus authorization mismatch showing two parsed deliveries, one review item, and zero simulated effects.](docs/demo-result.png)

## Quickstart

Install [.NET SDK 10.0.303 or a newer compatible .NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run these commands from the extracted source directory.

```sh
dotnet run --project src/WebhookLab -- run fixtures/cases/02-action-mismatch.json
dotnet run --project tests/WebhookLab.Checks -- fixtures
dotnet run --project src/WebhookLab -- demo fixtures/cases demo.html
```

The first command returns JSON with two parsed inputs, one `action-mismatch` review item and zero effects. Open `demo.html` in a browser and use the scenario selector, live/replay switch and exact CLI JSON disclosure. The CLI exits 0 for a report, including review or rejected delivery outcomes, and 2 for invalid CLI input or an unreadable scenario. Checks exit 1 when an expectation differs. The first restore resolves the locked Microsoft.Data.Sqlite provider and native SQLite packages from NuGet. Use a populated package cache for offline restore and run the demos offline.

[v1.2.0 SQLite release](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/releases/tag/v1.2.0) · [v1.1.0 release](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/releases/tag/v1.1.0) · [Download the offline HTML demo](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/releases/download/v1.1.0/demo.html) · [v1.0.0 MVP](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/releases/tag/v1.0.0) · [Reference event pair](fixtures/cases/01-equivalent.json) · [Independent expected outcomes](fixtures/expected) · [Fixture checks](tests/WebhookLab.Checks/Program.cs) · [Architecture decision](docs/adr/0001-semantic-gate.md)

## What the demo tests

| Scenario | Proposed parse-only capture deliveries | Simulated capture effects | Review items |
| --- | ---: | ---: | --- |
| Equivalent EUR 12.50 capture | 2 | 1 | 0 |
| Capture versus authorization | 1 | 0 | 1 · action mismatch |
| 1,250 cents versus 1,250 euros | 2 | 0 | 1 · amount mismatch |
| Equivalent pair plus repeated delivery and a new delivery ID | 4 | 1 | 0 |
| Equivalent pair in reverse order | 2 | 1 | 0 |

The event's synthetic contract version is fixed at creation, and a separate adapter for each version normalizes action, operation ID, ISO currency and integer minor units. The comparison cannot write effects. Only the primary-side writer can add a simulated capture, keyed by operation ID for operation-level idempotency. See the [initial planned flow](docs/planned-webhook-flow.png).

The original CLI and HTML modes run in memory. The SQLite mode stores the same ordered input and simulated capture effects in a local database. Stripe's Event documentation provides the versioning context. The lab's payloads, version names and behavior differences are fictional. [Stripe Event object](https://docs.stripe.com/api/events/object)

## Cutover, rollback and stored replay

```sh
dotnet run --project src/WebhookLab -- run fixtures/cases/15-cutover-rollback.json
dotnet run --project src/WebhookLab -- archive fixtures/cases/15-cutover-rollback.json stored-rollout.json
dotnet run --project src/WebhookLab -- replay stored-rollout.json
```

Use a new path for each archive export. The report shows the legacy and candidate command, assigned primary, review reason and effect status per operation. Cutover holds unless there is at least one equivalent capture and zero pending pairs, review items and rejected deliveries. The counters are also captured at each control step. The checkpoint signals a hold while the selected default stays in place. The [post-cutover conflict fixture](fixtures/cases/20-post-cutover-conflict.json) shows an effect that remains on record after a late conflict. Rollback explicitly restores the legacy default for newly observed operations while preserving existing pins and effects.

In [the rollout fixture](fixtures/cases/15-cutover-rollback.json), A writes via legacy, late B retains its candidate assignment after rollback, and new C writes via legacy. The repeated B delivery adds zero effects. Read-only replay re-evaluates the archived sequence with the original contract version per payload. It derives the same decisions with **zero new effects**. The payload digest checks accidental changes to saved bytes. See the [rollout oracle](fixtures/expected/15-cutover-rollback.json) and [ADR](docs/adr/0002-rollout-replay.md).

## SQLite quickstart

From the extracted source, restore the locked dependencies and build. Use a fresh path for the synthetic database.

```sh
dotnet restore tests/WebhookLab.Checks --locked-mode
dotnet build tests/WebhookLab.Checks --no-restore
dotnet run --project src/WebhookLab --no-build -- sqlite-apply webhook-lab.db fixtures/cases/04-repeated-delivery.json
dotnet run --project src/WebhookLab --no-build -- sqlite-apply webhook-lab.db fixtures/cases/04-repeated-delivery.json
dotnet run --project src/WebhookLab --no-build -- sqlite-replay webhook-lab.db
python tests/sqlite_recovery.py
```

The first run commits one simulated capture of 1,250 EUR cents for `pay-A`. The repeated batch adds zero effects. The replay report also has zero effects. The recovery harness needs Python 3.11 or later and builds on the preceding .NET command. It drives two real process kills and inspects committed rows through Python's separate SQLite connection.

```mermaid
flowchart LR
  A[Two compatible webhook versions] --> B[Immediate SQLite transaction]
  B --> C[Ordered journal and one capture row]
  C --> D[Commit]
  D --> E[Worker killed before reply]
  E --> F[Two fresh delivery IDs after restart]
  F --> G[Independent SQLite query: one capture row]
```

The journal stores every delivery attempt. Capture uniqueness is keyed by operation ID. The test scope is one local database, including process interruption and competing writers. [Release guide](docs/release-v1.2.0.md) · [SQLite ADR](docs/adr/0003-sqlite-local-transaction.md)

## Feedback and license

Use [GitHub Issues](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/issues) for defects, questions or proposed fixtures. Include the scenario, expected and actual results, and synthetic reproduction data. Changes to scenarios should include an independently specified expected outcome. Use the [private reporting route](SECURITY.md) for security issues.

**Author and maintainer** · Pouria Jamali · [MIT](LICENSE)
