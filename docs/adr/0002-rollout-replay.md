# ADR 0002 — Pin ownership and replay without a writer

**Status** · Accepted for v1.1.0

The MVP pairs versions by operation ID. The rollout adds a configurable default via explicit scenario controls and pins each operation to the default at its first valid observation. Either delivery may arrive first. The comparator has no effect writer, even if the candidate contract becomes primary.

Cutover requires at least one operation with an equivalent capture and zero pending pairs, review items and rejected deliveries in the current run. The report stores the gate at each checkpoint or control action so later data cannot change what the operator saw. A held checkpoint signals the operator to pause and investigate. Rollback restores legacy for new operations and leaves pins, prior writes and historical evidence intact. The threshold is intentionally scoped to a finite synthetic run.

The archive keeps raw payload text, its SHA-256 digest, the original contract marker, UTC receipt times and the control sequence. Replay validates the marker against the payload and derives adapter selection from that saved marker. It creates a fresh engine with no effect writer. Saving a journal uses a new file rather than replacing prior evidence.

This SHA-256 check detects accidental edits to payload bytes. It does not authenticate an archive or cover control or receipt metadata. The demonstration uses a single process and local files. Operational durability, concurrent delivery, identity authentication and authorization require separate design.
