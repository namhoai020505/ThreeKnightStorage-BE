namespace ThreeKnightStorage.Application.Interfaces;

public interface IStorageLifecycleService
{
    Task RunCycleAsync(CancellationToken cancellationToken = default);
}
