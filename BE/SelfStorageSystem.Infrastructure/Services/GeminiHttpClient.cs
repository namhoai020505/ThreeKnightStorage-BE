using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SelfStorageSystem.Application.Interfaces;
using SelfStorageSystem.Application.Settings;
using SelfStorageSystem.Domain.Constants;
using SelfStorageSystem.Domain.Errors;
using SelfStorageSystem.Domain.Exceptions;

namespace SelfStorageSystem.Infrastructure.Services;

/// <summary>
/// Minimal, read-only REST client for Google Gemini generateContent.
/// Sends API credentials strictly via HTTP header (never query string) and omits tool declarations.
/// </summary>
public sealed class GeminiHttpClient : IGeminiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly GeminiSettings _settings;
    private readonly ILogger<GeminiHttpClient> _logger;

    public GeminiHttpClient(
        HttpClient httpClient,
        IOptions<GeminiSettings> geminiOptions,
        ILogger<GeminiHttpClient> logger)
    {
        _httpClient = httpClient;
        _settings = geminiOptions.Value;
        _logger = logger;
    }

    public bool IsConfigured => _settings.IsConfigured;

    public async Task<GeminiGenerateResult> GenerateTextAsync(
        GeminiGenerateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_settings.IsConfigured)
        {
            throw AppException.FromError(AiSupportErrors.ProviderNotConfigured);
        }

        if (_settings.LooksLikeGcpProjectId)
        {
            _logger.LogWarning(
                "Configured GeminiSettings:ApiKey appears to be a GCP Project ID rather than a Gemini API key.");
        }

        var endpoint = BuildGenerateContentEndpoint();
        var payload = new GeminiRequestBody(
            SystemInstruction: new GeminiContentBody(
                Role: null,
                Parts: [new GeminiPartBody(request.SystemInstruction)]),
            Contents: request.Contents
                .Select(c => new GeminiContentBody(
                    Role: c.Role,
                    Parts: [new GeminiPartBody(c.Text)]))
                .ToArray(),
            GenerationConfig: new GeminiGenerationConfigBody(
                Temperature: _settings.GetEffectiveTemperature(),
                MaxOutputTokens: _settings.GetEffectiveMaxOutputTokens()));

        var timeoutSeconds = _settings.GetEffectiveTimeoutSeconds();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };
        httpRequest.Headers.Add(AiSupportConstants.GeminiApiKeyHeader, _settings.ApiKey.Trim());

        HttpResponseMessage response;
        string rawBody;
        try
        {
            response = await _httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            using (response)
            {
                rawBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                if (!response.IsSuccessStatusCode)
                {
                    var safeProviderStatus = TryExtractSafeErrorStatus(rawBody);
                    _logger.LogWarning(
                        "Gemini generateContent failed with HTTP {StatusCode} (ProviderStatus={ProviderStatus}).",
                        (int)response.StatusCode,
                        safeProviderStatus ?? "unknown");
                    throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Gemini generateContent timed out after {TimeoutSeconds}s.", timeoutSeconds);
            throw AppException.FromError(AiSupportErrors.ProviderTimeout);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Gemini generateContent network failure (StatusCode={StatusCode}).", ex.StatusCode);
            throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
        }

        return ParseResponse(rawBody);
    }

    private string BuildGenerateContentEndpoint()
    {
        var baseUrl = _settings.GetEffectiveBaseUrl();
        var model = Uri.EscapeDataString(_settings.GetEffectiveModel());
        return $"{baseUrl}/models/{model}:generateContent";
    }

    private GeminiGenerateResult ParseResponse(string rawBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;

            if (!root.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                var blockReason = TryExtractBlockReason(root);
                _logger.LogWarning("Gemini returned no candidates (BlockReason={BlockReason}).", blockReason ?? "none");
                throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
            }

            var first = candidates[0];
            var finishReason = first.TryGetProperty("finishReason", out var frEl) && frEl.ValueKind == JsonValueKind.String
                ? frEl.GetString()
                : null;

            var partsText = new List<string>();
            if (first.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.Object &&
                content.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out var textEl) &&
                        textEl.ValueKind == JsonValueKind.String)
                    {
                        var segment = textEl.GetString();
                        if (!string.IsNullOrWhiteSpace(segment))
                        {
                            partsText.Add(segment);
                        }
                    }
                }
            }

            var combined = string.Join("\n", partsText).Trim();
            if (string.IsNullOrWhiteSpace(combined))
            {
                _logger.LogWarning("Gemini returned empty candidate text (FinishReason={FinishReason}).", finishReason ?? "unknown");
                throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
            }

            return new GeminiGenerateResult(combined, finishReason);
        }
        catch (JsonException)
        {
            _logger.LogWarning("Gemini returned malformed JSON response.");
            throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
        }
    }

    private static string? TryExtractSafeErrorStatus(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.ValueKind == JsonValueKind.Object &&
                err.TryGetProperty("status", out var statusEl) &&
                statusEl.ValueKind == JsonValueKind.String)
            {
                return statusEl.GetString();
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON error payloads.
        }
        return null;
    }

    private static string? TryExtractBlockReason(JsonElement root)
    {
        if (root.TryGetProperty("promptFeedback", out var feedback) &&
            feedback.ValueKind == JsonValueKind.Object &&
            feedback.TryGetProperty("blockReason", out var reasonEl) &&
            reasonEl.ValueKind == JsonValueKind.String)
        {
            return reasonEl.GetString();
        }
        return null;
    }

    private sealed record GeminiRequestBody(
        [property: JsonPropertyName("system_instruction")] GeminiContentBody SystemInstruction,
        [property: JsonPropertyName("contents")] GeminiContentBody[] Contents,
        [property: JsonPropertyName("generationConfig")] GeminiGenerationConfigBody GenerationConfig);

    private sealed record GeminiContentBody(
        [property: JsonPropertyName("role")] string? Role,
        [property: JsonPropertyName("parts")] GeminiPartBody[] Parts);

    private sealed record GeminiPartBody(
        [property: JsonPropertyName("text")] string Text);

    private sealed record GeminiGenerationConfigBody(
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("maxOutputTokens")] int MaxOutputTokens);
}
