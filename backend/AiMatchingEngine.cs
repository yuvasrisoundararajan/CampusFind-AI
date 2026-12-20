using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CampusFind
{
    public class MatchPairResult
    {
        public int SimilarityScore { get; set; }
        public string ConfidenceLabel { get; set; }
        public List<string> MatchedKeywords { get; set; }
        public ScoreBreakdown Breakdown { get; set; }
        public string EngineMode { get; set; }
    }

    /// <summary>
    /// Abstraction separating the local NLP similarity prototype from a production embedding API.
    /// </summary>
    public interface IMatchingProvider
    {
        string EngineName { get; }
        bool IsProduction { get; }
        MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus);
    }

    /// <summary>
    /// Working prototype NLP similarity engine:
    /// Combines synonym-normalized tokenization, corpus TF-IDF cosine similarity,
    /// character bigram Dice coefficient, location normalization, category affinity, and date proximity.
    /// </summary>
    public class PrototypeNlpMatchingProvider : IMatchingProvider
    {
        public string EngineName { get { return "Prototype NLP (TF-IDF + Cosine + Synonym Expansion)"; } }
        public bool IsProduction { get { return false; } }

        private static readonly HashSet<string> StopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "i", "me", "my", "mine", "we", "our", "you", "your", "he", "she", "it", "its", "they", "them",
            "a", "an", "the", "this", "that", "these", "those", "is", "am", "are", "was", "were", "be", "been",
            "have", "has", "had", "do", "does", "did", "in", "on", "at", "by", "for", "with", "about", "against",
            "between", "into", "through", "during", "before", "after", "above", "below", "to", "from", "up", "down",
            "of", "off", "over", "under", "again", "further", "then", "once", "here", "there", "when", "where",
            "why", "how", "all", "any", "both", "each", "few", "more", "most", "other", "some", "such", "no", "nor",
            "not", "only", "own", "same", "so", "than", "too", "very", "can", "will", "just", "should", "now",
            // Lost & found boilerplate & spatial prepositions
            "lost", "found", "missing", "discovered", "left", "dropped", "forgot", "misplaced", "picked", "someone",
            "near", "outside", "inside", "beside", "behind", "front", "next", "around", "area", "place", "spot",
            "college", "campus", "building", "floor", "room", "please", "return", "contact", "item", "thing", "looks",
            "like", "one", "maybe", "probably", "today", "yesterday", "morning", "evening", "afternoon"
        };

        private static readonly Dictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Bottles
            { "flask", "bottle" }, { "hydroflask", "bottle" }, { "thermos", "bottle" }, { "tumbler", "bottle" },
            { "sipper", "bottle" }, { "canteen", "bottle" }, { "waterbottle", "bottle" }, { "insulated", "stainless" },
            { "steel", "metal" }, { "metallic", "metal" },
            // Audio / Electronics
            { "airpod", "earbuds" }, { "airpods", "earbuds" }, { "earphone", "earbuds" }, { "earphones", "earbuds" },
            { "earbud", "earbuds" }, { "headphone", "headphones" }, { "headset", "headphones" }, { "tws", "earbuds" },
            { "charging", "charger" }, { "adapter", "charger" }, { "powerbrick", "charger" }, { "brick", "charger" },
            { "pendrive", "usb" }, { "flashdrive", "usb" }, { "thumbdrive", "usb" },
            { "cellphone", "phone" }, { "mobile", "phone" }, { "smartphone", "phone" }, { "iphone", "phone" },
            { "macbook", "laptop" }, { "notebookpc", "laptop" }, { "calc", "calculator" }, { "scientific", "calculator" },
            // Bags & Wallets
            { "rucksack", "backpack" }, { "knapsack", "backpack" }, { "bookbag", "backpack" }, { "schoolbag", "backpack" },
            { "bagpack", "backpack" }, { "bag", "backpack" }, { "satchel", "backpack" },
            { "purse", "wallet" }, { "cardholder", "wallet" }, { "billfold", "wallet" }, { "pouch", "wallet" },
            // ID & Cards
            { "icard", "idcard" }, { "id", "idcard" }, { "badge", "idcard" }, { "identity", "idcard" },
            { "studentcard", "idcard" }, { "smartcard", "idcard" }, { "lanyard", "strap" },
            // Books
            { "textbook", "book" }, { "manual", "book" }, { "handbook", "book" }, { "copy", "notebook" },
            { "register", "notebook" }, { "binder", "folder" },
            // Accessories
            { "specs", "glasses" }, { "spectacles", "glasses" }, { "eyeglass", "glasses" }, { "eyeglasses", "glasses" },
            { "sunglass", "sunglasses" }, { "shades", "sunglasses" },
            { "keyring", "key" }, { "keychain", "key" }, { "keys", "key" },
            { "umbrella", "umbrella" }, { "parasol", "umbrella" },
            { "wristwatch", "watch" }, { "smartwatch", "watch" }, { "timepiece", "watch" },
            // Colors
            { "navy", "blue" }, { "cobalt", "blue" }, { "dark", "black" }, { "charcoal", "black" },
            { "matte", "black" }, { "silver", "grey" }, { "gray", "grey" }, { "crimson", "red" },
            // Locations
            { "central", "main" }, { "lib", "library" }, { "reading", "library" },
            { "cafeteria", "canteen" }, { "mess", "canteen" }, { "foodcourt", "canteen" },
            { "laboratory", "lab" }, { "labs", "lab" }, { "auditorium", "hall" }, { "audi", "hall" },
            { "dorm", "hostel" }, { "dormitory", "hostel" }, { "ground", "field" }, { "stadium", "field" },
            { "parking", "lot" }, { "block", "block" }, { "department", "dept" }, { "cse", "cs" }, { "computer", "cs" }
        };

        public static List<string> TokenizeAndNormalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();
            string clean = Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9\s]", " ");
            string[] raw = clean.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var tokens = new List<string>();

            foreach (string w in raw)
            {
                if (w.Length <= 1) continue;
                if (StopWords.Contains(w)) continue;

                string stem = StemWord(w);
                if (StopWords.Contains(stem)) continue;

                string canonical;
                if (Synonyms.TryGetValue(w, out canonical))
                {
                    tokens.Add(canonical);
                }
                else if (Synonyms.TryGetValue(stem, out canonical))
                {
                    tokens.Add(canonical);
                }
                else
                {
                    tokens.Add(stem);
                }
            }
            return tokens;
        }

        private static string StemWord(string w)
        {
            if (w.Length > 4 && w.EndsWith("ies")) return w.Substring(0, w.Length - 3) + "y";
            if (w.Length > 4 && w.EndsWith("ing")) return w.Substring(0, w.Length - 3);
            if (w.Length > 3 && w.EndsWith("ed") && !w.EndsWith("red")) return w.Substring(0, w.Length - 2);
            if (w.Length > 3 && w.EndsWith("es") && !w.EndsWith("ses")) return w.Substring(0, w.Length - 2);
            if (w.Length > 3 && w.EndsWith("s") && !w.EndsWith("ss")) return w.Substring(0, w.Length - 1);
            return w;
        }

        public MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus)
        {
            // 1. Name similarity (Token Jaccard + Bigram Dice)
            var lostNameTokens = TokenizeAndNormalize(lost.title);
            var foundNameTokens = TokenizeAndNormalize(found.title);
            double nameTokenSim = Jaccard(lostNameTokens, foundNameTokens);
            double nameDiceSim = BigramDice(
                string.Join(" ", lostNameTokens),
                string.Join(" ", foundNameTokens)
            );
            double nameSim = 0.65 * nameTokenSim + 0.35 * nameDiceSim;

            // 2. Description + Full Text TF-IDF Cosine Similarity + Token Overlap
            var lostDescTokens = TokenizeAndNormalize((lost.title ?? "") + " " + (lost.description ?? ""));
            var foundDescTokens = TokenizeAndNormalize((found.title ?? "") + " " + (found.description ?? ""));
            double tfidfCosine = ComputeTfIdfCosine(lostDescTokens, foundDescTokens, corpus);
            double tokenContainment = Containment(lostDescTokens, foundDescTokens);
            double descSim = 0.70 * tfidfCosine + 0.30 * tokenContainment;

            // 3. Category similarity
            double catSim = ComputeCategorySimilarity(lost.category, found.category);

            // 4. Location similarity
            var lostLocTokens = TokenizeAndNormalize(lost.location);
            var foundLocTokens = TokenizeAndNormalize(found.location);
            double locTokenSim = Jaccard(lostLocTokens, foundLocTokens);
            double locDiceSim = BigramDice(
                string.Join(" ", lostLocTokens),
                string.Join(" ", foundLocTokens)
            );
            double locSim = 0.70 * locTokenSim + 0.30 * locDiceSim;

            // 5. Date proximity bonus/penalty
            int dateBonus = ComputeDateBonus(lost.itemDate, found.itemDate);

            // Weighted score
            double weighted = (0.30 * nameSim) + (0.40 * descSim) + (0.15 * catSim) + (0.15 * locSim);
            int finalPct = (int)Math.Round(weighted * 100.0) + dateBonus;

            // Boost slightly if both name and description share >= 2 meaningful keywords
            var sharedKeywords = lostDescTokens.Intersect(foundDescTokens).Distinct().ToList();
            var sharedLoc = lostLocTokens.Intersect(foundLocTokens).Distinct().ToList();
            var allShared = sharedKeywords.Concat(sharedLoc).Distinct().ToList();

            if (sharedKeywords.Count >= 3 && finalPct < 75)
            {
                finalPct = Math.Min(98, finalPct + 8);
            }

            finalPct = Math.Max(0, Math.Min(99, finalPct));

            string label = finalPct >= 78 ? "High Match" : (finalPct >= 60 ? "Strong Match" : "Possible Match");

            return new MatchPairResult
            {
                SimilarityScore = finalPct,
                ConfidenceLabel = label,
                MatchedKeywords = allShared,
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

        private double ComputeTfIdfCosine(List<string> docA, List<string> docB, IReadOnlyList<ItemReport> corpus)
        {
            if (docA.Count == 0 || docB.Count == 0) return 0.0;

            // Build document frequency map from corpus
            var df = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int docCount = Math.Max(2, corpus != null ? corpus.Count : 2);

            if (corpus != null)
            {
                foreach (var r in corpus)
                {
                    var uniqueTerms = new HashSet<string>(
                        TokenizeAndNormalize((r.title ?? "") + " " + (r.description ?? "")),
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var term in uniqueTerms)
                    {
                        int c;
                        df.TryGetValue(term, out c);
                        df[term] = c + 1;
                    }
                }
            }

            var allTerms = new HashSet<string>(docA, StringComparer.OrdinalIgnoreCase);
            allTerms.UnionWith(docB);

            var tfA = TermFreq(docA);
            var tfB = TermFreq(docB);

            double dot = 0.0, magA = 0.0, magB = 0.0;
            foreach (var term in allTerms)
            {
                int termDf;
                df.TryGetValue(term, out termDf);
                double idf = Math.Log((docCount + 1.0) / (termDf + 1.0)) + 1.0;

                double valA = (tfA.ContainsKey(term) ? tfA[term] : 0.0) * idf;
                double valB = (tfB.ContainsKey(term) ? tfB[term] : 0.0) * idf;

                dot += valA * valB;
                magA += valA * valA;
                magB += valB * valB;
            }

            if (magA == 0.0 || magB == 0.0) return 0.0;
            return dot / (Math.Sqrt(magA) * Math.Sqrt(magB));
        }

        private static Dictionary<string, double> TermFreq(List<string> tokens)
        {
            var tf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (tokens.Count == 0) return tf;
            foreach (var t in tokens)
            {
                double cur;
                tf.TryGetValue(t, out cur);
                tf[t] = cur + 1.0;
            }
            var keys = tf.Keys.ToList();
            foreach (var k in keys) tf[k] /= tokens.Count;
            return tf;
        }

        private static double Jaccard(List<string> a, List<string> b)
        {
            if (a.Count == 0 || b.Count == 0) return 0.0;
            var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
            var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);
            int inter = setA.Count(x => setB.Contains(x));
            int union = setA.Count + setB.Count - inter;
            return union == 0 ? 0.0 : (double)inter / union;
        }

        private static double Containment(List<string> a, List<string> b)
        {
            if (a.Count == 0 || b.Count == 0) return 0.0;
            var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
            var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);
            int inter = setA.Count(x => setB.Contains(x));
            int minSize = Math.Min(setA.Count, setB.Count);
            return minSize == 0 ? 0.0 : (double)inter / minSize;
        }

        private static double BigramDice(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return 0.0;
            if (a == b) return 1.0;
            if (a.Length < 2 || b.Length < 2) return 0.0;

            var bigramsA = new HashSet<string>();
            for (int i = 0; i < a.Length - 1; i++) bigramsA.Add(a.Substring(i, 2));

            var bigramsB = new HashSet<string>();
            for (int i = 0; i < b.Length - 1; i++) bigramsB.Add(b.Substring(i, 2));

            int overlap = bigramsA.Count(x => bigramsB.Contains(x));
            return (2.0 * overlap) / (bigramsA.Count + bigramsB.Count);
        }

        private static double ComputeCategorySimilarity(string catA, string catB)
        {
            if (string.IsNullOrWhiteSpace(catA) || string.IsNullOrWhiteSpace(catB)) return 0.0;
            if (string.Equals(catA, catB, StringComparison.OrdinalIgnoreCase)) return 1.0;
            // Soft affinity for commonly confused categories
            if ((catA == "Accessories" && catB == "Other") || (catA == "Other" && catB == "Accessories") ||
                (catA == "Bags" && catB == "Accessories") || (catA == "Accessories" && catB == "Bags") ||
                (catA == "Electronics" && catB == "Accessories") || (catA == "Accessories" && catB == "Electronics"))
            {
                return 0.35;
            }
            return 0.0;
        }

        private static int ComputeDateBonus(string lostDateStr, string foundDateStr)
        {
            DateTime lostDt, foundDt;
            if (!DateTime.TryParse(lostDateStr, out lostDt) || !DateTime.TryParse(foundDateStr, out foundDt))
                return 0;

            double diffDays = (foundDt - lostDt).TotalDays;
            if (diffDays >= 0 && diffDays <= 3) return 4;
            if (diffDays > 3 && diffDays <= 10) return 2;
            if (diffDays < -7) return -6;
            return 0;
        }
    }

    /// <summary>
    /// Cleanly separated Production AI Embedding Integration Adapter.
    /// Activated automatically when CAMPUSFIND_AI_API_KEY and CAMPUSFIND_AI_ENDPOINT are provided.
    /// Otherwise, AiMatchingService routes to PrototypeNlpMatchingProvider.
    /// </summary>
    public class ProductionAiEmbeddingProvider : IMatchingProvider
    {
        private readonly string _apiKey;
        private readonly string _endpoint;
        private readonly string _model;
        private readonly PrototypeNlpMatchingProvider _fallback = new PrototypeNlpMatchingProvider();

        public string EngineName { get { return "Production AI Embeddings (" + _model + ")"; } }
        public bool IsProduction { get { return true; } }

        public ProductionAiEmbeddingProvider()
        {
            _apiKey = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_API_KEY") ?? "";
            _endpoint = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_ENDPOINT") ?? "https://api.openai.com/v1/embeddings";
            _model = Environment.GetEnvironmentVariable("CAMPUSFIND_AI_MODEL") ?? "text-embedding-3-small";
        }

        public bool IsConfigured()
        {
            return !string.IsNullOrWhiteSpace(_apiKey) && !string.IsNullOrWhiteSpace(_endpoint);
        }

        public MatchPairResult ComputeSimilarity(ItemReport lost, ItemReport found, IReadOnlyList<ItemReport> corpus)
        {
            if (!IsConfigured())
            {
                return _fallback.ComputeSimilarity(lost, found, corpus);
            }

            try
            {
                string lostText = string.Format("Item: {0}. Category: {1}. Description: {2}. Location: {3}.",
                    lost.title, lost.category, lost.description, lost.location);
                string foundText = string.Format("Item: {0}. Category: {1}. Description: {2}. Location: {3}.",
                    found.title, found.category, found.description, found.location);

                double[] vecA = FetchEmbeddingVector(lostText);
                double[] vecB = FetchEmbeddingVector(foundText);
                double cosine = VectorCosine(vecA, vecB);
                int score = Math.Max(0, Math.Min(99, (int)Math.Round(cosine * 100.0)));

                var proto = _fallback.ComputeSimilarity(lost, found, corpus);
                proto.SimilarityScore = score;
                proto.ConfidenceLabel = score >= 78 ? "High Match" : (score >= 60 ? "Strong Match" : "Possible Match");
                proto.EngineMode = EngineName;
                return proto;
            }
            catch
            {
                // Graceful fallback to prototype engine if external AI API is unreachable
                return _fallback.ComputeSimilarity(lost, found, corpus);
            }
        }

        private double[] FetchEmbeddingVector(string input)
        {
            var serializer = new JavaScriptSerializer();
            string payload = serializer.Serialize(new { model = _model, input = input });
            using (var client = new WebClient())
            {
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                client.Headers[HttpRequestHeader.Authorization] = "Bearer " + _apiKey;
                string responseJson = client.UploadString(_endpoint, "POST", payload);
                var parsed = serializer.Deserialize<Dictionary<string, object>>(responseJson);
                var data = (object[])parsed["data"];
                var first = (Dictionary<string, object>)data[0];
                var emb = (object[])first["embedding"];
                double[] result = new double[emb.Length];
                for (int i = 0; i < emb.Length; i++) result[i] = Convert.ToDouble(emb[i]);
                return result;
            }
        }

        private static double VectorCosine(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return 0.0;
            double dot = 0, ma = 0, mb = 0;
            for (int i = 0; i < a.Length; i++)
            {
                dot += a[i] * b[i];
                ma += a[i] * a[i];
                mb += b[i] * b[i];
            }
            if (ma == 0 || mb == 0) return 0.0;
            return dot / (Math.Sqrt(ma) * Math.Sqrt(mb));
        }
    }

    public static class AiMatchingService
    {
        public const int MatchThreshold = 45;

        public static IMatchingProvider GetActiveProvider()
        {
            var prod = new ProductionAiEmbeddingProvider();
            if (prod.IsConfigured()) return prod;
            return new PrototypeNlpMatchingProvider();
        }
    }
}
