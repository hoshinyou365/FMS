
using System.Net.Http.Json;
using System.Text.Json;

namespace FMS.Services;

public sealed class GeminiMarketingContentService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<GeminiMarketingContentService> logger)
{
    private static readonly HashSet<string> AllowedPlatforms = new(StringComparer.OrdinalIgnoreCase)
        { "Facebook", "Instagram", "LinkedIn", "TikTok", "X" };

    private static readonly HashSet<string> AllowedTones = new(StringComparer.OrdinalIgnoreCase)
        { "Professional and friendly", "Creative and engaging", "Formal", "Casual" };

    private static readonly HashSet<string> AllowedGoals = new(StringComparer.OrdinalIgnoreCase)
        { "Attract potential clients", "Promote a service", "Announce an offer", "Build brand awareness" };

    public async Task<string> GenerateAsync(string topic, string description, string platform,
        string tone, string goal, string? callToAction, CancellationToken cancellationToken)
    {
        if (!AllowedPlatforms.Contains(platform) || !AllowedTones.Contains(tone) || !AllowedGoals.Contains(goal))
            throw new ArgumentException("Choose a valid platform, tone and marketing goal.");

        var apiKey = configuration["Gemini:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            logger.LogError("Gemini API key is missing from application configuration.");
            throw new InvalidOperationException("AI content generation is not configured.");
        }

        var facts = new
        {
            Topic = topic.Trim(),
            Description = description.Trim(),
            Platform = platform,
            Tone = tone,
            Goal = goal,
            CallToAction = callToAction?.Trim()
        };

        var prompt = "Create one original marketing post for a freelancer using the supplied facts only. " +
            "Do not invent prices, discounts, guarantees, qualifications, customer results, testimonials, years of experience, or claims. " +
            "If a fact is missing, omit it. Adapt length and style to the selected platform. " +
            "Use a clear opening, concise benefit-led copy, a natural call to action, and at most 5 relevant hashtags when suitable. " +
            "Do not include markdown headings or explain your process. Return only the post text.\n\n" +
            JsonSerializer.Serialize(facts);

        var client = httpClientFactory.CreateClient("Gemini");

        var endpoint =
            $"https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent?key={Uri.EscapeDataString(apiKey)}";

        try
        {
            using var response = await client.PostAsJsonAsync(endpoint, new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = prompt } } }
                },
                generationConfig = new { maxOutputTokens = 500 }
            }, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);

                logger.LogError(
                    "Gemini API request failed. HTTP {StatusCode}. Provider response: {ErrorBody}",
                    (int)response.StatusCode,
                    errorBody);

                throw new HttpRequestException(
                    $"AI provider request failed ({(int)response.StatusCode}). Please try again later.");
            }

            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));

            if (!document.RootElement.TryGetProperty("candidates", out var candidates)
                || candidates.GetArrayLength() == 0)
            {
                logger.LogWarning("Gemini returned no candidates.");
                throw new InvalidOperationException(
                    "The AI could not generate content from these details. Please try again.");
            }

            var parts = candidates[0].GetProperty("content").GetProperty("parts");

            var result = string.Join("\n", parts.EnumerateArray()
                .Where(part => part.TryGetProperty("text", out _))
                .Select(part => part.GetProperty("text").GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value)))
                .Trim();

            if (string.IsNullOrWhiteSpace(result))
            {
                logger.LogWarning("Gemini returned empty content.");
                throw new InvalidOperationException(
                    "The AI returned empty content. Please try again.");
            }

            return result.Length > 4000 ? result[..4000].TrimEnd() : result;
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Gemini HTTP request failed.");
            throw;
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Gemini API request timed out.");
            throw new HttpRequestException("Gemini API request timed out.", exception);
        }
    }
}
