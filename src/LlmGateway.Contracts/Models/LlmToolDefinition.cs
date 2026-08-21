namespace LlmGateway.Contracts.Models;

/// <summary>
/// A canonical tool/function definition offered to the model.
/// </summary>
public sealed class LlmToolDefinition
{
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>JSON Schema (as a JSON string) describing the tool's parameters.</summary>
    public required string ParametersSchemaJson { get; init; }
}

/// <summary>
/// Controls how the model should choose tools. "auto", "none", "required",
/// or a specific tool name.
/// </summary>
public sealed class LlmToolChoice
{
    public required string Mode { get; init; }
    public string? ToolName { get; init; }

    public static LlmToolChoice Auto { get; } = new() { Mode = "auto" };
    public static LlmToolChoice None { get; } = new() { Mode = "none" };
}
