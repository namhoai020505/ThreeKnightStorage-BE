using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;

namespace ThreeKnightStorage.Infrastructure.Services;

public class JwtTokenService : IJwtTokenService
{
    private readonly JwtSettings _jwtSettings;

    public JwtTokenService(IOptions<JwtSettings> jwtOptions)
    {
        _jwtSettings = jwtOptions.Value;
        if (string.IsNullOrWhiteSpace(_jwtSettings.Secret) || _jwtSettings.Secret.Length < SecurityConstants.MinSigningKeyLength)
        {
            throw new InvalidOperationException($"JwtSettings:Secret must be configured and at least {SecurityConstants.MinSigningKeyLength} characters long.");
        }
    }

    public static byte[] ResolveEncryptionKeyBytes(JwtSettings settings)
    {
        var seed = !string.IsNullOrWhiteSpace(settings.EncryptionKey) &&
                   settings.EncryptionKey != SecurityConstants.PlaceholderSecretValue
            ? settings.EncryptionKey.Trim()
            : $"jwe-enc-v1:{settings.Secret}";

        return SHA256.HashData(Encoding.UTF8.GetBytes(seed));
    }

    public string ComputeSecurityStamp(string? passwordHash)
    {
        var raw = $"rt-stamp-v1:{passwordHash ?? string.Empty}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16].ToLowerInvariant();
    }

    public string GenerateToken(User user, IEnumerable<string> roles, string? fullName = null)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));
        var signingCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, fullName ?? user.Email),
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(AuthConstants.TokenUseClaimType, AuthConstants.AccessTokenUseClaimValue)
        };

        var emittedRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles)
        {
            if (EnumDbMapper.TryParseRoleCode(role, out var canonicalRole) && emittedRoles.Add(canonicalRole.ToString()))
            {
                claims.Add(new Claim(ClaimTypes.Role, canonicalRole.ToString()));
            }
            if (emittedRoles.Add(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        var now = DateTime.UtcNow;
        var expires = now.AddMinutes(_jwtSettings.AccessTokenMinutes > 0
            ? _jwtSettings.AccessTokenMinutes
            : AuthConstants.DefaultAccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwtSettings.Issuer,
            Audience = _jwtSettings.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = signingCredentials
        };

        ApplyEncryptionIfEnabled(descriptor);

        var handler = new JwtSecurityTokenHandler();
        return handler.CreateEncodedJwt(descriptor);
    }

    public string GenerateRefreshToken(User user, bool rememberMe, out int expiresInDays)
    {
        expiresInDays = rememberMe
            ? (_jwtSettings.RememberMeRefreshTokenDays > 0
                ? _jwtSettings.RememberMeRefreshTokenDays
                : AuthConstants.DefaultRememberMeRefreshTokenDays)
            : (_jwtSettings.RefreshTokenDays > 0
                ? _jwtSettings.RefreshTokenDays
                : AuthConstants.DefaultRefreshTokenDays);

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));
        var signingCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(AuthConstants.TokenUseClaimType, AuthConstants.RefreshTokenUseClaimValue),
            new(AuthConstants.SecurityStampClaimType, ComputeSecurityStamp(user.PasswordHash)),
            new(AuthConstants.RememberMeClaimType, rememberMe ? "1" : "0")
        };

        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwtSettings.Issuer,
            Audience = ResolveRefreshAudience(),
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = now.AddDays(expiresInDays),
            SigningCredentials = signingCredentials
        };

        ApplyEncryptionIfEnabled(descriptor);

        var handler = new JwtSecurityTokenHandler();
        return handler.CreateEncodedJwt(descriptor);
    }

    public RefreshTokenPayload? ValidateRefreshToken(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return null;

        try
        {
            var handler = new JwtSecurityTokenHandler();
            var parameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret)),
                TokenDecryptionKey = new SymmetricSecurityKey(ResolveEncryptionKeyBytes(_jwtSettings)),
                ValidateIssuer = !string.IsNullOrWhiteSpace(_jwtSettings.Issuer),
                ValidIssuer = _jwtSettings.Issuer,
                ValidateAudience = true,
                ValidAudience = ResolveRefreshAudience(),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };

            var principal = handler.ValidateToken(refreshToken.Trim(), parameters, out var validatedToken);

            var tokenUse = principal.FindFirst(AuthConstants.TokenUseClaimType)?.Value;
            if (!string.Equals(tokenUse, AuthConstants.RefreshTokenUseClaimValue, StringComparison.Ordinal))
                return null;

            var userIdRaw = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                            ?? principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            if (!long.TryParse(userIdRaw, out var userId) || userId <= 0)
                return null;

            var jti = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
            var securityStamp = principal.FindFirst(AuthConstants.SecurityStampClaimType)?.Value;
            if (string.IsNullOrWhiteSpace(jti) || string.IsNullOrWhiteSpace(securityStamp))
                return null;

            var rememberMe = string.Equals(
                principal.FindFirst(AuthConstants.RememberMeClaimType)?.Value,
                "1",
                StringComparison.Ordinal);

            var expiresAt = validatedToken.ValidTo != DateTime.MinValue
                ? new DateTimeOffset(DateTime.SpecifyKind(validatedToken.ValidTo, DateTimeKind.Utc))
                : DateTimeOffset.UtcNow;

            return new RefreshTokenPayload(userId, jti, securityStamp, rememberMe, expiresAt);
        }
        catch
        {
            return null;
        }
    }

    private void ApplyEncryptionIfEnabled(SecurityTokenDescriptor descriptor)
    {
        if (!_jwtSettings.EncryptToken)
            return;

        var encryptionKey = new SymmetricSecurityKey(ResolveEncryptionKeyBytes(_jwtSettings));
        descriptor.EncryptingCredentials = new EncryptingCredentials(
            encryptionKey,
            SecurityAlgorithms.Aes256KW,
            SecurityAlgorithms.Aes256CbcHmacSha512);
    }

    private string ResolveRefreshAudience() =>
        string.IsNullOrWhiteSpace(_jwtSettings.Audience)
            ? $"ThreeKnightStorage{AuthConstants.RefreshAudienceSuffix}"
            : $"{_jwtSettings.Audience}{AuthConstants.RefreshAudienceSuffix}";
}
