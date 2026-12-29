using System.Text.Json;

namespace WebhookLab;

public sealed record Effect(string OperationId, long AmountMinor, string Currency, string WriterVersion);
public sealed record Review(string OperationId, string[] Reasons);
public sealed record Operation(string OperationId, string PrimaryVersion, Command? Legacy, Command? Candidate,
    string Decision, string[] Reasons, bool HasEffect);
public sealed record CutoverGate(int MinimumEligibleCaptures, int EligibleCaptures, int PendingPairs,
    int ReviewItems, int RejectedDeliveries, bool Stop, string[] Reasons);
public sealed record Trace(string Type, string Status, int EffectsSoFar, string? DeliveryId = null,
    string? OperationId = null, string? Version = null, DateTimeOffset? CreatedAt = null,
    DateTimeOffset? ReceivedAt = null, string? Detail = null, CutoverGate? Gate = null);
public sealed record Report(string Scenario, string Mode, int Parsed, int Rejected, int ParseOnlyCaptureDeliveries,
    IReadOnlyList<Trace> Trace, Operation[] Operations, Review[] ReviewQueue, Effect[] Effects, string DefaultPrimary, CutoverGate Cutover);

public sealed class Lab(bool readOnly = false)
{
    private readonly Dictionary<string, Pair> operations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Envelope> deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Effect>? effects = readOnly ? null : new(StringComparer.Ordinal);
    private string primaryVersion = Contracts.Legacy;
    private int EffectCount => effects?.Count ?? 0;
    private readonly List<Trace> trace = [];
    private int parsed;
    private int rejected;
    private int parseOnlyCaptures;

    private sealed class Pair(string id, string assignedPrimary)
    {
        public string Id { get; } = id;
        public string PrimaryVersion { get; } = assignedPrimary;
        public Command? Legacy { get; set; }
        public Command? Candidate { get; set; }
        public SortedSet<string> Conflicts { get; } = new(StringComparer.Ordinal);
    }

    public static Report Run(JsonElement fixture) => Run(Archive.FromFixture(fixture));

    public static Report Run(Archive archive, bool readOnly = false)
    {
        var lab = new Lab(readOnly);
        foreach (ArchiveStep step in archive.Steps)
            lab.Apply(step);
        return lab.Result(archive.Scenario);
    }

    internal void Apply(ArchiveStep step)
    {
        if (step.Type == "delivery")
        {
            using JsonDocument document = step.OpenPayload();
            Deliver(document.RootElement, step.ReceivedAt!.Value);
        }
        else
        {
            step.VerifyControl();
            Control(step.Type);
        }
    }

    private void Control(string control)
    {
        CutoverGate gate = EvaluateCutover(Snapshot());
        string status;
        switch (control)
        {
            case "cutover":
                if (!gate.Stop)
                    primaryVersion = Contracts.Candidate;
                status = gate.Stop ? "cutover-held" : "cutover-applied";
                break;
            case "rollback":
                status = primaryVersion == Contracts.Legacy ? "rollback-noop" : "rollback-applied";
                primaryVersion = Contracts.Legacy;
                break;
            case "checkpoint":
                status = gate.Stop ? "cutover-held" : "cutover-ready";
                break;
            default:
                throw new InvalidDataException($"Unknown control '{control}'.");
        }
        trace.Add(new Trace(control, status, EffectCount, Version: primaryVersion, Gate: gate));
    }

