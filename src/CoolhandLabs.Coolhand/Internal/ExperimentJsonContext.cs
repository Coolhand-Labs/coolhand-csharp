using System.Text.Json.Serialization;
using CoolhandLabs.Models;

namespace CoolhandLabs.Internal;

/// <summary>Source-generated binding for the typed experiment reads, so they work trimmed and under Native AOT.</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, MaxDepth = Json.MaxDepth)]
[JsonSerializable(typeof(ExperimentSummary))]
[JsonSerializable(typeof(ExperimentDetail))]
internal sealed partial class ExperimentJsonContext : JsonSerializerContext
{
}
