using System.Text.Json.Serialization;

namespace SoundNation.Lab;

/// <summary>What <c>import</c> found out about one file. The names are the keys of its JSON output.</summary>
internal sealed record ImportReport
{
    public required string File { get; init; }

    public required bool Succeeded { get; init; }

    public string? Format { get; init; }

    public string? Decoder { get; init; }

    public int? SampleRate { get; init; }

    public int? Channels { get; init; }

    public double? Seconds { get; init; }

    public double? IntegratedLufs { get; init; }

    public double? TruePeakDbtp { get; init; }

    public double? GainDb { get; init; }

    public double ElapsedMilliseconds { get; init; }

    public long? WorkerPeakBytes { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? Failure { get; init; }

    public string? Message { get; init; }

    public string? Detail { get; init; }
}

/// <summary>Source-generated, as Native AOT requires.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(List<ImportReport>))]
internal sealed partial class ImportJsonContext : JsonSerializerContext;
