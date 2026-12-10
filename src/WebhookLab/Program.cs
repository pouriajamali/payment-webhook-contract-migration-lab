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
        case ["demo", string directory, string output]:
            var displayJson = new JsonSerializerOptions(json) { NumberHandling = JsonNumberHandling.WriteAsString };
            var reports = Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal)
                .Select(Read).Select(report => new
                {
                    Report = JsonSerializer.SerializeToElement(report, displayJson),
                    Json = JsonSerializer.Serialize(report, json)
                }).ToArray();
            using (var template = new StreamReader(Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("WebhookLab.Demo.html")!))
                File.WriteAllText(output, template.ReadToEnd().Replace("__REPORTS__", JsonSerializer.Serialize(reports, json)));
            break;
        default:
            Console.Error.WriteLine("Usage: WebhookLab run <case.json> | demo <cases-directory> <output.html>");
            return 2;
    }
    return 0;
}
catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException or InvalidOperationException)
{
    Console.Error.WriteLine($"Input error: {exception.Message}");
    return 2;
}

static Report Read(string file)
{
    using var document = JsonDocument.Parse(File.ReadAllText(file));
    return Lab.Run(document.RootElement);
}
