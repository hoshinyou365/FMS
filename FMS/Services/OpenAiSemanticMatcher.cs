using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FMS.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace FMS.Services;

public interface ISemanticMatcher
{
    Task<double[]?> MatchAsync(string project, IReadOnlyList<string> profiles, CancellationToken cancellationToken);
}

public sealed partial class OpenAiSemanticMatcher(IHttpClientFactory clients, IOptions<RecommendationOptions> options,
    IMemoryCache cache, ILogger<OpenAiSemanticMatcher> logger) : ISemanticMatcher
{
    public async Task<double[]?> MatchAsync(string project, IReadOnlyList<string> profiles, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.EnableSemanticMatching || string.IsNullOrWhiteSpace(settings.ApiKey)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            var inputs = new[] { project }.Concat(profiles).Select(Minimize).ToArray();
            var vectors = new float[inputs.Length][];
            var missing = new List<int>();
            string Key(int index) => "recommendation-embedding:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settings.EmbeddingModel + "\n" + inputs[index])));
            for (var i = 0; i < inputs.Length; i++)
            {
                if (cache.TryGetValue<float[]>(Key(i), out var cached) && cached is not null) vectors[i] = cached;
                else missing.Add(i);
            }
            foreach (var batch in missing.Chunk(24))
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/embeddings");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
                request.Content = JsonContent.Create(new { model = settings.EmbeddingModel, input = batch.Select(i => inputs[i]).ToArray(), encoding_format = "float" });
                using var response = await clients.CreateClient("RecommendationEmbeddings").SendAsync(request, timeout.Token);
                response.EnsureSuccessStatusCode();
                using var payload = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
                var data = payload.RootElement.GetProperty("data").EnumerateArray().ToArray();
                if (data.Length != batch.Length) throw new InvalidOperationException("Incomplete embedding response.");
                var seen = new HashSet<int>();
                foreach (var item in data)
                {
                    var index = item.GetProperty("index").GetInt32();
                    if (index < 0 || index >= batch.Length || !seen.Add(index)) throw new InvalidOperationException("Invalid embedding index.");
                    var vector = item.GetProperty("embedding").EnumerateArray().Select(value => value.GetSingle()).ToArray();
                    if (vector.Length == 0 || !vector.All(float.IsFinite) || vector.All(value => value == 0))
                        throw new InvalidOperationException("Invalid embedding vector.");
                    vectors[batch[index]] = vector;
                    cache.Set(Key(batch[index]), vector, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6), Size = 1 });
                }
            }
            if (vectors.Any(vector => vector is null || vector.Length != vectors[0].Length)) throw new InvalidOperationException("Incompatible embedding dimensions.");
            return vectors.Skip(1).Select(vector => Cosine(vectors[0], vector)).ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            // Do not log request bodies, profile content, provider error bodies, or credentials.
            logger.LogWarning("Semantic recommendations unavailable ({FailureType}); using deterministic matching.", exception.GetType().Name);
            return null;
        }
    }

    public static string Minimize(string text)
    {
        text = ContactDetails().Replace(text, " ");
        text = Whitespace().Replace(text, " ").Trim();
        return text.Length == 0 ? "Professional services" : text[..Math.Min(text.Length, 2400)];
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, left = 0, right = 0;
        for (var i = 0; i < a.Length; i++) { dot += (double)a[i] * b[i]; left += (double)a[i] * a[i]; right += (double)b[i] * b[i]; }
        return Math.Clamp(dot / Math.Sqrt(left * right), 0, 1);
    }

    [GeneratedRegex(@"https?://\S+|www\.\S+|[\w.+-]+@[\w.-]+\.[\p{L}]{2,}|\+?\d[\d ()-]{7,}\d", RegexOptions.IgnoreCase)]
    private static partial Regex ContactDetails();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}
