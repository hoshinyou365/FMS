using System.Net.Http.Json;
using System.Text.Json;

namespace FMS.Services;

public sealed class GeminiProfileIntroductionService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<GeminiProfileIntroductionService> logger)
{
    public async Task<string> GenerateAsync(
        string fullName,
        string? experience,
        string? experienceLevel,
        string? languages,
        IEnumerable<string> skills,
        IEnumerable<(string Title, string Description)> services,
        IEnumerable<(string Title, string Description)> portfolio,
        CancellationToken cancellationToken)
    {
        var apiKey = configuration["Gemini:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Gemini API key is not configured. Add Gemini:ApiKey to user secrets or environment variables.");

        var profileFacts = new
        {
            Name = fullName,
            Experience = experience,
            ExperienceLevel = experienceLevel,
            Languages = languages,
            Skills = skills.Take(20).ToArray(),
            Services = services.Take(10).Select(x => new { x.Title, x.Description }).ToArray(),
            Portfolio = portfolio.Take(10).Select(x => new { x.Title, x.Description }).ToArray()
        };

        var prompt = "Write a polished, friendly and professional first-person 'About Me' introduction for a freelancer profile. " +
                     "Use only facts explicitly present in the supplied profile data. Do not invent qualifications, years, clients, results, awards, tools, or achievements. " +
                     "Do not mention missing information. Naturally highlight relevant skills, services, portfolio work and experience. " +
                     "Write 100-160 words, in clear English, without a heading, bullet points, markdown, or quotation marks. " +
                     "If the information is limited, write a shorter honest introduction instead of making anything up.\n\n" +
                     JsonSerializer.Serialize(profileFacts);

        var client = httpClientFactory.CreateClient("Gemini");
        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent?key={Uri.EscapeDataString(apiKey)}";
        using var response = await client.PostAsJsonAsync(endpoint, new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = prompt } } }
            },
            generationConfig = new { maxOutputTokens = 300 }
        }, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);

            // Keep Google's diagnostic response in the server log only. Never log the API key.
            logger.LogError(
                "Gemini profile introduction request failed. HTTP {StatusCode}. Provider response: {ErrorBody}",
                (int)response.StatusCode,
                errorBody.Length > 4000 ? errorBody[..4000] : errorBody);

            throw new HttpRequestException(
                $"Gemini profile introduction request failed ({(int)response.StatusCode}).");
        }

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(responseBody);

        // Gemini may return no candidates when a prompt is blocked or no output is available.
        if (!document.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
        {
            throw new InvalidOperationException(
                "Gemini could not generate an introduction from the available profile information. Please try again or write one manually.");
        }

        var candidate = candidates[0];
        if (!candidate.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "Gemini returned an empty introduction. Please try again or write one manually.");
        }

        var generatedText = string.Join(" ", parts.EnumerateArray()
            .Where(part => part.TryGetProperty("text", out _))
            .Select(part => part.GetProperty("text").GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value)))
            .Trim();

        if (string.IsNullOrWhiteSpace(generatedText))
            throw new InvalidOperationException(
                "Gemini returned an empty introduction. Please try again or write one manually.");

        // Enforce the same maximum length as the existing profile Description field.
        return generatedText.Length > 4000 ? generatedText[..4000].TrimEnd() : generatedText;
    }
}
