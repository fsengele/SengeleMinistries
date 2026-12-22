
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Route("AI")]
    public class AIController : Controller
    {
        private readonly IAIService _aiService;
        private readonly ILogger<AIController> _logger;

        public AIController(
            IAIService aiService,
            ILogger<AIController> logger)
        {
            _aiService = aiService;
            _logger = logger;
        }

        private bool IsFrench =>
            CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr";

        private string T(string english, string french)
        {
            return IsFrench ? french : english;
        }

        // GET: /AI
        [HttpGet("")]
        [HttpGet("Index")]
        public IActionResult Index()
        {
            return View();
        }

        // POST: /AI/Chat
        [HttpPost("Chat")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("AIChatPolicy")]
        [RequestSizeLimit(131072)]
        public async Task<IActionResult> Chat(
            [FromBody] AIChatRequest? request,
            CancellationToken cancellationToken)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Invalid chat request.",
                        "Requête de conversation invalide.")
                });
            }

            if (string.IsNullOrWhiteSpace(request.Message))
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Please enter a question.",
                        "Veuillez saisir une question.")
                });
            }

            string message = request.Message.Trim();

            if (message.Length > 2000)
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Your question is too long.",
                        "Votre question est trop longue.")
                });
            }

            // Validate conversation history.

            var history = request.History
                ?? new List<AIChatMessage>();

            if (history.Count > 10 ||
                history.Any(item =>
                    item == null ||
                    (item.Role != "user" &&
                     item.Role != "model") ||
                    string.IsNullOrWhiteSpace(item.Content) ||
                    item.Content.Length > 8000))
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Invalid conversation history.",
                        "Historique de conversation invalide.")
                });
            }

            // Limit total conversation size.

            if (history.Sum(item => item.Content.Length) > 12000)
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Conversation history is too long.",
                        "L'historique de conversation est trop long.")
                });
            }

            string language = IsFrench ? "fr" : "en";

            try
            {
                // Send the current message and previous
                // conversation messages to the AI service.

                var response = await _aiService
                    .GetResponseAsync(
                        message,
                        language,
                        cancellationToken,
                        history);

                if (string.IsNullOrWhiteSpace(response))
                {
                    return StatusCode(503, new
                    {
                        success = false,
                        message = T(
                            "The AI assistant is temporarily unavailable.",
                            "L'assistant IA est temporairement indisponible.")
                    });
                }

                return Ok(new
                {
                    success = true,
                    message = response,
                    language = language,
                    timestamp = DateTime.UtcNow
                });
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                return StatusCode(499);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    "AI request failed. Error type: {ErrorType}",
                    ex.GetType().Name);

                return StatusCode(503, new
                {
                    success = false,
                    message = T(
                        "Something went wrong. Please try again later.",
                        "Une erreur est survenue. Veuillez réessayer plus tard.")
                });
            }
        }
    }
}
