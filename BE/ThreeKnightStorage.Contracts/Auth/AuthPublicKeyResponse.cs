namespace ThreeKnightStorage.Contracts.Auth;

public sealed record AuthPublicKeyResponse(
    bool Enabled,
    string KeyId,
    string Algorithm,
    string PublicKeyPem);
