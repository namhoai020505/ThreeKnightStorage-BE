using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

/// <summary>
/// Provides RSA-OAEP (SHA-256) decryption for client-encrypted authentication password payloads
/// so plaintext passwords are not displayed in browser DevTools network payload inspection.
/// </summary>
public sealed class AuthPayloadCryptoService : IAuthPayloadCryptoService, IDisposable
{
    private readonly RSA _rsa;
    private readonly string _publicKeyPem;
    private readonly string _keyId;
    private readonly SecuritySettings _securitySettings;
    private readonly ILogger<AuthPayloadCryptoService> _logger;

    public AuthPayloadCryptoService(
        IOptions<SecuritySettings>? securityOptions = null,
        ILogger<AuthPayloadCryptoService>? logger = null)
    {
        _securitySettings = securityOptions?.Value ?? new SecuritySettings();
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthPayloadCryptoService>.Instance;

        _rsa = CreateOrLoadRsaKey(_securitySettings.AuthEncryptionPrivateKeyPem, _logger);
        var spkiBytes = _rsa.ExportSubjectPublicKeyInfo();
        _publicKeyPem = _rsa.ExportSubjectPublicKeyInfoPem();
        _keyId = Convert.ToHexString(SHA256.HashData(spkiBytes))[..12].ToLowerInvariant();
    }

    public AuthPublicKeyResponse GetPublicKey() =>
        new(
            Enabled: _securitySettings.EnableAuthPayloadEncryption,
            KeyId: _keyId,
            Algorithm: SecurityConstants.AuthPublicKeyAlgorithm,
            PublicKeyPem: _publicKeyPem);

    public string DecryptPassword(string rawOrEncryptedPassword)
    {
        if (string.IsNullOrEmpty(rawOrEncryptedPassword) ||
            !rawOrEncryptedPassword.StartsWith(SecurityConstants.EncryptedPasswordPrefix, StringComparison.Ordinal))
        {
            return rawOrEncryptedPassword;
        }

        var remainder = rawOrEncryptedPassword[SecurityConstants.EncryptedPasswordPrefix.Length..];
        var separatorIndex = remainder.IndexOf(':');
        if (separatorIndex <= 0 || separatorIndex >= remainder.Length - 1)
        {
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        var keyId = remainder[..separatorIndex];
        var cipherBase64 = remainder[(separatorIndex + 1)..];

        if (!string.Equals(keyId, _keyId, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(AuthErrors.EncryptionKeyExpired);
        }

        byte[] plainBytes;
        try
        {
            var cipherBytes = Convert.FromBase64String(cipherBase64);
            plainBytes = _rsa.Decrypt(cipherBytes, RSAEncryptionPadding.OaepSHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            _logger.LogWarning("Rejected malformed or undecryptable auth password payload.");
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        try
        {
            using var doc = JsonDocument.Parse(plainBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("p", out var pwdProp) ||
                pwdProp.ValueKind != JsonValueKind.String)
            {
                throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
            }

            var password = pwdProp.GetString();
            if (string.IsNullOrEmpty(password))
            {
                throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
            }

            if (root.TryGetProperty("ts", out var tsProp) && tsProp.ValueKind == JsonValueKind.Number && tsProp.TryGetInt64(out var tsMs))
            {
                var maxAgeSeconds = _securitySettings.AuthPayloadMaxAgeSeconds > 0
                    ? _securitySettings.AuthPayloadMaxAgeSeconds
                    : SecurityConstants.DefaultAuthPayloadMaxAgeSeconds;
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (Math.Abs(nowMs - tsMs) > maxAgeSeconds * 1000L)
                {
                    _logger.LogWarning("Rejected expired encrypted auth password payload.");
                    throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
                }
            }

            return password;
        }
        catch (AppException)
        {
            throw;
        }
        catch (JsonException)
        {
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }
    }

    public void Dispose() => _rsa.Dispose();

    private static RSA CreateOrLoadRsaKey(string? configuredPem, ILogger logger)
    {
        if (!string.IsNullOrWhiteSpace(configuredPem) &&
            !string.Equals(configuredPem.Trim(), SecurityConstants.PlaceholderSecretValue, StringComparison.OrdinalIgnoreCase))
        {
            var rsa = RSA.Create();
            try
            {
                // Support escaped "\n" in single-line cloud environment variables
                var normalizedPem = configuredPem.Replace("\\n", "\n").Trim();
                rsa.ImportFromPem(normalizedPem);
                return rsa;
            }
            catch (Exception ex)
            {
                rsa.Dispose();
                logger.LogWarning(ex, "Configured AuthEncryptionPrivateKeyPem is invalid; falling back to ephemeral RSA key.");
            }
        }

        return RSA.Create(SecurityConstants.AuthRsaKeySizeBits);
    }
}
