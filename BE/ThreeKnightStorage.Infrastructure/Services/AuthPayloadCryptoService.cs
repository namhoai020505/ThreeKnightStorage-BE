using System.Numerics;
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
/// Provides stateless, restart-stable client-to-server password transport encryption:
/// - Primary (v2): Deterministic NIST P-256 ECDH + HKDF-SHA256 + AES-256-GCM derived from configured secret,
///   guaranteeing identical KeyId &amp; keypair across Render restarts and zero-downtime rolling deploys (zero 409).
/// - Legacy (v1): RSA-OAEP-256 kept for backward compatibility when an RSA private PEM is configured or used in tests.
/// </summary>
public sealed class AuthPayloadCryptoService : IAuthPayloadCryptoService, IDisposable
{
    private const int GcmIvLength = 12;
    private const int GcmTagLength = 16;
    private const int Aes256KeyLength = 32;

    // Official NIST P-256 (secp256r1) domain parameters (FIPS 186-4)
    private static readonly BigInteger P256P = ParseUnsignedHex("FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF");
    private static readonly BigInteger P256A = ParseUnsignedHex("FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFC");
    private static readonly BigInteger P256Gx = ParseUnsignedHex("6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296");
    private static readonly BigInteger P256Gy = ParseUnsignedHex("4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5");

    private readonly ECDiffieHellman _ecdh;
    private readonly string _ecdhPublicKeyPem;
    private readonly string _ecdhKeyId;

    private readonly RSA? _rsa;
    private readonly string? _rsaPublicKeyPem;
    private readonly string? _rsaKeyId;

    private readonly SecuritySettings _securitySettings;
    private readonly ILogger<AuthPayloadCryptoService> _logger;

    public AuthPayloadCryptoService(
        IOptions<SecuritySettings>? securityOptions = null,
        ILogger<AuthPayloadCryptoService>? logger = null,
        IOptions<JwtSettings>? jwtOptions = null)
    {
        _securitySettings = securityOptions?.Value ?? new SecuritySettings();
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthPayloadCryptoService>.Instance;

        var seedMaterial = ResolveDeterministicSeed(_securitySettings, jwtOptions?.Value);
        _ecdh = CreateDeterministicP256Key(seedMaterial);
        var ecdhSpkiBytes = _ecdh.ExportSubjectPublicKeyInfo();
        _ecdhPublicKeyPem = _ecdh.ExportSubjectPublicKeyInfoPem();
        _ecdhKeyId = Convert.ToHexString(SHA256.HashData(ecdhSpkiBytes))[..12].ToLowerInvariant();

        // Optional legacy RSA key if explicitly configured via PEM
        _rsa = TryLoadConfiguredRsaKey(_securitySettings.AuthEncryptionPrivateKeyPem, _logger);
        if (_rsa is not null)
        {
            var rsaSpkiBytes = _rsa.ExportSubjectPublicKeyInfo();
            _rsaPublicKeyPem = _rsa.ExportSubjectPublicKeyInfoPem();
            _rsaKeyId = Convert.ToHexString(SHA256.HashData(rsaSpkiBytes))[..12].ToLowerInvariant();
        }
    }

    public AuthPublicKeyResponse GetPublicKey() =>
        new(
            Enabled: _securitySettings.EnableAuthPayloadEncryption,
            KeyId: _ecdhKeyId,
            Algorithm: SecurityConstants.AuthPublicKeyV2Algorithm,
            PublicKeyPem: _ecdhPublicKeyPem);

    public string DecryptPassword(string rawOrEncryptedPassword)
    {
        if (string.IsNullOrEmpty(rawOrEncryptedPassword))
        {
            return rawOrEncryptedPassword;
        }

        if (rawOrEncryptedPassword.StartsWith(SecurityConstants.EncryptedPasswordV2Prefix, StringComparison.Ordinal))
        {
            return DecryptV2EcdhAesGcm(rawOrEncryptedPassword);
        }

        if (rawOrEncryptedPassword.StartsWith(SecurityConstants.EncryptedPasswordPrefix, StringComparison.Ordinal))
        {
            return DecryptV1RsaOaep(rawOrEncryptedPassword);
        }

        return rawOrEncryptedPassword;
    }

    public void Dispose()
    {
        _ecdh.Dispose();
        _rsa?.Dispose();
    }

