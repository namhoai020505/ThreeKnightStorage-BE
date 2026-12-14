using ThreeKnightStorage.Contracts.Auth;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IAuthPayloadCryptoService
{
    AuthPublicKeyResponse GetPublicKey();
    string DecryptPassword(string rawOrEncryptedPassword);
}
