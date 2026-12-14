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
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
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

        if (_jwtSettings.EncryptToken)
        {
            var encryptionKey = new SymmetricSecurityKey(ResolveEncryptionKeyBytes(_jwtSettings));
            descriptor.EncryptingCredentials = new EncryptingCredentials(
                encryptionKey,
                SecurityAlgorithms.Aes256KW,
                SecurityAlgorithms.Aes256CbcHmacSha512);
        }

        var handler = new JwtSecurityTokenHandler();
        return handler.CreateEncodedJwt(descriptor);
    }
}
