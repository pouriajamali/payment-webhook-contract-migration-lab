using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using WebhookLab;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
};

try
{
    switch (args)
    {
        case ["run", string fixture]:
            Console.WriteLine(JsonSerializer.Serialize(Read(fixture), json));
            break;
        case ["archive", string archiveFixture, string archiveFile]:
            using (var fixtureDocument = JsonDocument.Parse(File.ReadAllText(archiveFixture)))
            {
                Archive archive = Archive.FromFixture(fixtureDocument.RootElement);
                _ = Lab.Run(archive, readOnly: true);
                WriteArchive(archiveFile, JsonSerializer.Serialize(archive, json));
            }
            break;
        case ["replay", string archiveInput]:
            Archive stored = JsonSerializer.Deserialize<Archive>(File.ReadAllText(archiveInput), json)
                ?? throw new InvalidDataException("Archive is empty.");
            if (string.IsNullOrWhiteSpace(stored.Scenario) || stored.Steps is null || stored.Steps.Any(step => step is null))
                throw new InvalidDataException("Archive requires a scenario and a valid step array.");
            Console.WriteLine(JsonSerializer.Serialize(Lab.Run(stored, readOnly: true), json));
            break;
        case ["sqlite-apply", string database, string batch]:
            using (var input = JsonDocument.Parse(File.ReadAllText(batch)))
                Console.WriteLine(JsonSerializer.Serialize(DurableLab.Apply(database, Archive.FromFixture(input.RootElement)), json));
            break;
        case ["sqlite-replay", string replayDatabase]:
            Console.WriteLine(JsonSerializer.Serialize(DurableLab.Replay(replayDatabase), json));
            break;
        case ["demo", string directory, string output]:
            var displayJson = new JsonSerializerOptions(json) { NumberHandling = JsonNumberHandling.WriteAsString };
            var reports = Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal)
                .Select(path =>
                {
                    using var input = JsonDocument.Parse(File.ReadAllText(path));
                    Archive archive = Archive.FromFixture(input.RootElement);
                    return new { Live = DemoEntry(Lab.Run(archive)), Replay = DemoEntry(Lab.Run(archive, readOnly: true)) };
                }).ToArray();
            if (reports.Length == 0)
                throw new InvalidDataException("There are no scenario JSON files to display.");

            object DemoEntry(Report report) => new
            {
                Report = JsonSerializer.SerializeToElement(report, displayJson),
                Json = JsonSerializer.Serialize(report, json)
            };
            using (var template = new StreamReader(Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("WebhookLab.Demo.html")!))
                File.WriteAllText(output, template.ReadToEnd().Replace("__REPORTS__", JsonSerializer.Serialize(reports, json)));
            break;
        default:
            Console.Error.WriteLine("Usage: WebhookLab run <case.json> | archive <case.json> <archive.json> | replay <archive.json> | demo <cases-directory> <output.html> | sqlite-apply <file.db> <case.json> | sqlite-replay <file.db>");
            return 2;
    }
    return 0;
}
catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
{
    Console.Error.WriteLine($"Input error: {exception.Message}");
    return 2;
}

static Report Read(string file)
{
    using var document = JsonDocument.Parse(File.ReadAllText(file));
    return Lab.Run(document.RootElement);
}
static void WriteArchive(string file, string content)
{
    string target = Path.GetFullPath(file);
    string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        File.WriteAllText(temp, content);
        File.Move(temp, target);
    }
    finally
    {
        File.Delete(temp);
    }
}
