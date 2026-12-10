# Payment Webhook Contract Migration Lab

C# / .NET 10 · Offline · Synthetic payment events

Two webhook deliveries can both parse while disagreeing on whether a payment was authorized or captured. This lab checks the meaning of two contracts before recording a simulated capture. It also shows how a parse-only policy can accept an unsafe case.

![Offline demo for a capture versus authorization mismatch showing two parsed deliveries, one review item, and zero simulated effects.](docs/demo-result.png)

## Quickstart

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run these commands from the extracted source directory.

```sh
dotnet run --project src/WebhookLab -- run fixtures/cases/02-action-mismatch.json
dotnet run --project tests/WebhookLab.Checks -- fixtures
dotnet run --project src/WebhookLab -- demo fixtures/cases demo.html
```

The first command returns JSON with two parsed inputs, one `action-mismatch` review item and zero effects. Open `demo.html` in a browser and use the scenario selector and exact JSON disclosure. The CLI exits 0 for a report, including review or rejected delivery outcomes, and 2 for invalid CLI input or an unreadable scenario. Checks exit 1 when an expectation differs. Build and restore use only the installed SDK and framework packs.

[Download the MVP release](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/releases/tag/v1.0.0) · [Reference event pair](fixtures/cases/01-equivalent.json) · [Independent expected outcomes](fixtures/expected) · [Fixture checks](tests/WebhookLab.Checks/Program.cs) · [Architecture decision](docs/adr/0001-semantic-gate.md)

## What the demo tests

| Scenario | Proposed parse-only capture deliveries | Simulated capture effects | Review items |
| --- | ---: | ---: | --- |
| Equivalent EUR 12.50 capture | 2 | 1 | 0 |
| Capture versus authorization | 1 | 0 | 1 · action mismatch |
| 1,250 cents versus 1,250 euros | 2 | 0 | 1 · amount mismatch |
| Equivalent pair plus repeated delivery and a new delivery ID | 4 | 1 | 0 |
| Equivalent pair in reverse order | 2 | 1 | 0 |

The event's synthetic contract version is fixed at creation, and a separate adapter for each version normalizes action, operation ID, ISO currency and integer minor units. The comparison cannot write effects. Only the primary-side writer can add a simulated capture, keyed by operation ID. See the [initial planned flow](docs/planned-webhook-flow.png).

The lab runs in memory against synthetic fixtures. The reported effect is a local record on one ordered input stream. Stripe's Event documentation provides the versioning context. The lab's payloads, version names and behavior differences are fictional. [Stripe Event object](https://docs.stripe.com/api/events/object)

## Feedback and license

Use [GitHub Issues](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/issues) for defects, questions or proposed fixtures. Include the scenario, expected and actual results, and synthetic reproduction data. Changes to scenarios should include an independently specified expected outcome. Use the [private reporting route](SECURITY.md) for security issues.

**Author and maintainer** · Pouria Jamali · [MIT](LICENSE)