    public void Deliver(JsonElement payload, DateTimeOffset receive)
    {
        Envelope envelope;
        try
        {
            envelope = Contracts.Decode(payload);
            if (receive.Offset != TimeSpan.Zero || receive < envelope.CreatedAt)
                throw new InvalidDataException("Receive time must be UTC and at or after creation.");
        }
        catch (InvalidDataException exception)
        {
            rejected++;
            trace.Add(new Trace("delivery", "rejected", EffectCount, ReceivedAt: receive, Detail: exception.Message));
            return;
        }

        parsed++;
        if (envelope.Command.Action == "capture")
            parseOnlyCaptures++;

        Command command = envelope.Command;
        Pair pair = GetPair(command.OperationId);
        if (!deliveries.TryAdd(envelope.DeliveryId, envelope))
        {
            Envelope prior = deliveries[envelope.DeliveryId];
            if (prior == envelope)
            {
                Record(envelope, receive, "duplicate-delivery");
                return;
            }

            GetPair(prior.Command.OperationId).Conflicts.Add("delivery-id-conflict");
            pair.Conflicts.Add("delivery-id-conflict");
            Record(envelope, receive, "review");
            return;
        }

        bool isLegacy = envelope.Version == Contracts.Legacy;
        Command? previous = isLegacy ? pair.Legacy : pair.Candidate;
        if (previous is not null)
        {
            if (previous != command)
            {
                pair.Conflicts.Add("version-command-conflict");
                Record(envelope, receive, "review");
                return;
            }

            Record(envelope, receive, "duplicate-version");
            return;
        }

        if (isLegacy)
            pair.Legacy = command;
        else
            pair.Candidate = command;

        Operation comparison = Compare(pair);
        if (effects is not null && comparison.Decision == "eligible")
        {
            Command primary = (pair.PrimaryVersion == Contracts.Legacy ? pair.Legacy : pair.Candidate)!;
            effects.TryAdd(pair.Id, new Effect(pair.Id, primary.AmountMinor, primary.Currency, pair.PrimaryVersion));
        }

        Record(envelope, receive, comparison.Decision);
    }

    private Pair GetPair(string operationId)
    {
        if (!operations.TryGetValue(operationId, out Pair? pair))
        {
            pair = new Pair(operationId, primaryVersion);
            operations.Add(operationId, pair);
        }
        return pair;
    }

    private void Record(Envelope envelope, DateTimeOffset receive, string status) =>
        trace.Add(new Trace("delivery", status, EffectCount, envelope.DeliveryId,
            envelope.Command.OperationId, envelope.Version, envelope.CreatedAt, receive));

    private static Operation Compare(Pair pair)
    {
        // The comparison has no access to the effect writer.
        var reasons = new List<string>(pair.Conflicts);
        if (pair.Legacy is Command legacy && pair.Candidate is Command candidate)
        {
            if (legacy.Action != candidate.Action) reasons.Add("action-mismatch");
            if (legacy.AmountMinor != candidate.AmountMinor) reasons.Add("amount-mismatch");
            if (legacy.Currency != candidate.Currency) reasons.Add("currency-mismatch");
        }

        string decision = "pending";
        if (reasons.Count > 0)
            decision = "review";
        else if (pair.Legacy is not null && pair.Candidate is not null)
            decision = pair.Legacy.Action == "capture" ? "eligible" : "non-capture";

        return new Operation(pair.Id, pair.PrimaryVersion, pair.Legacy, pair.Candidate,
            decision, [.. reasons], HasEffect: false);
    }

    private Operation[] Snapshot() => operations.Values.OrderBy(pair => pair.Id, StringComparer.Ordinal)
        .Select(pair => Compare(pair) with { HasEffect = effects?.ContainsKey(pair.Id) ?? false }).ToArray();

    private CutoverGate EvaluateCutover(Operation[] snapshot)
    {
        const int minimumEligibleCaptures = 1;
        int eligible = snapshot.Count(row => row.Decision == "eligible");
        int pending = snapshot.Count(row => row.Decision == "pending");
        int review = snapshot.Count(row => row.Decision == "review");
        var reasons = new List<string>();
        if (eligible < minimumEligibleCaptures) reasons.Add("insufficient-equivalent-captures");
        if (pending > 0) reasons.Add("pending-pairs");
        if (review > 0) reasons.Add("review-items");
        if (rejected > 0) reasons.Add("rejected-deliveries");
        return new CutoverGate(minimumEligibleCaptures, eligible, pending, review, rejected, reasons.Count > 0, [.. reasons]);
    }

    internal Report Result(string name)
    {
        Operation[] snapshot = Snapshot();
        return new Report(name, readOnly ? "replay" : "live", parsed, rejected, parseOnlyCaptures, trace,
            snapshot,
            snapshot.Where(row => row.Decision == "review").Select(row => new Review(row.OperationId, row.Reasons)).ToArray(),
            effects?.Values.OrderBy(effect => effect.OperationId, StringComparer.Ordinal).ToArray() ?? [],
            primaryVersion, EvaluateCutover(snapshot));
    }
}
