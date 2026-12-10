using System.Text.Json;
using System.Text.Json.Nodes;
using WebhookLab;

var mode = new JsonSerializerOptions(JsonSerializerDefaults.Web);
string root = args is [string path] ? path : "fixtures";
int failures = 0;
var files = Directory.GetFiles(Path.Combine(root, "cases"), "*.json").Order(StringComparer.Ordinal).ToArray();
if (files.Length == 0)
    throw new InvalidOperationException("No fixture files found.");

foreach (string file in files)
{
    using var fixture = JsonDocument.Parse(File.ReadAllText(file));
    Report report = Lab.Run(fixture.RootElement);
    var actual = JsonSerializer.SerializeToNode(new
    {
        report.Parsed,
        report.Rejected,
        report.ParseOnlyCaptureDeliveries,
        Statuses = report.Trace.Select(row => row.Status),
        EffectCounts = report.Trace.Select(row => row.EffectsSoFar),
        report.Effects,
        report.ReviewQueue
    }, mode);
    string name = Path.GetFileName(file);
    var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "expected", name)));
    bool pass = JsonNode.DeepEquals(expected, actual);
    if (!pass)
        failures++;
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name} expected={expected?.ToJsonString()} actual={actual?.ToJsonString()}");
}

Console.WriteLine($"{files.Length - failures}/{files.Length} fixture checks passed.");
return failures == 0 ? 0 : 1;
