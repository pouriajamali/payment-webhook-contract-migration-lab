using System.Globalization;
using System.Text.Json;

namespace WebhookLab;

public sealed record Command(string OperationId, string Action, long AmountMinor, string Currency);
public sealed record Envelope(string Version, string DeliveryId, DateTimeOffset CreatedAt, Command Command);

public static class Contracts
{
    public const string Legacy = "legacy-1";
    public const string Candidate = "candidate-2";

    public static Envelope Decode(JsonElement payload)
    {
        string version = Text(payload, "version");
        string delivery = Text(payload, "deliveryId");
        DateTimeOffset created = Utc(Text(payload, "createdAt"));
        Command command = version switch
        {
            Legacy => DecodeLegacy(Field(payload, "payment")),
            Candidate => DecodeCandidate(Field(payload, "data")),
            _ => throw new InvalidDataException($"Unsupported contract version '{version}'.")
        };
        return new Envelope(version, delivery, created, command);
    }

    private static Command DecodeLegacy(JsonElement payment) =>
        Build(Text(payment, "operation"), Text(payment, "state"),
              PositiveInteger(payment, "cents"), Text(payment, "currency"));

    private static Command DecodeCandidate(JsonElement data)
    {
        JsonElement money = Field(data, "money");
        long amount = PositiveInteger(money, "value");
        amount = Text(money, "unit") switch
        {
            "minor" => amount,
            "major" when amount <= long.MaxValue / 100 => amount * 100,
            "major" => throw new InvalidDataException("Amount overflows signed 64-bit minor units."),
            _ => throw new InvalidDataException("Unsupported candidate amount unit.")
        };
        string action = Text(data, "eventType") switch
        {
            "payment.captured" => "capture",
            "payment.authorized" => "authorization",
            _ => throw new InvalidDataException("Unsupported candidate action.")
        };
        return Build(Text(data, "operationId"), action, amount, Text(money, "currency"));
    }

    private static Command Build(string id, string action, long amount, string currency)
    {
        if (action is not ("capture" or "authorization"))
            throw new InvalidDataException("Unsupported payment action.");
        if (currency is not ("EUR" or "USD"))
            throw new InvalidDataException("Only synthetic EUR and USD (two decimal places) are supported.");
        return new Command(id, action, amount, currency);
    }

    internal static JsonElement Field(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out JsonElement field)
            ? field : throw new InvalidDataException($"Missing field '{key}'.");

    internal static string Text(JsonElement node, string key)
    {
        JsonElement field = Field(node, key);
        return field.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(field.GetString())
            ? field.GetString()! : throw new InvalidDataException($"'{key}' must be a nonempty string.");
    }

    private static long PositiveInteger(JsonElement node, string key)
    {
        JsonElement field = Field(node, key);
        return field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out long amount) && amount > 0
            ? amount : throw new InvalidDataException($"'{key}' must be a positive signed 64-bit integer.");
    }

    internal static DateTimeOffset Utc(string value) =>
        DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset time)
            ? time : throw new InvalidDataException("Timestamp must use ISO 8601 UTC (Z).");
}
