using System.Text.Json;
using System.Text.Json.Nodes;
using WebhookLab;

var mode = new JsonSerializerOptions(JsonSerializerDefaults.Web);
if (args is ["sqlite-worker", string database, string batch, string pause])
{
    using var input = JsonDocument.Parse(File.ReadAllText(batch));
    Console.WriteLine("worker-ready");
    Console.Out.Flush();
    if (Console.ReadLine() != "start")
        return 2;
    var result = DurableLab.Apply(database, Archive.FromFixture(input.RootElement), boundary =>
    {
        if (pause != boundary.ToString())
            return;
        Console.WriteLine("at-" + pause);
        Console.Out.Flush();
        if (Console.ReadLine() != "commit")
            throw new InvalidOperationException("The test driver closed the worker.");
    });
    Console.WriteLine(JsonSerializer.Serialize(result, mode));
    return 0;
}
string root = args is [string path] ? path : "fixtures";
int failures = 0;
var files = Directory.GetFiles(Path.Combine(root, "cases"), "*.json").Order(StringComparer.Ordinal).ToArray();
if (files.Length == 0)
    throw new InvalidOperationException("No fixture files found.");

int fixturePassed = 0;
int replayPassed = 0;
foreach (string file in files)
{
    using var fixture = JsonDocument.Parse(File.ReadAllText(file));
    Report report = Lab.Run(fixture.RootElement);
    var actual = (JsonObject)JsonSerializer.SerializeToNode(new
    {
        report.Parsed,
        report.Rejected,
        report.ParseOnlyCaptureDeliveries,
        Statuses = report.Trace.Select(row => row.Status),
        EffectCounts = report.Trace.Select(row => row.EffectsSoFar),
        report.Effects,
        report.ReviewQueue
    }, mode)!;
    string name = Path.GetFileName(file);
    var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "expected", name)))!.AsObject();
    if (expected.ContainsKey("cutover"))
    {
        actual["defaultPrimary"] = JsonValue.Create(report.DefaultPrimary);
        actual["cutover"] = JsonSerializer.SerializeToNode(report.Cutover, mode);
        actual["operations"] = JsonSerializer.SerializeToNode(report.Operations.Select(row => new
            { row.OperationId, row.PrimaryVersion, row.Decision, row.HasEffect }), mode);
        actual["controls"] = JsonSerializer.SerializeToNode(report.Trace.Where(row => row.Gate is not null)
            .Select(row => row.Gate), mode);
    }
    bool pass = JsonNode.DeepEquals(expected, actual);
    if (pass)
        fixturePassed++;
    else
        failures++;
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name} expected={expected?.ToJsonString()} actual={actual?.ToJsonString()}");

    Archive archive = Archive.FromFixture(fixture.RootElement);
    Archive reconstructed = JsonSerializer.Deserialize<Archive>(JsonSerializer.Serialize(archive, mode), mode)!;
    Report replay = Lab.Run(reconstructed, readOnly: true);
    bool readOnly = replay.Mode == "replay" && replay.Effects.Length == 0 &&
        replay.Trace.All(row => row.EffectsSoFar == 0) && replay.Operations.All(row => !row.HasEffect);
    bool equivalent = JsonNode.DeepEquals(
        JsonSerializer.SerializeToNode(ReplayProjection(report), mode),
        JsonSerializer.SerializeToNode(ReplayProjection(replay), mode));

    if (readOnly && equivalent)
        replayPassed++;
    else
        failures++;
    Console.WriteLine($"{(readOnly && equivalent ? "PASS" : "FAIL")} replay {name} expected=original contracts and zero effects actual=equivalent:{equivalent}, effects:{replay.Effects.Length}");
}

using var canonical = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", "01-equivalent.json")));
Archive archived = Archive.FromFixture(canonical.RootElement);
var versionTampered = archived.Steps[0] with { OriginalVersion = Contracts.Candidate };
var payloadTampered = archived.Steps[0] with { RawPayload = archived.Steps[0].RawPayload + " " };
var clockTampered = archived.Steps[0] with { ReceivedAt = archived.Steps[0].ReceivedAt?.ToOffset(TimeSpan.FromHours(1)) };
CheckTamper("changed original version", versionTampered);
CheckTamper("changed payload bytes", payloadTampered);
CheckTamper("non-UTC archived receipt", clockTampered);

Console.WriteLine($"{fixturePassed}/{files.Length} fixture checks passed. {replayPassed}/{files.Length} replay checks passed.");
return failures == 0 ? 0 : 1;
static object ReplayProjection(Report report) => new
{
    report.Scenario, report.Parsed, report.Rejected, report.DefaultPrimary, report.Cutover, report.ReviewQueue,
    Operations = report.Operations.Select(row => row with { HasEffect = false }),
    Trace = report.Trace.Select(row => row with { EffectsSoFar = 0 })
};

void CheckTamper(string name, ArchiveStep tampered)
{
    var args = archived with { Steps = [tampered, archived.Steps[1]] };
    try
    {
        _ = Lab.Run(args, readOnly: true);
        failures++;
        Console.WriteLine($"FAIL {name} expected=rejected actual=accepted");
    }
    catch (InvalidDataException)
    {
        Console.WriteLine($"PASS {name} expected=rejected actual=rejected");
    }
}
