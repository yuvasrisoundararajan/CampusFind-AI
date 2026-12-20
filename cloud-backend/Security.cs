
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CampusFind
{
    public class AuthPayload
    {
        public string userId { get; set; } = "";
        public string email { get; set; } = "";
        public string name { get; set; } = "";
        public string role { get; set; } = "";
        public long exp { get; set; }
    }

    public static class SecurityHelper
    {
        private static byte[]? _hmacSecret;
        private static readonly object _secretLock = new object();

        private static readonly JsonSerializerOptions JsonOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

        public static readonly HashSet<string> AllowedCategories =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Electronics", "ID Cards", "Books",
                "Bags", "Accessories", "Other"
            };

        public static void InitializeSecret(string dataDir)
        {
            lock (_secretLock)
            {
                Directory.CreateDirectory(dataDir);
                string keyPath = Path.Combine(dataDir, "secret.key");

                if (File.Exists(keyPath))
                {
                    string hex = File.ReadAllText(keyPath, Encoding.UTF8).Trim();

                    if (hex.Length >= 32)
                    {
                        _hmacSecret = Encoding.UTF8.GetBytes(hex);
                        return;
                    }
                }

                byte[] random = RandomNumberGenerator.GetBytes(32);
                string newKey = Convert.ToHexString(random).ToLowerInvariant();

                File.WriteAllText(keyPath, newKey, Encoding.UTF8);
                _hmacSecret = Encoding.UTF8.GetBytes(newKey);
            }
        }

        public static string HashPassword(string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(16);

            using var pbkdf2 = new Rfc2898DeriveBytes(
                password, salt, 10000, HashAlgorithmName.SHA1);

            byte[] hash = pbkdf2.GetBytes(32);

            return Convert.ToBase64String(salt) + ":" +
                   Convert.ToBase64String(hash);
        }

        public static bool VerifyPassword(string password, string storedHash)
        {
            if (string.IsNullOrWhiteSpace(password) ||
                string.IsNullOrWhiteSpace(storedHash))
                return false;

            try
            {
                string[] parts = storedHash.Split(':');
                if (parts.Length != 2) return false;

                byte[] salt = Convert.FromBase64String(parts[0]);
                byte[] expected = Convert.FromBase64String(parts[1]);

                using var pbkdf2 = new Rfc2898DeriveBytes(
                    password, salt, 10000, HashAlgorithmName.SHA1);

                byte[] actual = pbkdf2.GetBytes(32);

                return ConstantTimeEquals(actual, expected);
            }
            catch
            {
                return false;
            }
        }

        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;

            return CryptographicOperations.FixedTimeEquals(a, b);
        }

        public static string CreateToken(User user, int ttlHours = 72)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var payload = new AuthPayload
            {
                userId = user.id,
                email = user.email,
                name = user.name,
                role = user.role,
                exp = now + (ttlHours * 3600L)
            };

            string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
            string payloadJson = JsonSerializer.Serialize(payload);

            string h = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            string p = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));

            string signingInput = h + "." + p;
            string sig = SignHmac(signingInput);

            return signingInput + "." + sig;
        }

        public static AuthPayload? VerifyToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            string[] parts = token.Split('.');
            if (parts.Length != 3)
                return null;

            try
            {
                string headerJson = Encoding.UTF8.GetString(
                    Base64UrlDecode(parts[0]));

                using JsonDocument header = JsonDocument.Parse(headerJson);

                if (!header.RootElement.TryGetProperty("alg", out var alg) ||
                    alg.GetString() != "HS256")
                    return null;

                string signingInput = parts[0] + "." + parts[1];
                string expectedSig = SignHmac(signingInput);

                byte[] actualBytes = Encoding.UTF8.GetBytes(parts[2]);
                byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedSig);

                if (!ConstantTimeEquals(actualBytes, expectedBytes))
                    return null;

                string payloadJson = Encoding.UTF8.GetString(
                    Base64UrlDecode(parts[1]));

                AuthPayload? payload =
                    JsonSerializer.Deserialize<AuthPayload>(
                        payloadJson, JsonOptions);

                if (payload == null)
                    return null;

                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                if (payload.exp <= now)
                    return null;

                return payload;
            }
            catch
            {
                return null;
            }
        }

        private static string SignHmac(string data)
        {
            byte[] secret = _hmacSecret
                ?? throw new InvalidOperationException(
                    "Security secret has not been initialized.");

            using var hmac = new HMACSHA256(secret);

            byte[] signature = hmac.ComputeHash(
                Encoding.UTF8.GetBytes(data));

            return Base64UrlEncode(signature);
        }

        private static string Base64UrlEncode(byte[] data)
        {
            return Convert.ToBase64String(data)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string input)
        {
            string s = input.Replace('-', '+').Replace('_', '/');

            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
                case 1: throw new FormatException("Invalid Base64URL data.");
            }

            return Convert.FromBase64String(s);
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            return Regex.IsMatch(
                email.Trim(),
                @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        }

        public static bool IsValidDate(string dateStr)
        {
            return DateTime.TryParseExact(
                dateStr,
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out _);
        }

        public static string CleanText(string value, int maxLen = 1000)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "";

            string trimmed = Regex.Replace(value.Trim(), @"\s+", " ");

            if (trimmed.Length > maxLen)
                trimmed = trimmed.Substring(0, maxLen);

            return trimmed;
        }

        public static string? SaveUploadedImage(
            string base64Data,
            string fileName,
            string uploadsDir,
            out string? error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(base64Data))
                return "";

            try
            {
                string rawBase64 = base64Data.Trim();
                string? mimeExt = null;

                if (rawBase64.StartsWith(
                    "data:", StringComparison.OrdinalIgnoreCase))
                {
                    int commaIdx = rawBase64.IndexOf(',');

                    if (commaIdx < 0)
                    {
                        error = "Invalid image data URI.";
                        return null;
                    }

                    string header = rawBase64
                        .Substring(0, commaIdx)
                        .ToLowerInvariant();

                    rawBase64 = rawBase64.Substring(commaIdx + 1);

                    if (header.Contains("image/png")) mimeExt = ".png";
                    else if (header.Contains("image/jpeg") ||
                             header.Contains("image/jpg")) mimeExt = ".jpg";
                    else if (header.Contains("image/webp")) mimeExt = ".webp";
                    else if (header.Contains("image/gif")) mimeExt = ".gif";
                    else
                    {
                        error = "Unsupported image format. Please upload PNG, JPG, WEBP, or GIF.";
                        return null;
                    }
                }

                byte[] bytes = Convert.FromBase64String(rawBase64);

                if (bytes.Length == 0 || bytes.Length > 5 * 1024 * 1024)
                {
                    error = "Image size must be between 1 byte and 5 MB.";
                    return null;
                }

                string? detectedExt = DetectImageExtension(bytes);

                if (detectedExt == null || 
                    (mimeExt != null && mimeExt != detectedExt))
                {
                    error = "Uploaded file does not appear to be a valid supported image.";
                    return null;
                }

                string safeId = "img_" +
                    Guid.NewGuid().ToString("N").Substring(0, 14) +
                    detectedExt;

                Directory.CreateDirectory(uploadsDir);

                File.WriteAllBytes(
                    Path.Combine(uploadsDir, safeId), bytes);

                return "/uploads/" + safeId;
            }
            catch
            {
                error = "Failed to decode uploaded image.";
                return null;
            }
        }

        private static string? DetectImageExtension(byte[] b)
        {
            if (b.Length >= 8 &&
                b[0] == 0x89 && b[1] == 0x50 &&
                b[2] == 0x4E && b[3] == 0x47)
                return ".png";

            if (b.Length >= 3 &&
                b[0] == 0xFF && b[1] == 0xD8 &&
                b[2] == 0xFF)
                return ".jpg";

            if (b.Length >= 6 &&
                b[0] == 0x47 && b[1] == 0x49 &&
                b[2] == 0x46)
                return ".gif";

            if (b.Length >= 12 &&
                b[0] == 0x52 && b[1] == 0x49 &&
                b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 &&
                b[10] == 0x42 && b[11] == 0x50)
                return ".webp";

            return null;
        }
    }
}
