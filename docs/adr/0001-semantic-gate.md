# ADR 0001 — Compare payment meaning before the simulated effect

**Status** · Accepted for v1.0.0

Parsing demonstrates that a payload has the expected shape. Two shapes can still encode a capture and an authorization for the same operation. A parse-only capture consumer therefore admits a false positive on the action-mismatch fixture, and can also admit both deliveries of an equivalent pair.

Select the adapter with the creation-time contract marker. Normalize into a domain command carrying the operation ID, action, currency and positive signed 64-bit minor units. The laboratory supports synthetic EUR and USD with two decimal places. Integer major units are multiplied by 100 with a range check. Receipt and creation times are explicit UTC fixture inputs.

The comparator reads the two commands and returns a decision. An equivalent capture permits the sole primary writer to insert an effect keyed by operation ID. An action, currency, amount or identity conflict yields one review row for the operation. An incomplete pair waits, and equivalent authorizations produce zero effects. The receiver distinguishes repeat delivery IDs from a repeat version of the same normalized command. A conflict discovered after an effect preserves the historical effect and records the disagreement.

State is scoped to one sequential local run. This isolates the migration invariant for a reproducible example. Durable writes, concurrent workers, webhook signatures and live reconciliation require designs and tests outside this lab.
