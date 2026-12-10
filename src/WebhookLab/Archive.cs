using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebhookLab;

public sealed record Archive(string Scenario, ArchiveStep[] Steps)
{
    public static Archive FromFixture(JsonElement fixture)
    {
        string name = Contracts.Text(fixture, "scenario");
        return new Archive(name, Contracts.Field(fixture, "steps").EnumerateArray()
            .Select(ArchiveStep.FromFixture).ToArray());
    }
}

public sealed record ArchiveStep(string Type, DateTimeOffset? ReceivedAt = null, string? OriginalVersion = null,
    string? RawPayload = null, string? PayloadSha256 = null)
{
    internal static ArchiveStep FromFixture(JsonElement step)
    {
        if (step.TryGetProperty("control", out _))
        {
            if (step.TryGetProperty("payload", out _) || step.TryGetProperty("receivedAt", out _))
                throw new InvalidDataException("A control step cannot be a delivery.");
            return new ArchiveStep(Contracts.Text(step, "control"));
        }

        DateTimeOffset received = Contracts.Utc(Contracts.Text(step, "receivedAt"));
        JsonElement payload = Contracts.Field(step, "payload");
        string raw = payload.GetRawText();
        return new ArchiveStep("delivery", received, Version(payload), raw, Hash(raw));
    }

    internal JsonDocument OpenPayload()
    {
        if (ReceivedAt is null || ReceivedAt.Value.Offset != TimeSpan.Zero ||
            RawPayload is null || Hash(RawPayload) != PayloadSha256)
            throw new InvalidDataException("Archive payload, digest, or receive timestamp failed validation.");

        JsonDocument document = JsonDocument.Parse(RawPayload);
        if (Version(document.RootElement) == OriginalVersion)
            return document;

        document.Dispose();
        throw new InvalidDataException("The archived version does not match the payload's creation-time version.");
    }

    internal void VerifyControl()
    {
        if (ReceivedAt is not null || OriginalVersion is not null || RawPayload is not null || PayloadSha256 is not null)
            throw new InvalidDataException("An archived control step cannot carry a delivery.");
    }

    private static string? Version(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("version", out var version)
            && version.ValueKind == JsonValueKind.String ? version.GetString() : null;

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
