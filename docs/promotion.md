# Publication draft

## Article

**Both webhooks parsed. Only one payment meaning should survive.**

Start with the mismatched local output. Both payloads parse for one payment operation. The legacy version says capture and the candidate says authorization. Compare the normalized commands and show the review item and zero simulated effects next to the naïve parser-only count of one. Then switch to the equivalent fixture and show one effect across two deliveries. Close with a separate units mismatch and a redelivery example. Use the fixture, independent expected output and release ZIP as evidence. The version names and payment contracts are synthetic.

## Resume line

Built a C#/.NET 10 payment-webhook migration lab that verifies semantic equivalence before cutover and prevents duplicate simulated capture effects.
