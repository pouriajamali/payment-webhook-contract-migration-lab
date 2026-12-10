# Publication draft

## Article

**Both payment webhooks parsed. The cutover gate still said Hold.**

A payment team changes webhook contracts and both payloads pass validation. Open the action-mismatch fixture in the offline demo. The legacy command says capture. The candidate says authorization. The parse-only count is one and the simulated effects count is zero. A review row preserves the operation and reason. Switch to the equivalent fixture to show one effect from two parsed deliveries, then use the amount-unit fixture to show an independent failure.

Next open the rollout fixture. A writes through legacy. B arrives under the candidate primary before rollback but finishes after it. C starts after rollback and uses legacy. Replay the saved sequence with the write path absent. The same operations and gate decisions remain inspectable, with zero new writes. Link the release, exact inputs and independently specified outcomes so readers can reproduce the contrast. These are synthetic contracts in a local lab. The versioning context comes from the Stripe Event documentation.

## Resume line

Built a C#/.NET 10 payment-webhook migration lab that verifies semantic equivalence before cutover and prevents duplicate simulated capture effects.
