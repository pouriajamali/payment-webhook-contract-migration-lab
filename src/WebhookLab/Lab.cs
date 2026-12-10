using System.Text.Json;

namespace WebhookLab;

public sealed record Effect(string OperationId, long AmountMinor, string Currency, string WriterVersion);
public sealed record Review(string OperationId, string[] Reasons);
public sealed record Operation(string OperationId, string PrimaryVersion, Command? Legacy, Command? Candidate,
    string Decision, string[] Reasons, bool HasEffect);
public sealed record Trace(string Type, string Status, int EffectsSoFar, string? DeliveryId = null,
    string? OperationId = null, string? Version = null, DateTimeOffset? CreatedAt = null,
    DateTimeOffset? ReceivedAt = null, string? Detail = null);
public sealed record Report(string Scenario, string Mode, int Parsed, int Rejected, int ParseOnlyCaptureDeliveries,
    IReadOnlyList<Trace> Trace, Operation[] Operations, Review[] ReviewQueue, Effect[] Effects);

public sealed class Lab
{
    private readonly Dictionary<string, Pair> operations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Envelope> deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Effect> effects = new(StringComparer.Ordinal);
    private readonly List<Trace> trace = [];
    private int parsed;
    private int rejected;
    private int parseOnlyCaptures;

    private sealed class Pair(string id)
    {
        public string Id { get; } = id;
        public Command? Legacy { get; set; }
        public Command? Candidate { get; set; }
        public SortedSet<string> Conflicts { get; } = new(StringComparer.Ordinal);
    }

    public static Report Run(JsonElement fixture)
    {
        var lab = new Lab();
        string name = Contracts.Text(fixture, "scenario");
        foreach (JsonElement step in Contracts.Field(fixture, "steps").EnumerateArray())
        {
            JsonElement payload = Contracts.Field(step, "payload");
            DateTimeOffset receive = Contracts.Utc(Contracts.Text(step, "receivedAt"));
            lab.Deliver(payload, receive);
        }
        return lab.Result(name);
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
            trace.Add(new Trace("delivery", "rejected", effects.Count, ReceivedAt: receive, Detail: exception.Message));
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

        Operation comparison = Compare(pair, effects.ContainsKey(pair.Id));
        if (comparison.Decision == "eligible" && pair.Legacy is Command primary)
            effects.TryAdd(pair.Id, new Effect(pair.Id, primary.AmountMinor, primary.Currency, Contracts.Legacy));

        Record(envelope, receive, comparison.Decision);
    }

    private Pair GetPair(string operationId)
    {
        if (!operations.TryGetValue(operationId, out Pair? pair))
        {
            pair = new Pair(operationId);
            operations.Add(operationId, pair);
        }
        return pair;
    }

    private void Record(Envelope envelope, DateTimeOffset receive, string status) =>
        trace.Add(new Trace("delivery", status, effects.Count, envelope.DeliveryId,
            envelope.Command.OperationId, envelope.Version, envelope.CreatedAt, receive));

    private static Operation Compare(Pair pair, bool hasEffect)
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

        return new Operation(pair.Id, Contracts.Legacy, pair.Legacy, pair.Candidate,
            decision, [.. reasons], hasEffect);
    }

    private Operation[] Snapshot() => operations.Values.OrderBy(pair => pair.Id, StringComparer.Ordinal)
        .Select(pair => Compare(pair, effects.ContainsKey(pair.Id))).ToArray();

    private Report Result(string name)
    {
        Operation[] snapshot = Snapshot();
        return new Report(name, "live", parsed, rejected, parseOnlyCaptures, trace,
            snapshot,
            snapshot.Where(row => row.Decision == "review").Select(row => new Review(row.OperationId, row.Reasons)).ToArray(),
            effects.Values.OrderBy(effect => effect.OperationId, StringComparer.Ordinal).ToArray());
    }
}
