using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CampusFind
{
    public class AuthPayload
    {
        public string userId { get; set; }
        public string email { get; set; }
        public string name { get; set; }
        public string role { get; set; }
        public long exp { get; set; }
    }

    public static class SecurityHelper
    {
        private static byte[] _hmacSecret;
        private static readonly object _secretLock = new object();
        private static readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public static readonly HashSet<string> AllowedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Electronics", "ID Cards", "Books", "Bags", "Accessories", "Other"
        };

        public static void InitializeSecret(string dataDir)
        {
            lock (_secretLock)
            {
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
                byte[] random = new byte[32];
                using (var rng = RandomNumberGenerator.Create())
                {
                    rng.GetBytes(random);
                }
                string newKey = BitConverter.ToString(random).Replace("-", "").ToLowerInvariant();
                Directory.CreateDirectory(dataDir);
                File.WriteAllText(keyPath, newKey, Encoding.UTF8);
                _hmacSecret = Encoding.UTF8.GetBytes(newKey);
            }
        }

        public static string HashPassword(string password)
        {
            byte[] salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(salt);
            }
            using (var pbkdf2 = new Rfc2898DeriveBytes(password, salt, 10000))
            {
                byte[] hash = pbkdf2.GetBytes(32);
                return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
            }
        }

        public static bool VerifyPassword(string password, string storedHash)
        {
            if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(storedHash))
                return false;

            string[] parts = storedHash.Split(':');
            if (parts.Length != 2) return false;

            byte[] salt = Convert.FromBase64String(parts[0]);
            byte[] expected = Convert.FromBase64String(parts[1]);

            using (var pbkdf2 = new Rfc2898DeriveBytes(password, salt, 10000))
            {
                byte[] actual = pbkdf2.GetBytes(32);
                return ConstantTimeEquals(actual, expected);
            }
        }

        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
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
                exp = now + (ttlHours * 3600)
            };
            string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
            string payloadJson = _json.Serialize(payload);

            string h = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            string p = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            string signingInput = h + "." + p;
            string sig = SignHmac(signingInput);
            return signingInput + "." + sig;
        }

        public static AuthPayload VerifyToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            string[] parts = token.Split('.');
            if (parts.Length != 3) return null;

            string signingInput = parts[0] + "." + parts[1];
            string expectedSig = SignHmac(signingInput);
            if (!ConstantTimeEquals(Encoding.UTF8.GetBytes(parts[2]), Encoding.UTF8.GetBytes(expectedSig)))
                return null;

            try
            {
                byte[] payloadBytes = Base64UrlDecode(parts[1]);
                string payloadJson = Encoding.UTF8.GetString(payloadBytes);
                AuthPayload payload = _json.Deserialize<AuthPayload>(payloadJson);
                if (payload == null) return null;
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (payload.exp < now) return null;
                return payload;
            }
            catch
            {
                return null;
            }
        }

        private static string SignHmac(string data)
        {
            using (var hmac = new HMACSHA256(_hmacSecret))
            {
                byte[] sigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
                return Base64UrlEncode(sigBytes);
            }
        }

        private static string Base64UrlEncode(byte[] data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string input)
        {
            string s = input.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return Convert.FromBase64String(s);
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            return Regex.IsMatch(email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        }

        public static bool IsValidDate(string dateStr)
        {
            DateTime dt;
            return DateTime.TryParseExact(dateStr, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out dt);
        }

        public static string CleanText(string value, int maxLen = 1000)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string trimmed = Regex.Replace(value.Trim(), @"\s+", " ");
            if (trimmed.Length > maxLen) trimmed = trimmed.Substring(0, maxLen);
            return trimmed;
        }

        public static string SaveUploadedImage(string base64Data, string fileName, string uploadsDir, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(base64Data)) return "";

            try
            {
                string rawBase64 = base64Data.Trim();
                string mimeExt = null;

                if (rawBase64.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int commaIdx = rawBase64.IndexOf(',');
                    if (commaIdx < 0)
                    {
                        error = "Invalid image data URI.";
                        return null;
                    }
                    string header = rawBase64.Substring(0, commaIdx).ToLowerInvariant();
                    rawBase64 = rawBase64.Substring(commaIdx + 1);
                    if (header.Contains("image/png")) mimeExt = ".png";
                    else if (header.Contains("image/jpeg") || header.Contains("image/jpg")) mimeExt = ".jpg";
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

                // Magic bytes check
                string detectedExt = DetectImageExtension(bytes);
                if (detectedExt == null)
                {
                    error = "Uploaded file does not appear to be a valid PNG, JPG, GIF, or WEBP image.";
                    return null;
                }

                string ext = mimeExt ?? detectedExt;
                string safeId = "img_" + Guid.NewGuid().ToString("N").Substring(0, 14) + ext;
                Directory.CreateDirectory(uploadsDir);
                File.WriteAllBytes(Path.Combine(uploadsDir, safeId), bytes);
                return "/uploads/" + safeId;
            }
            catch
            {
                error = "Failed to decode uploaded image.";
                return null;
            }
        }

        private static string DetectImageExtension(byte[] b)
        {
            if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
                return ".png";
            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return ".jpg";
            if (b.Length >= 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46)
                return ".gif";
            if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50)
                return ".webp";
            return null;
        }
    }
}
