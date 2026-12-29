# ADR 0003 · Commit the local journal and capture together

Before reading history, each SQLite writer obtains an immediate transaction. The existing contract engine folds committed steps in insertion order, including cutover and rollback. It checks that the existing capture rows match that history, then applies the new batch. Journal rows and new capture rows commit together on the same connection. The effect table's primary key is the operation ID. A retry can append journal evidence but cannot add another effect for the same operation.

A process may disappear after commit and before the caller sees a response. The recovery test observes that boundary in a child process, terminates it, reopens the file and submits two fresh delivery IDs. Python's SQLite reader checks the actual persisted capture row. A separate test kills a child with both journal and capture inserts uncommitted, then verifies that neither survived and that resubmission is eligible.

Replay opens a read-only connection and folds the stored versioned steps with the writer disabled. It produces no effect rows. Rollback still changes the default route for new operations and keeps existing operation assignments.

This design replays the full ordered journal on each write, holds one write transaction per batch and uses SQLite's FULL synchronous setting. Its evidence concerns process interruption and competing local writers on one database. Power loss, distributed delivery, filesystem failure, external settlement and production throughput require separate validation.
