"""Kill owned test workers and inspect actual SQLite rows using Python's sqlite3."""
import argparse
from concurrent.futures import ThreadPoolExecutor, TimeoutError
from contextlib import closing, contextmanager
from copy import deepcopy
import json
from pathlib import Path
import sqlite3
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
EFFECT = [("pay-A", 1250, "EUR", "legacy-1")]
EXPECTED_WRITERS = [("pay-A", "legacy-1"), ("pay-B", "candidate-2"), ("pay-C", "legacy-1")]


def check(label, actual, expected):
    if actual != expected:
        raise AssertionError(f"{label}: expected {expected!r}, got {actual!r}")
    print(json.dumps({"check": label, "expected": expected, "actual": actual}), flush=True)


def command(dll, *args, exits=0):
    call = subprocess.run(["dotnet", str(dll), *map(str, args)], text=True,
                          capture_output=True, timeout=30)
    if call.returncode != exits:
        raise AssertionError(f"Exit {call.returncode} rather than {exits}: {call.stderr}")
    return json.loads(call.stdout) if exits == 0 else call.stderr


def batch(directory, name, *steps):
    path = directory / (name + ".json")
    path.write_text(json.dumps({"scenario": name, "steps": steps}), encoding="utf-8")
    return path


def mutate(step, delivery=None, amount=None):
    changed = deepcopy(step)
    payload = changed["payload"]
    if delivery is not None:
        payload["deliveryId"] = delivery
    if amount is not None:
        payload["data"]["money"]["value"] = amount
    return changed


def oracle(db):
    with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True, timeout=5)) as conn:
        rows = conn.execute(
            "SELECT operation_id, amount_minor, currency, writer_version FROM effects ORDER BY operation_id"
        ).fetchall()
        steps = conn.execute("SELECT step_json FROM journal ORDER BY position").fetchall()
    return rows, [json.loads(item[0]) for item in steps]


def lock_held(db):
    with closing(sqlite3.connect(db, timeout=0)) as conn:
        try:
            conn.execute("BEGIN IMMEDIATE")
        except sqlite3.OperationalError as failure:
            return failure.sqlite_errorcode == sqlite3.SQLITE_BUSY
        conn.rollback()
        return False


@contextmanager
def worker(dll, db, input_path, boundary="None"):
    process = subprocess.Popen(
        ["dotnet", str(dll), "sqlite-worker", str(db), str(input_path), boundary],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
    )
    try:
        expect_line(process, "worker-ready")
        yield process
    finally:
        if process.poll() is None:
            process.kill()
        process.communicate(timeout=10)


def expect_line(process, expected):
    with ThreadPoolExecutor(1) as reader:
        try:
            line = reader.submit(process.stdout.readline).result(timeout=15)
        except TimeoutError:
            process.kill()
            raise AssertionError(f"Worker {process.pid} did not reach {expected}") from None
    check(f"worker {process.pid} synchronization", line.strip(), expected)


def signal(process, value="start"):
    process.stdin.write(value + "\n")
    process.stdin.flush()


def kill_without_reply(process):
    process.kill()
    stdout, stderr = process.communicate(timeout=10)
    if stderr:
        print(stderr, end="")
    check(f"killed worker {process.pid} had no reply",
          [process.returncode != 0, stdout.strip()], [True, ""])


def result(process):
    stdout, stderr = process.communicate(timeout=25)
    if process.returncode != 0:
        raise AssertionError(f"Worker {process.pid} exit {process.returncode}: {stderr}")
    return json.loads(stdout)


def statuses(call, n=1):
    return [row["status"] for row in call["report"]["trace"][-n:]]


