using ThreeKnightStorage.Application.DTOs;
using ThreeKnightStorage.Contracts.Media;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IMediaService
{
    Task<UploadMediaResponse> UploadImageAsync(MediaUploadInput file, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UploadMediaResponse>> UploadImagesAsync(IReadOnlyList<MediaUploadInput> files, CancellationToken cancellationToken = default);
}
