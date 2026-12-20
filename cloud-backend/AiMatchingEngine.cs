using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CampusFind;

public sealed class MatchPairResult
{
    public int SimilarityScore { get; set; }
    public string ConfidenceLabel { get; set; } = "Possible Match";
    public List<string> MatchedKeywords { get; set; } = [];
    public ScoreBreakdown Breakdown { get; set; } = new();
    public string EngineMode { get; set; } = string.Empty;
}

/// <summary>
/// Abstraction that separates the local NLP similarity prototype
/// from a production dense-embedding AI integration.
/// </summary>
public interface IMatchingProvider
{
    string EngineName { get; }
    bool IsProduction { get; }
    MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus);
}

/// <summary>
/// Local prototype NLP similarity engine.
/// Combines synonym-normalized tokenization, Jaccard similarity, character-bigram Dice
/// similarity, corpus TF-IDF cosine similarity, category matching, location matching,
/// and date proximity scoring.
/// </summary>
public sealed partial class PrototypeNlpMatchingProvider : IMatchingProvider
{
    public string EngineName => "Prototype NLP (TF-IDF + Cosine + Jaccard + Bigram + Synonyms)";
    public bool IsProduction => false;

    [GeneratedRegex(@"[^a-z0-9\s]", RegexOptions.Compiled)]
    private static partial Regex NonAlphanumericRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "i", "me", "my", "mine", "we", "our", "you", "your", "he", "she", "it", "its", "they", "them",
        "a", "an", "the", "this", "that", "these", "those", "is", "am", "are", "was", "were", "be", "been",
        "have", "has", "had", "do", "does", "did", "in", "on", "at", "by", "for", "with", "about", "against",
        "between", "into", "through", "during", "before", "after", "above", "below", "to", "from", "up", "down",
        "of", "off", "over", "under", "again", "further", "then", "once", "here", "there", "when", "where",
        "why", "how", "all", "any", "both", "each", "few", "more", "most", "other", "some", "such", "no", "nor",
        "not", "only", "own", "same", "so", "than", "too", "very", "can", "will", "just", "should", "now",
        // Lost & found boilerplate and spatial prepositions
        "lost", "found", "missing", "discovered", "left", "dropped", "forgot", "misplaced", "picked", "someone",
        "near", "outside", "inside", "beside", "behind", "front", "next", "around", "area", "place", "spot",
        "college", "campus", "building", "floor", "room", "please", "return", "contact", "item", "thing", "looks",
        "like", "one", "maybe", "probably", "today", "yesterday", "morning", "evening", "afternoon"
    };

    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        // Bottles & drinkware
        ["flask"] = "bottle",
        ["hydroflask"] = "bottle",
        ["thermos"] = "bottle",
        ["tumbler"] = "bottle",
        ["sipper"] = "bottle",
        ["canteen"] = "bottle",
        ["waterbottle"] = "bottle",
        ["insulated"] = "stainless",
        ["steel"] = "metal",
        ["metallic"] = "metal",

        // Electronics & audio
        ["airpod"] = "earbuds",
        ["airpods"] = "earbuds",
        ["earphone"] = "earbuds",
        ["earphones"] = "earbuds",
        ["earbud"] = "earbuds",
        ["tws"] = "earbuds",
        ["headphone"] = "headphones",
        ["headset"] = "headphones",
        ["charging"] = "charger",
        ["adapter"] = "charger",
        ["powerbrick"] = "charger",
        ["brick"] = "charger",
        ["pendrive"] = "usb",
        ["flashdrive"] = "usb",
        ["thumbdrive"] = "usb",
        ["cellphone"] = "phone",
        ["mobile"] = "phone",
        ["smartphone"] = "phone",
        ["iphone"] = "phone",
        ["macbook"] = "laptop",
        ["notebookpc"] = "laptop",
        ["calc"] = "calculator",
        ["scientific"] = "calculator",

        // Bags & wallets
        ["rucksack"] = "backpack",
        ["knapsack"] = "backpack",
        ["bookbag"] = "backpack",
        ["schoolbag"] = "backpack",
        ["bagpack"] = "backpack",
        ["bag"] = "backpack",
        ["satchel"] = "backpack",
        ["purse"] = "wallet",
        ["cardholder"] = "wallet",
        ["billfold"] = "wallet",
        ["pouch"] = "wallet",

        // ID & cards
        ["icard"] = "idcard",
        ["id"] = "idcard",
        ["badge"] = "idcard",
        ["identity"] = "idcard",
        ["studentcard"] = "idcard",
        ["smartcard"] = "idcard",
        ["lanyard"] = "strap",

        // Books & stationery
        ["textbook"] = "book",
        ["manual"] = "book",
        ["handbook"] = "book",
        ["copy"] = "notebook",
        ["register"] = "notebook",
        ["binder"] = "folder",

        // Accessories
        ["specs"] = "glasses",
        ["spectacles"] = "glasses",
        ["eyeglass"] = "glasses",
        ["eyeglasses"] = "glasses",
        ["sunglass"] = "sunglasses",
        ["shades"] = "sunglasses",
        ["keyring"] = "key",
        ["keychain"] = "key",
        ["keys"] = "key",
        ["parasol"] = "umbrella",
        ["wristwatch"] = "watch",
        ["smartwatch"] = "watch",
        ["timepiece"] = "watch",

        // Colors
        ["navy"] = "blue",
        ["cobalt"] = "blue",
        ["dark"] = "black",
        ["charcoal"] = "black",
        ["matte"] = "black",
        ["silver"] = "grey",
        ["gray"] = "grey",
        ["crimson"] = "red",

        // Campus locations
        ["central"] = "main",
        ["lib"] = "library",
        ["reading"] = "library",
        ["cafeteria"] = "canteen",
        ["mess"] = "canteen",
        ["foodcourt"] = "canteen",
        ["laboratory"] = "lab",
        ["labs"] = "lab",
        ["auditorium"] = "hall",
        ["audi"] = "hall",
        ["dorm"] = "hostel",
        ["dormitory"] = "hostel",
        ["ground"] = "field",
        ["stadium"] = "field",
        ["parking"] = "lot",
        ["department"] = "dept",
        ["cse"] = "cs",
        ["computer"] = "cs"
    };

    public static List<string> TokenizeAndNormalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        string cleaned = NonAlphanumericRegex().Replace(text.ToLowerInvariant(), " ");
        cleaned = WhitespaceRegex().Replace(cleaned, " ").Trim();
        if (cleaned.Length == 0)
        {
            return [];
        }

        string[] rawTokens = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var normalized = new List<string>(rawTokens.Length);

        foreach (string token in rawTokens)
        {
            if (token.Length <= 1 || StopWords.Contains(token))
            {
                continue;
            }

            string stem = StemWord(token);
            if (StopWords.Contains(stem))
            {
                continue;
            }

            if (Synonyms.TryGetValue(token, out string? canonical))
            {
                normalized.Add(canonical);
            }
            else if (Synonyms.TryGetValue(stem, out string? stemCanonical))
            {
                normalized.Add(stemCanonical);
            }
            else
            {
                normalized.Add(stem);
            }
        }

        return normalized;
    }

    private static string StemWord(string word)
    {
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal))
        {
            return string.Concat(word.AsSpan(0, word.Length - 3), "y");
        }
        if (word.Length > 4 && word.EndsWith("ing", StringComparison.Ordinal))
        {
            return word[..^3];
        }
        if (word.Length > 3 && word.EndsWith("ed", StringComparison.Ordinal) && !word.EndsWith("red", StringComparison.Ordinal))
        {
            return word[..^2];
        }
        if (word.Length > 3 && word.EndsWith("es", StringComparison.Ordinal) && !word.EndsWith("ses", StringComparison.Ordinal))
        {
            return word[..^2];
        }
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal))
        {
            return word[..^1];
        }
        return word;
    }

    public MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus)
    {
        ArgumentNullException.ThrowIfNull(lost);
        ArgumentNullException.ThrowIfNull(found);

        // 1. Item name similarity (Token Jaccard + Bigram Dice)
        List<string> lostNameTokens = TokenizeAndNormalize(lost.title);
        List<string> foundNameTokens = TokenizeAndNormalize(found.title);
        double nameJaccard = ComputeJaccardSimilarity(lostNameTokens, foundNameTokens);
        double nameBigram = ComputeBigramSimilarity(
            string.Join(" ", lostNameTokens),
            string.Join(" ", foundNameTokens));
        double nameSim = (0.65 * nameJaccard) + (0.35 * nameBigram);

        // 2. Description + title TF-IDF cosine similarity + token containment
        List<string> lostDescTokens = TokenizeAndNormalize($"{lost.title} {lost.description}");
        List<string> foundDescTokens = TokenizeAndNormalize($"{found.title} {found.description}");
        double tfidfCosine = ComputeTfIdfCosineSimilarity(lostDescTokens, foundDescTokens, corpus);
        double containment = ComputeContainmentSimilarity(lostDescTokens, foundDescTokens);
        double descSim = (0.70 * tfidfCosine) + (0.30 * containment);

        // 3. Category matching
        double catSim = ComputeCategorySimilarity(lost.category, found.category);

        // 4. Location matching (Token Jaccard + Bigram Dice)
        List<string> lostLocTokens = TokenizeAndNormalize(lost.location);
        List<string> foundLocTokens = TokenizeAndNormalize(found.location);
        double locJaccard = ComputeJaccardSimilarity(lostLocTokens, foundLocTokens);
        double locBigram = ComputeBigramSimilarity(
            string.Join(" ", lostLocTokens),
            string.Join(" ", foundLocTokens));
        double locSim = (0.70 * locJaccard) + (0.30 * locBigram);

        // 5. Date proximity bonus/penalty
        int dateBonus = ComputeDateBonus(lost.itemDate, found.itemDate);

        double weightedScore = (0.30 * nameSim) + (0.40 * descSim) + (0.15 * catSim) + (0.15 * locSim);
        int finalScore = (int)Math.Round(weightedScore * 100.0) + dateBonus;

        List<string> sharedDescKeywords = lostDescTokens
            .Intersect(foundDescTokens, StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<string> sharedLocKeywords = lostLocTokens
            .Intersect(foundLocTokens, StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<string> allSharedKeywords = sharedDescKeywords
            .Concat(sharedLocKeywords)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (sharedDescKeywords.Count >= 3 && finalScore < 75)
        {
            finalScore = Math.Min(98, finalScore + 8);
        }

        finalScore = Math.Clamp(finalScore, 0, 99);

        string confidenceLabel = finalScore switch
        {
            >= 78 => "High Match",
            >= 60 => "Strong Match",
            _ => "Possible Match"
        };

        return new MatchPairResult
        {
            SimilarityScore = finalScore,
            ConfidenceLabel = confidenceLabel,
            MatchedKeywords = allSharedKeywords,
            Breakdown = new ScoreBreakdown
            {
                nameScore = (int)Math.Round(nameSim * 100),
                descriptionScore = (int)Math.Round(descSim * 100),
                categoryScore = (int)Math.Round(catSim * 100),
                locationScore = (int)Math.Round(locSim * 100),
                dateBonus = dateBonus
            },
            EngineMode = EngineName
        };
    }

    public static double ComputeJaccardSimilarity(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0.0;
        }

        var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);

        int intersection = setA.Count(setB.Contains);
        int union = setA.Count + setB.Count - intersection;
        return union == 0 ? 0.0 : (double)intersection / union;
    }

    public static double ComputeContainmentSimilarity(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0.0;
        }

        var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);

        int intersection = setA.Count(setB.Contains);
        int minSize = Math.Min(setA.Count, setB.Count);
        return minSize == 0 ? 0.0 : (double)intersection / minSize;
    }

    public static double ComputeBigramSimilarity(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return 0.0;
        }

        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return 1.0;
        }

        if (a.Length < 2 || b.Length < 2)
        {
            return 0.0;
        }

        var bigramsA = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < a.Length - 1; i++)
        {
            bigramsA.Add(a.Substring(i, 2));
        }

        var bigramsB = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < b.Length - 1; i++)
        {
            bigramsB.Add(b.Substring(i, 2));
        }

        int overlap = bigramsA.Count(bigramsB.Contains);
        return (2.0 * overlap) / (bigramsA.Count + bigramsB.Count);
    }

    public static double ComputeTfIdfCosineSimilarity(
        IReadOnlyList<string> docA,
        IReadOnlyList<string> docB,
        IReadOnlyList<ItemReport>? corpus)
    {
        if (docA.Count == 0 || docB.Count == 0)
        {
            return 0.0;
        }

        var documentFrequencies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int docCount = Math.Max(2, corpus?.Count ?? 2);

        if (corpus is { Count: > 0 })
        {
            foreach (ItemReport report in corpus)
            {
                var uniqueTerms = new HashSet<string>(
                    TokenizeAndNormalize($"{report.title} {report.description}"),
                    StringComparer.OrdinalIgnoreCase);

                foreach (string term in uniqueTerms)
                {
                    documentFrequencies[term] = documentFrequencies.GetValueOrDefault(term) + 1;
                }
            }
        }

        var vocabulary = new HashSet<string>(docA, StringComparer.OrdinalIgnoreCase);
        vocabulary.UnionWith(docB);

        Dictionary<string, double> tfA = ComputeTermFrequency(docA);
        Dictionary<string, double> tfB = ComputeTermFrequency(docB);

        double dot = 0.0;
        double magA = 0.0;
        double magB = 0.0;

        foreach (string term in vocabulary)
        {
            int df = documentFrequencies.GetValueOrDefault(term);
            double idf = Math.Log((docCount + 1.0) / (df + 1.0)) + 1.0;

            double weightA = tfA.GetValueOrDefault(term) * idf;
            double weightB = tfB.GetValueOrDefault(term) * idf;

            dot += weightA * weightB;
            magA += weightA * weightA;
            magB += weightB * weightB;
        }

        if (magA == 0.0 || magB == 0.0)
        {
            return 0.0;
        }

        return dot / (Math.Sqrt(magA) * Math.Sqrt(magB));
    }

    private static Dictionary<string, double> ComputeTermFrequency(IReadOnlyList<string> tokens)
    {
        var tf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (tokens.Count == 0)
        {
            return tf;
        }

        foreach (string token in tokens)
        {
            tf[token] = tf.GetValueOrDefault(token) + 1.0;
        }

        double total = tokens.Count;
        foreach (string key in tf.Keys.ToList())
        {
            tf[key] /= total;
        }

        return tf;
    }

    public static double ComputeCategorySimilarity(string? catA, string? catB)
    {
        if (string.IsNullOrWhiteSpace(catA) || string.IsNullOrWhiteSpace(catB))
        {
            return 0.0;
        }

        if (string.Equals(catA, catB, StringComparison.OrdinalIgnoreCase))
        {
            return 1.0;
        }

        // Soft affinity for commonly confused campus categories
        bool isSoftPair =
            (IsPair(catA, catB, "Accessories", "Other")) ||
            (IsPair(catA, catB, "Bags", "Accessories")) ||
            (IsPair(catA, catB, "Electronics", "Accessories"));

        return isSoftPair ? 0.35 : 0.0;
    }

    private static bool IsPair(string a, string b, string first, string second) =>
        (string.Equals(a, first, StringComparison.OrdinalIgnoreCase) && string.Equals(b, second, StringComparison.OrdinalIgnoreCase)) ||
        (string.Equals(a, second, StringComparison.OrdinalIgnoreCase) && string.Equals(b, first, StringComparison.OrdinalIgnoreCase));

    private static int ComputeDateBonus(string? lostDateStr, string? foundDateStr)
    {
        if (!DateTime.TryParse(lostDateStr, out DateTime lostDt) ||
            !DateTime.TryParse(foundDateStr, out DateTime foundDt))
        {
            return 0;
        }

        double diffDays = (foundDt - lostDt).TotalDays;
        return diffDays switch
        {
            >= 0 and <= 3 => 4,
            > 3 and <= 10 => 2,
            < -7 => -6,
            _ => 0
        };
    }
}

