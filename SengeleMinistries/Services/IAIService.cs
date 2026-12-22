
using SengeleMinistries.Models;

namespace SengeleMinistries.Services
{
    public interface IAIService
    {
        Task<string> GetResponseAsync(
            string message,
            string language,
            CancellationToken cancellationToken = default,
            List<AIChatMessage>? history = null);
    }
}
