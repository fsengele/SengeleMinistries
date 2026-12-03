using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using SengeleMinistries.Models;

namespace SengeleMinistries.Services
{
    public class AzureBlobProfileImageStorage : IProfileImageStorage
    {
        private readonly AzureStorageSettings _settings;

        public AzureBlobProfileImageStorage(IOptions<AzureStorageSettings> settings)
        {
            _settings = settings.Value;
        }

        public async Task<string> UploadAsync(
            int memberId,
            IFormFile image,
            string extension,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_settings.ConnectionString))
            {
                throw new InvalidOperationException(
                    "Azure Storage is not configured. Set AzureStorage:ConnectionString.");
            }

            var serviceClient = new BlobServiceClient(_settings.ConnectionString);
            var containerClient = serviceClient.GetBlobContainerClient(_settings.ContainerName);
            await containerClient.CreateIfNotExistsAsync(
                PublicAccessType.Blob,
                cancellationToken: cancellationToken);

            var blobName = $"members/{memberId}/{Guid.NewGuid():N}{extension}";
            var blobClient = containerClient.GetBlobClient(blobName);

            await using var stream = image.OpenReadStream();
            await blobClient.UploadAsync(
                stream,
                new BlobHttpHeaders
                {
                    ContentType = image.ContentType
                },
                cancellationToken: cancellationToken);

            return blobClient.Uri.ToString();
        }
    }
}
