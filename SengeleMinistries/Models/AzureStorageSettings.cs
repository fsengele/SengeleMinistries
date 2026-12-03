namespace SengeleMinistries.Models
{
    public class AzureStorageSettings
    {
        public string? ConnectionString { get; set; }
        public string ContainerName { get; set; } = "profile-images";
    }
}