    private string DecryptV2EcdhAesGcm(string encryptedValue)
    {
        // Format: enc:v2:<keyId>:<ephemeralSpkiBase64>:<ivBase64>:<cipherAndTagBase64>
        var remainder = encryptedValue[SecurityConstants.EncryptedPasswordV2Prefix.Length..];
        var parts = remainder.Split(':');
        if (parts.Length != 4 || parts.Any(string.IsNullOrWhiteSpace))
        {
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        var keyId = parts[0];
        if (!string.Equals(keyId, _ecdhKeyId, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(AuthErrors.EncryptionKeyExpired);
        }

        byte[] plainBytes;
        try
        {
            var ephSpkiBytes = Convert.FromBase64String(parts[1]);
            var iv = Convert.FromBase64String(parts[2]);
            var cipherAndTag = Convert.FromBase64String(parts[3]);

            if (iv.Length != GcmIvLength || cipherAndTag.Length <= GcmTagLength)
            {
                throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
            }

            using var clientEcdh = ECDiffieHellman.Create();
            clientEcdh.ImportSubjectPublicKeyInfo(ephSpkiBytes, out _);

            var sharedSecret = _ecdh.DeriveRawSecretAgreement(clientEcdh.PublicKey);
            var aesKey = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                sharedSecret,
                Aes256KeyLength,
                salt: iv,
                info: Encoding.UTF8.GetBytes(SecurityConstants.AuthHkdfInfoV2));

            var cipherLen = cipherAndTag.Length - GcmTagLength;
            var ciphertext = cipherAndTag.AsSpan(0, cipherLen);
            var tag = cipherAndTag.AsSpan(cipherLen, GcmTagLength);
            plainBytes = new byte[cipherLen];

            using var aesGcm = new AesGcm(aesKey, GcmTagLength);
            aesGcm.Decrypt(iv, ciphertext, tag, plainBytes);
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            _logger.LogWarning("Rejected malformed or undecryptable v2 auth password payload.");
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        return ParseAndValidateEnvelope(plainBytes);
    }

    private string DecryptV1RsaOaep(string encryptedValue)
    {
        if (_rsa is null || string.IsNullOrEmpty(_rsaKeyId))
        {
            // Client is still using legacy v1 RSA key from before v2 upgrade -> prompt transparent key refresh
            throw AppException.FromError(AuthErrors.EncryptionKeyExpired);
        }

        var remainder = encryptedValue[SecurityConstants.EncryptedPasswordPrefix.Length..];
        var separatorIndex = remainder.IndexOf(':');
        if (separatorIndex <= 0 || separatorIndex >= remainder.Length - 1)
        {
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        var keyId = remainder[..separatorIndex];
        var cipherBase64 = remainder[(separatorIndex + 1)..];

        if (!string.Equals(keyId, _rsaKeyId, StringComparison.OrdinalIgnoreCase))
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
            _logger.LogWarning("Rejected malformed or undecryptable v1 RSA auth password payload.");
            throw AppException.FromError(AuthErrors.InvalidEncryptedPayload);
        }

        return ParseAndValidateEnvelope(plainBytes);
    }

    private string ParseAndValidateEnvelope(byte[] plainBytes)
    {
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

            if (root.TryGetProperty("ts", out var tsProp) &&
                tsProp.ValueKind == JsonValueKind.Number &&
                tsProp.TryGetInt64(out var tsMs))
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

    private static string ResolveDeterministicSeed(SecuritySettings securitySettings, JwtSettings? jwtSettings)
    {
        if (!string.IsNullOrWhiteSpace(securitySettings.AuthEncryptionKeySeed) &&
            !string.Equals(securitySettings.AuthEncryptionKeySeed.Trim(), SecurityConstants.PlaceholderSecretValue, StringComparison.OrdinalIgnoreCase))
        {
            return securitySettings.AuthEncryptionKeySeed.Trim();
        }

        if (!string.IsNullOrWhiteSpace(jwtSettings?.Secret) &&
            !string.Equals(jwtSettings.Secret.Trim(), SecurityConstants.PlaceholderSecretValue, StringComparison.OrdinalIgnoreCase))
        {
            return jwtSettings.Secret.Trim();
        }

        if (!string.IsNullOrWhiteSpace(securitySettings.PinProtectionKey) &&
            !string.Equals(securitySettings.PinProtectionKey.Trim(), SecurityConstants.PlaceholderSecretValue, StringComparison.OrdinalIgnoreCase))
        {
            return securitySettings.PinProtectionKey.Trim();
        }

        // Deterministic fallback for isolated unit tests that instantiate AuthPayloadCryptoService without JwtSettings
        return "ThreeKnightStorage.AuthPayloadCrypto.DevFallbackSeed.2026";
    }

    private static ECDiffieHellman CreateDeterministicP256Key(string seedMaterial)
    {
        var dBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"threeknight.auth.ecdh-p256.v2:{seedMaterial}"));
        // Mask highest bit so 1 <= d < 2^255 < n (guaranteed valid NIST P-256 private scalar)
        dBytes[0] &= 0x7F;
        if (dBytes.All(b => b == 0))
        {
            dBytes[^1] = 1;
        }

        var d = new BigInteger(dBytes, isUnsigned: true, isBigEndian: true);
        var (qx, qy) = ScalarMultiplyP256(d, P256Gx, P256Gy);

        var ecParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = dBytes,
            Q = new ECPoint
            {
                X = ToFixed32BytesBigEndian(qx),
                Y = ToFixed32BytesBigEndian(qy)
            }
        };

        return ECDiffieHellman.Create(ecParams);
    }

