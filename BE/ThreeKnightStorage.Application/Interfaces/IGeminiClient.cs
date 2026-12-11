namespace ThreeKnightStorage.Application.Interfaces;

public sealed record GeminiConversationTurn(string Role, string Text);

public sealed record GeminiGenerateRequest(
    string SystemInstruction,
    IReadOnlyList<GeminiConversationTurn> Contents);

public sealed record GeminiGenerateResult(
    string Text,
    string? FinishReason);

/// <summary>
/// Read-only text generation gateway for Google Gemini. Never exposes tool calling or write capabilities.
/// </summary>
public interface IGeminiClient
{
    bool IsConfigured { get; }

    Task<GeminiGenerateResult> GenerateTextAsync(
        GeminiGenerateRequest request,
        CancellationToken cancellationToken = default);
}