/// <summary>
/// Production AI dense-embedding adapter using modern HttpClient and System.Text.Json.
/// Activated automatically when CAMPUSFIND_AI_API_KEY is configured; otherwise falls back
/// cleanly to PrototypeNlpMatchingProvider.
/// </summary>
public sealed class ProductionAiEmbeddingProvider : IMatchingProvider
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _apiKey;
    private readonly string _endpoint;
    private readonly string _model;
    private readonly PrototypeNlpMatchingProvider _fallback = new();

    public string EngineName => $"Production AI Embeddings ({_model})";
    public bool IsProduction => true;

    public ProductionAiEmbeddingProvider()
    {
        _apiKey = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_API_KEY") ?? string.Empty;
        _endpoint = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_ENDPOINT") ?? "https://api.openai.com/v1/embeddings";
        _model = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_MODEL") ?? "text-embedding-3-small";
    }

    public bool IsConfigured() =>
        !string.IsNullOrWhiteSpace(_apiKey) && !string.IsNullOrWhiteSpace(_endpoint);

    public MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus)
    {
        ArgumentNullException.ThrowIfNull(lost);
        ArgumentNullException.ThrowIfNull(found);

        MatchPairResult protoResult = _fallback.ComputeSimilarity(lost, found, corpus);
        if (!IsConfigured())
        {
            return protoResult;
        }

        try
        {
            string lostText = $"Item: {lost.title}. Category: {lost.category}. Description: {lost.description}. Location: {lost.location}.";
            string foundText = $"Item: {found.title}. Category: {found.category}. Description: {found.description}. Location: {found.location}.";

            double[] vecA = FetchEmbeddingVectorAsync(lostText).GetAwaiter().GetResult();
            double[] vecB = FetchEmbeddingVectorAsync(foundText).GetAwaiter().GetResult();

            if (vecA.Length == 0 || vecA.Length != vecB.Length)
            {
                return protoResult;
            }

            double semanticCosine = ComputeVectorCosine(vecA, vecB);
            int semanticScore = Math.Clamp((int)Math.Round(semanticCosine * 100.0), 0, 99);

            // Blend semantic embedding similarity with structured metadata breakdown
            int blendedScore = Math.Clamp(
                (int)Math.Round((0.75 * semanticScore) + (0.25 * protoResult.SimilarityScore)),
                0,
                99);

            protoResult.SimilarityScore = blendedScore;
            protoResult.ConfidenceLabel = blendedScore switch
            {
                >= 78 => "High Match",
                >= 60 => "Strong Match",
                _ => "Possible Match"
            };
            protoResult.EngineMode = EngineName;
            return protoResult;
        }
        catch
        {
            // Graceful fallback to local prototype NLP engine if external API fails
            return protoResult;
        }
    }

    private async Task<double[]> FetchEmbeddingVectorAsync(string input)
    {
        var requestBody = new EmbeddingRequest(_model, input);
        string jsonPayload = JsonSerializer.Serialize(requestBody, JsonOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await SharedHttpClient.SendAsync(request).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        EmbeddingResponse? parsed = await JsonSerializer.DeserializeAsync<EmbeddingResponse>(stream, JsonOptions).ConfigureAwait(false);

        return parsed?.Data is { Count: > 0 } ? parsed.Data[0].Embedding : [];
    }

    private static double ComputeVectorCosine(double[] a, double[] b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0.0;
        }

        double dot = 0.0;
        double magA = 0.0;
        double magB = 0.0;

        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            magA += a[i] * a[i];
            magB += b[i] * b[i];
        }

        if (magA == 0.0 || magB == 0.0)
        {
            return 0.0;
        }

        return dot / (Math.Sqrt(magA) * Math.Sqrt(magB));
    }

    private sealed record EmbeddingRequest(string Model, string Input);

    private sealed record EmbeddingResponse(List<EmbeddingData> Data);

    private sealed record EmbeddingData(double[] Embedding);
}

public static class AiMatchingService
{
    public const int MatchThreshold = 45;

    public static IMatchingProvider GetActiveProvider()
    {
        var production = new ProductionAiEmbeddingProvider();
        return production.IsConfigured()
            ? production
            : new PrototypeNlpMatchingProvider();
    }
}
