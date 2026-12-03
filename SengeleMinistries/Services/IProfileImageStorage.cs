using Microsoft.AspNetCore.Http;

namespace SengeleMinistries.Services
{
    public interface IProfileImageStorage
    {
        Task<string> UploadAsync(int memberId, IFormFile image, string extension, CancellationToken cancellationToken = default);
    }
}
