# Payment Webhook Contract Migration Lab

**Status: Planned** · C# / .NET 10 · Synthetic payment events

Two webhook versions can both parse successfully and still disagree on whether a payment was authorized or captured. The planned lab gives payments engineers a way to reason about that disagreement before switching webhook contracts.

## Planned flow

![Planned flowchart. Two synthetic webhook versions parse and normalize. Equivalent captures allow one simulated effect. A semantic mismatch goes to review with zero simulated effects.](docs/planned-webhook-flow.png)

Each version will have its own adapter to the same domain command. The lab will pair commands by payment operation ID and compare the action, currency, and amount as an integer in minor units. The candidate path will only log its proposed result for comparison. After a match, the primary path will use the operation ID for idempotency when recording a simulated capture effect.

## Proposed acceptance scenarios

Each scenario uses a legacy payload describing a **€12.50 capture** for the same synthetic operation. The table lists the expected outcomes.

| Candidate input or delivery pattern | Expected outcome |
| --- | --- |
| Another capture for the same operation and **1,250 EUR cents** | Both payloads parse and agree. Record exactly one simulated capture effect. |
| An authorization for the same operation and amount | Both payloads parse. Queue one review item with the operation ID and mismatch reason. Record zero simulated capture effects. |
| A capture with `1250` expressed in **euros** instead of **cents** | Both payloads parse. The normalized amounts disagree. Queue one review item with the operation ID and mismatch reason. Record zero simulated capture effects. |
| Redeliver a payload from the equivalent pair | The operation still has exactly one simulated capture effect. |
| Deliver the equivalent pair in reverse order | Wait for the pair to be complete. After comparison, record exactly one simulated capture effect. |

The first demo is planned as a local CLI with inspectable JSON and an HTML view of the same decisions. The test data and contract versions will be fabricated for this lab.

## Feedback

Use [GitHub Issues](https://github.com/pouriajamali/payment-webhook-contract-migration-lab/issues) for questions, documentation bugs, or proposed synthetic test cases. Include the section or scenario, what you expected, and a synthetic example if it helps. GitHub Issues are public. The project has no designated private security reporting channel.

## References

Stripe documents creation-time API versioning of an Event's `data` and describes duplicate and out-of-order webhook delivery. The capture, authorization, and amount-unit differences above belong to the synthetic contracts. [Stripe Event object](https://docs.stripe.com/api/events/object) · [Stripe webhook delivery](https://docs.stripe.com/webhooks)

**Author and maintainer** · Pouria Jamali