def run(application, checks, directory):
    reference = ROOT / "fixtures/cases/04-repeated-delivery.json"
    old, candidate, duplicate, _ = json.loads(reference.read_text(encoding="utf-8"))["steps"]
    seed = batch(directory, "legacy", old)
    candidate_file = batch(directory, "candidate", candidate)
    retry_a = batch(directory, "retry-a", mutate(candidate, "restart-a"))
    retry_b = batch(directory, "retry-b", mutate(candidate, "restart-b"))

    db = directory / "after-commit.db"
    check("legacy pending", statuses(command(application, "sqlite-apply", db, seed)), ["pending"])
    with worker(checks, db, candidate_file, "After") as first:
        signal(first)
        expect_line(first, "at-After")
        check("independent rows before post-COMMIT kill", oracle(db)[0], EFFECT)
        kill_without_reply(first)
    with worker(checks, db, retry_a) as left, worker(checks, db, retry_b) as right:
        signal(left)
        signal(right)
        outcomes = [result(left), result(right)]
    check("two fresh post-restart deliveries", [statuses(row) for row in outcomes],
          [["duplicate-version"], ["duplicate-version"]])
    check("post-restart inserts by both writers", [len(row["newEffects"]) for row in outcomes], [0, 0])
    rows, snapshots = oracle(db)
    choices = sorted(json.loads(row["rawPayload"])["deliveryId"] for row in snapshots)
    check("independent DB after concurrent retry", [rows, choices],
          [EFFECT, ["new-a", "old-a", "restart-a", "restart-b"]])

    replayed = command(application, "sqlite-replay", db)
    check("read-only replay kept original versions and wrote no effects",
          [replayed["mode"], replayed["effects"], [item["version"] for item in replayed["trace"]]],
          ["replay", [], ["legacy-1", "candidate-2", "candidate-2", "candidate-2"]])
    check("independent database unchanged by replay", oracle(db) == (rows, snapshots), True)

    exact = batch(directory, "duplicate", duplicate)
    other = batch(directory, "id-conflict", mutate(candidate, amount=1251))
    conflict = batch(directory, "operation-conflict", mutate(candidate, "changed-content", 1251))
    check("repeat original delivery ID", statuses(command(application, "sqlite-apply", db, exact)),
          ["duplicate-delivery"])
    changed_id = command(application, "sqlite-apply", db, other)
    changed_operation = command(application, "sqlite-apply", db, conflict)
    check("same delivery ID with changed content", changed_id["report"]["reviewQueue"],
          [{"operationId": "pay-A", "reasons": ["delivery-id-conflict"]}])
    check("fresh ID with different operation content", changed_operation["report"]["reviewQueue"],
          [{"operationId": "pay-A", "reasons": ["delivery-id-conflict", "version-command-conflict"]}])
    check("conflicts never rewrite a prior effect", oracle(db)[0], EFFECT)

    db = directory / "before-commit.db"
    command(application, "sqlite-apply", db, seed)
    before = oracle(db)
    with worker(checks, db, candidate_file, "Before") as first:
        signal(first)
        expect_line(first, "at-Before")
        check("uncommitted journal and effect hidden", oracle(db) == before, True)
        kill_without_reply(first)
    check("uncommitted transaction rolled back after kill", oracle(db) == before, True)
    check("resubmission after rollback", statuses(command(application, "sqlite-apply", db, candidate_file)),
          ["eligible"])
    check("recovered rows after pre-COMMIT kill", oracle(db)[0], EFFECT)

    db = directory / "contended.db"
    command(application, "sqlite-apply", db, seed)
    with worker(checks, db, candidate_file, "Before") as holder, worker(checks, db, retry_b, "Before") as waiter:
        signal(holder)
        expect_line(holder, "at-Before")
        check("independent SQLite immediate writer detects busy lock", lock_held(db), True)
        signal(waiter)
        with ThreadPoolExecutor(1) as reader:
            arrived = reader.submit(waiter.stdout.readline)
            try:
                arrived.result(timeout=0.4)
            except TimeoutError:
                print("Second writer did not reach its pre-commit checkpoint while the first held the lock.")
            else:
                raise AssertionError("Second writer reached its checkpoint before the holder committed")
            signal(holder, "commit")
            first = result(holder)
            try:
                check("second writer acquired lock after commit", arrived.result(timeout=15).strip(), "at-Before")
            except TimeoutError:
                waiter.kill()
                raise
        signal(waiter, "commit")
        second = result(waiter)
    check("contending eligible writers serialized",
          [statuses(first), statuses(second), len(first["newEffects"]), len(second["newEffects"]), oracle(db)[0]],
          [["eligible"], ["duplicate-version"], 1, 0, EFFECT])

    planned = json.loads((ROOT / "fixtures/cases/15-cutover-rollback.json").read_text(encoding="utf-8"))
    db = directory / "split-rollout.db"
    for index, step in enumerate(planned["steps"]):
        report = command(application, "sqlite-apply", db, batch(directory, f"rollout-{index}", step))
    check("cutover and rollback lane pins survive separate processes",
          [(row["operationId"], row["writerVersion"]) for row in report["report"]["effects"]], EXPECTED_WRITERS)
    invalid = batch(directory, "invalid-batch", old, {"control": "unknown"})
    previous = oracle(db)
    failure = command(application, "sqlite-apply", db, invalid, exits=2)
    check("invalid later control aborts the whole batch",
          ["Unknown control" in failure, oracle(db) == previous], [True, True])

    missing = directory / "missing.db"
    command(application, "sqlite-replay", missing, exits=2)
    check("read-only replay does not create missing DB", missing.exists(), False)
    foreign = directory / "foreign.db"
    with closing(sqlite3.connect(foreign)) as connection:
        connection.execute("CREATE TABLE unrelated(id INTEGER)")
    command(application, "sqlite-apply", foreign, seed, exits=2)
    with closing(sqlite3.connect(foreign)) as connection:
        check("unrelated DB is unchanged", connection.execute(
            "SELECT name FROM sqlite_schema ORDER BY name").fetchall(), [("unrelated",)])

    count = 0
    for fixture in sorted((ROOT / "fixtures/cases").glob("*.json")):
        reference_result = command(application, "run", fixture)
        durable = command(application, "sqlite-apply", directory / (fixture.stem + ".db"), fixture)
        projected = durable["report"]
        projected["scenario"] = reference_result["scenario"]
        check("durable parity " + fixture.stem, projected == reference_result, True)
        count += 1
    check("existing fixtures compared with durable path", count, 21)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--configuration", default="Debug", choices=["Debug", "Release"])
    options = parser.parse_args()
    app = ROOT / "src/WebhookLab/bin" / options.configuration / "net10.0/WebhookLab.dll"
    checks = ROOT / "tests/WebhookLab.Checks/bin" / options.configuration / "net10.0/WebhookLab.Checks.dll"
    if not app.is_file() or not checks.is_file():
        parser.error("Build tests/WebhookLab.Checks first.")
    with TemporaryDirectory(prefix="webhook-lab-") as directory:
        run(app, checks, Path(directory).resolve())
    print("PASS SQLite recovery, contention and independent row checks.")


if __name__ == "__main__":
    main()