    private static RSA? TryLoadConfiguredRsaKey(string? configuredPem, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(configuredPem) ||
            string.Equals(configuredPem.Trim(), SecurityConstants.PlaceholderSecretValue, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rsa = RSA.Create();
        try
        {
            var normalizedPem = configuredPem.Replace("\\n", "\n").Trim();
            rsa.ImportFromPem(normalizedPem);
            return rsa;
        }
        catch (Exception ex)
        {
            rsa.Dispose();
            logger.LogWarning(ex, "Configured AuthEncryptionPrivateKeyPem is invalid; ignoring legacy RSA PEM.");
            return null;
        }
    }

    // Pure-managed NIST P-256 scalar multiplication Q = d * G (identical across Windows CNG & Linux OpenSSL)
    private static (BigInteger X, BigInteger Y) ScalarMultiplyP256(BigInteger scalar, BigInteger gx, BigInteger gy)
    {
        BigInteger? rx = null;
        BigInteger? ry = null;
        var qx = gx;
        var qy = gy;

        var bitLength = scalar.GetBitLength();
        for (var i = 0; i < bitLength; i++)
        {
            if (((scalar >> i) & BigInteger.One) == BigInteger.One)
            {
                if (rx is null)
                {
                    rx = qx;
                    ry = qy;
                }
                else
                {
                    (rx, ry) = PointAddP256(rx.Value, ry!.Value, qx, qy);
                }
            }

            (qx, qy) = PointDoubleP256(qx, qy);
        }

        return (rx!.Value, ry!.Value);
    }

    private static (BigInteger X, BigInteger Y) PointAddP256(BigInteger x1, BigInteger y1, BigInteger x2, BigInteger y2)
    {
        if (x1 == x2 && y1 == y2)
        {
            return PointDoubleP256(x1, y1);
        }

        var lambda = Mod((y2 - y1) * ModInverse(Mod(x2 - x1, P256P), P256P), P256P);
        var x3 = Mod(lambda * lambda - x1 - x2, P256P);
        var y3 = Mod(lambda * (x1 - x3) - y1, P256P);
        return (x3, y3);
    }

    private static (BigInteger X, BigInteger Y) PointDoubleP256(BigInteger x1, BigInteger y1)
    {
        var numerator = Mod(3 * x1 * x1 + P256A, P256P);
        var denominator = Mod(2 * y1, P256P);
        var lambda = Mod(numerator * ModInverse(denominator, P256P), P256P);
        var x3 = Mod(lambda * lambda - 2 * x1, P256P);
        var y3 = Mod(lambda * (x1 - x3) - y1, P256P);
        return (x3, y3);
    }

    private static BigInteger Mod(BigInteger value, BigInteger modulus)
    {
        var r = value % modulus;
        return r < 0 ? r + modulus : r;
    }

    private static BigInteger ModInverse(BigInteger value, BigInteger modulus) =>
        BigInteger.ModPow(value, modulus - 2, modulus);

    private static BigInteger ParseUnsignedHex(string hex) =>
        new(Convert.FromHexString(hex), isUnsigned: true, isBigEndian: true);

    private static byte[] ToFixed32BytesBigEndian(BigInteger value)
    {
        var raw = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (raw.Length == 32) return raw;
        var result = new byte[32];
        Buffer.BlockCopy(raw, 0, result, 32 - raw.Length, raw.Length);
        return result;
    }
}
