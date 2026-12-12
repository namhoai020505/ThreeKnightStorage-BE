using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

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

        var modelChain = _settings.GetEffectiveModelChain();
        var timeoutSeconds = _settings.GetEffectiveTimeoutSeconds();
        using var totalTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalTimeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var timedOutAtLeastOnce = false;

        for (var i = 0; i < modelChain.Count; i++)
        {
            var currentModel = modelChain[i];
            var hasNextFallback = i < modelChain.Count - 1;
            var endpoint = BuildGenerateContentEndpoint(currentModel);

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(totalTimeoutCts.Token);
            if (hasNextFallback)
            {
                var perAttemptSeconds = Math.Min(timeoutSeconds, AiSupportConstants.PerAttemptFallbackTimeoutSeconds);
                attemptCts.CancelAfter(TimeSpan.FromSeconds(perAttemptSeconds));
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            httpRequest.Headers.Add(AiSupportConstants.GeminiApiKeyHeader, _settings.ApiKey.Trim());

            string rawBody;
            var attemptSw = Stopwatch.StartNew();
            try
            {
                using var response = await _httpClient.SendAsync(
                    httpRequest,
                    HttpCompletionOption.ResponseHeadersRead,
                    attemptCts.Token);
                rawBody = await response.Content.ReadAsStringAsync(attemptCts.Token);
                attemptSw.Stop();

                if (!response.IsSuccessStatusCode)
                {
                    var (safeProviderStatus, safeProviderMessage) = TryExtractSafeErrorDetails(rawBody);
                    var canFallback = hasNextFallback && IsFallbackEligibleStatus((int)response.StatusCode);

                    _logger.LogWarning(
                        "Gemini generateContent failed with HTTP {StatusCode} (Model={Model}, ElapsedMs={ElapsedMs}, ProviderStatus={ProviderStatus}, ProviderMessage={ProviderMessage}, WillFallback={WillFallback}).",
                        (int)response.StatusCode,
                        currentModel,
                        attemptSw.ElapsedMilliseconds,
                        safeProviderStatus ?? "unknown",
                        safeProviderMessage ?? "none",
                        canFallback);

                    if (canFallback)
                    {
                        continue;
                    }

                    throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                attemptSw.Stop();
                timedOutAtLeastOnce = true;
                var canFallbackAfterTimeout = hasNextFallback && !totalTimeoutCts.IsCancellationRequested;
                _logger.LogWarning(
                    "Gemini generateContent timed out (Model={Model}, ElapsedMs={ElapsedMs}, TotalBudgetSeconds={TimeoutSeconds}, WillFallback={WillFallback}).",
                    currentModel,
                    attemptSw.ElapsedMilliseconds,
                    timeoutSeconds,
                    canFallbackAfterTimeout);

                if (canFallbackAfterTimeout)
                {
                    continue;
                }

                throw AppException.FromError(AiSupportErrors.ProviderTimeout);
            }
            catch (HttpRequestException ex)
            {
                attemptSw.Stop();
                _logger.LogWarning(
                    "Gemini generateContent network failure (Model={Model}, ElapsedMs={ElapsedMs}, StatusCode={StatusCode}, WillFallback={WillFallback}).",
                    currentModel,
                    attemptSw.ElapsedMilliseconds,
                    ex.StatusCode,
                    hasNextFallback);

                if (hasNextFallback && !totalTimeoutCts.IsCancellationRequested)
                {
                    continue;
                }

                throw AppException.FromError(AiSupportErrors.ProviderUnavailable);
            }

            var parsed = ParseResponse(rawBody);
            _logger.LogInformation(
                "Gemini generateContent succeeded (Model={Model}, FinishReason={FinishReason}, ElapsedMs={ElapsedMs}).",
                currentModel,
                parsed.FinishReason ?? "unknown",
                attemptSw.ElapsedMilliseconds);
            return parsed;
        }

        throw AppException.FromError(timedOutAtLeastOnce ? AiSupportErrors.ProviderTimeout : AiSupportErrors.ProviderUnavailable);
    }

    private static bool IsFallbackEligibleStatus(int statusCode) =>
        AiSupportConstants.RetryableFallbackStatusCodes.Contains(statusCode);

    private string BuildGenerateContentEndpoint(string modelName)
    {
        var baseUrl = _settings.GetEffectiveBaseUrl();
        var model = Uri.EscapeDataString(modelName);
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
                    // Skip internal reasoning/thought parts emitted by thinking-enabled Gemini 2.5+ models.
                    if (part.TryGetProperty("thought", out var thoughtEl) && thoughtEl.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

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

    private (string? Status, string? Message) TryExtractSafeErrorDetails(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody)) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.ValueKind == JsonValueKind.Object)
            {
                var status = err.TryGetProperty("status", out var statusEl) && statusEl.ValueKind == JsonValueKind.String
                    ? statusEl.GetString()
                    : null;
                var message = err.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String
                    ? msgEl.GetString()
                    : null;

                if (!string.IsNullOrWhiteSpace(message))
                {
                    // Ensure configured API key can never be echoed into server logs.
                    var trimmedKey = _settings.ApiKey?.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmedKey))
                    {
                        message = message.Replace(trimmedKey, "[REDACTED]", StringComparison.Ordinal);
                    }
                    if (message.Length > AiSupportConstants.MaxErrorMessageLogLength)
                    {
                        message = message[..AiSupportConstants.MaxErrorMessageLogLength] + "...";
                    }
                }

                return (status, message);
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON error payloads.
        }
        return (null, null);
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
        [property: JsonPropertyName("systemInstruction")] GeminiContentBody SystemInstruction,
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
