using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CampusFind
{
    public class SimpleHttpRequest
    {
        public string HttpMethod { get; set; }
        public string Path { get; set; }
        public NameValueCollection QueryString { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public string BodyText { get; set; }
    }

    public class Program
    {
        private static DatabaseStore _db;
        private static string _frontendDir;
        private static string _uploadsDir;
        private static readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 50 * 1024 * 1024 };

        public static void Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string projectRoot = Directory.Exists(Path.Combine(baseDir, "frontend"))
                ? baseDir
                : Path.GetFullPath(Path.Combine(baseDir, ".."));

            int port = 8080;
            foreach (string arg in args)
            {
                if (arg.StartsWith("--port="))
                {
                    int p;
                    if (int.TryParse(arg.Substring(7), out p) && p > 0) port = p;
                }
                else if (arg.StartsWith("--root="))
                {
                    projectRoot = arg.Substring(7);
                }
            }

            _frontendDir = Path.Combine(projectRoot, "frontend");
            string dataDir = Path.Combine(projectRoot, "data");
            _uploadsDir = Path.Combine(dataDir, "uploads");

            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(_uploadsDir);

            SecurityHelper.InitializeSecret(dataDir);
            _db = new DatabaseStore(dataDir);

            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            Console.WriteLine(string.Format("CampusFind AI server running at http://localhost:{0}/", port));
            Console.WriteLine("Frontend directory: " + _frontendDir);
            Console.WriteLine("Data directory: " + dataDir);
            Console.WriteLine("Active AI Engine: " + AiMatchingService.GetActiveProvider().EngineName);

            while (true)
            {
                try
                {
                    var client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                }
                catch (SocketException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Listener error: " + ex.Message);
                }
            }
        }

        private static void HandleClient(TcpClient client)
        {
            using (client)
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 15000;
                using (var stream = client.GetStream())
                {
                    try
                    {
                        var req = ParseHttpRequest(stream);
                        if (req == null) return;

                        if (req.HttpMethod == "OPTIONS")
                        {
                            WriteHttpResponse(stream, 204, "No Content", "text/plain", new byte[0]);
                            return;
                        }

                        if (req.Path.StartsWith("/api/"))
                        {
                            RouteApi(req, stream);
                            return;
                        }

                        if (req.Path.StartsWith("/uploads/"))
                        {
                            ServeUploadedFile(stream, req.Path.Substring("/uploads/".Length));
                            return;
                        }

                        ServeFrontendFile(stream, req.Path);
                    }
                    catch (Exception ex)
                    {
                        SendJson(stream, 500, new { error = "Internal server error: " + ex.Message });
                    }
                }
            }
        }

        private static SimpleHttpRequest ParseHttpRequest(NetworkStream stream)
        {
            var headerBytes = new MemoryStream();
            byte[] buf = new byte[1];
            int state = 0; // look for \r\n\r\n
            while (headerBytes.Length < 65536)
            {
                int read = stream.Read(buf, 0, 1);
                if (read <= 0) return null;
                headerBytes.WriteByte(buf[0]);
                byte b = buf[0];
                if ((state == 0 && b == '\r') || (state == 2 && b == '\r')) state++;
                else if ((state == 1 && b == '\n') || (state == 3 && b == '\n')) state++;
                else state = (b == '\r') ? 1 : 0;
                if (state == 4) break;
            }

            string headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return null;

            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2) return null;

            string method = requestLine[0].Trim().ToUpperInvariant();
            string rawTarget = requestLine[1].Trim();

            string path = rawTarget;
            var query = new NameValueCollection();
            int qIdx = rawTarget.IndexOf('?');
            if (qIdx >= 0)
            {
                path = rawTarget.Substring(0, qIdx);
                string qs = rawTarget.Substring(qIdx + 1);
                foreach (string pair in qs.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq >= 0)
                    {
                        string k = Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '));
                        string v = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                        query[k] = v;
                    }
                    else
                    {
                        query[Uri.UnescapeDataString(pair)] = "";
                    }
                }
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    string k = lines[i].Substring(0, colon).Trim();
                    string v = lines[i].Substring(colon + 1).Trim();
                    headers[k] = v;
                }
            }

            string bodyText = "";
            string clStr;
            int contentLength = 0;
            if (headers.TryGetValue("Content-Length", out clStr) && int.TryParse(clStr, out contentLength) && contentLength > 0)
            {
                if (contentLength > 15 * 1024 * 1024) throw new InvalidOperationException("Request payload too large.");
                byte[] bodyBytes = new byte[contentLength];
                int offset = 0;
                while (offset < contentLength)
                {
                    int n = stream.Read(bodyBytes, offset, contentLength - offset);
                    if (n <= 0) break;
                    offset += n;
                }
                bodyText = Encoding.UTF8.GetString(bodyBytes, 0, offset);
            }

            return new SimpleHttpRequest
            {
                HttpMethod = method,
                Path = Uri.UnescapeDataString(path),
                QueryString = query,
                Headers = headers,
                BodyText = bodyText
            };
        }

        private static void RouteApi(SimpleHttpRequest req, NetworkStream stream)
        {
            string path = req.Path;
            string method = req.HttpMethod;
            AuthPayload auth = GetAuth(req);

            if (path == "/api/health" && method == "GET")
            {
                var provider = AiMatchingService.GetActiveProvider();
                SendJson(stream, 200, new
                {
                    ok = true,
                    app = "CampusFind AI - Smart Lost & Found",
                    aiEngine = provider.EngineName,
                    isProductionAi = provider.IsProduction,
                    timestamp = DateTime.UtcNow.ToString("o")
                });
                return;
            }

            if (path == "/api/stats" && method == "GET")
            {
                HandleGetStats(stream);
                return;
            }

            if (path == "/api/auth/register" && method == "POST")
            {
                HandleRegister(req, stream);
                return;
            }

            if (path == "/api/auth/login" && method == "POST")
            {
                HandleLogin(req, stream);
                return;
            }

            if (path == "/api/auth/me" && method == "GET")
            {
                if (auth == null) { SendJson(stream, 401, new { error = "Authentication required." }); return; }
                HandleGetMe(stream, auth);
                return;
            }

            if (path == "/api/reports" && method == "GET")
            {
                HandleGetReports(req, stream, auth);
                return;
            }

            if (path == "/api/reports" && method == "POST")
            {
                if (auth == null) { SendJson(stream, 401, new { error = "Please sign in as a student or staff member to submit a report." }); return; }
                HandleCreateReport(req, stream, auth);
                return;
            }

            if (path == "/api/ai/compare" && method == "POST")
            {
                HandleAiCompare(req, stream);
                return;
            }

            if (path == "/api/office/inquiries" && method == "POST")
            {
                HandleCreateInquiry(req, stream, auth);
                return;
            }

            if (path == "/api/student/dashboard" && method == "GET")
            {
                if (auth == null) { SendJson(stream, 401, new { error = "Authentication required." }); return; }
                HandleStudentDashboard(stream, auth);
                return;
            }

            if (path == "/api/notifications/read" && method == "POST")
            {
                if (auth == null) { SendJson(stream, 401, new { error = "Authentication required." }); return; }
                HandleMarkNotificationsRead(req, stream, auth);
                return;
            }

            // Admin-only routes with strict RBAC
            if (path.StartsWith("/api/admin/"))
            {
                if (auth == null)
                {
                    SendJson(stream, 401, new { error = "Authentication required." });
                    return;
                }
                if (!string.Equals(auth.role, "admin", StringComparison.OrdinalIgnoreCase))
                {
                    SendJson(stream, 403, new { error = "Access denied. Only authorized college administrators can access this feature." });
                    return;
                }

                if (path == "/api/admin/overview" && method == "GET")
                {
                    HandleAdminOverview(stream);
                    return;
                }
                if (path == "/api/admin/reports/review" && method == "POST")
                {
                    HandleAdminReviewReport(req, stream);
                    return;
                }
                if (path == "/api/admin/matches/action" && method == "POST")
                {
                    HandleAdminMatchAction(req, stream);
                    return;
                }
                if (path == "/api/admin/ai/rescan" && method == "POST")
                {
                    HandleAdminRescan(stream);
                    return;
                }
                if (path == "/api/admin/inquiries/update" && method == "POST")
                {
                    HandleAdminUpdateInquiry(req, stream);
                    return;
                }
            }

            SendJson(stream, 404, new { error = "API endpoint not found." });
        }

        private static void HandleGetStats(NetworkStream stream)
        {
            var stats = _db.Read(db =>
            {
                var approved = db.reports.Where(r => r.moderationStatus != "Rejected").ToList();
                int totalLost = approved.Count(r => r.type == "lost");
                int totalFound = approved.Count(r => r.type == "found");
                int returnedCount = approved.Count(r => r.status == "Returned");
                int successfulMatches = db.matches.Count(m => m.status != "Dismissed");
                int pendingReview = db.reports.Count(r => r.moderationStatus == "PendingReview");

                var categories = new[] { "Electronics", "ID Cards", "Books", "Bags", "Accessories", "Other" }
                    .Select(c => new
                    {
                        category = c,
                        lost = approved.Count(r => r.type == "lost" && r.category == c),
                        found = approved.Count(r => r.type == "found" && r.category == c)
                    }).ToList();

                var recentLost = approved
                    .Where(r => r.type == "lost" && r.moderationStatus == "Approved")
                    .OrderByDescending(r => r.createdAt)
                    .Take(4)
                    .Select(r => SanitizeReport(r, null))
                    .ToList();

                var recentFound = approved
                    .Where(r => r.type == "found" && r.moderationStatus == "Approved")
                    .OrderByDescending(r => r.createdAt)
                    .Take(4)
                    .Select(r => SanitizeReport(r, null))
                    .ToList();

                return new
                {
                    totalLost = totalLost,
                    totalFound = totalFound,
                    successfulMatches = successfulMatches,
                    returnedItems = returnedCount,
                    pendingReview = pendingReview,
                    totalReports = approved.Count,
                    categories = categories,
                    recentLost = recentLost,
                    recentFound = recentFound
                };
            });
            SendJson(stream, 200, stats);
        }

        private static void HandleRegister(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON request body." }); return; }

            string name = SecurityHelper.CleanText(GetStr(body, "name"), 80);
            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120).ToLowerInvariant();
            string password = GetStr(body, "password") ?? "";
            string studentId = SecurityHelper.CleanText(GetStr(body, "studentId"), 40);
            string department = SecurityHelper.CleanText(GetStr(body, "department"), 80);
            string phone = SecurityHelper.CleanText(GetStr(body, "phone"), 30);

            if (name.Length < 2) { SendJson(stream, 400, new { error = "Full name must be at least 2 characters." }); return; }
            if (!SecurityHelper.IsValidEmail(email)) { SendJson(stream, 400, new { error = "Please provide a valid college email address." }); return; }
            if (password.Length < 6) { SendJson(stream, 400, new { error = "Password must be at least 6 characters long." }); return; }
            if (studentId.Length < 2) { SendJson(stream, 400, new { error = "Student Roll/ID number is required." }); return; }

            User created = _db.Write(db =>
            {
                if (db.users.Any(u => string.Equals(u.email, email, StringComparison.OrdinalIgnoreCase)))
                    return null;

                var newUser = new User
                {
                    id = "usr_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                    name = name,
                    email = email,
                    studentId = studentId,
                    department = string.IsNullOrWhiteSpace(department) ? "General" : department,
                    phone = phone,
                    role = "student",
                    passwordHash = SecurityHelper.HashPassword(password),
                    createdAt = DateTime.UtcNow.ToString("o")
                };
                db.users.Add(newUser);
                return newUser;
            });

            if (created == null)
            {
                SendJson(stream, 409, new { error = "An account with this email already exists. Please sign in instead." });
                return;
            }

            string token = SecurityHelper.CreateToken(created);
            SendJson(stream, 201, new
            {
                message = "Account created successfully! Welcome to CampusFind AI.",
                token = token,
                user = PublicUser(created)
            });
        }

        private static void HandleLogin(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON request body." }); return; }

            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120).ToLowerInvariant();
            string password = GetStr(body, "password") ?? "";

            if (!SecurityHelper.IsValidEmail(email) || string.IsNullOrEmpty(password))
            {
                SendJson(stream, 400, new { error = "Email and password are required." });
                return;
            }

            User user = _db.Read(db =>
                db.users.FirstOrDefault(u => string.Equals(u.email, email, StringComparison.OrdinalIgnoreCase)));

            if (user == null || !SecurityHelper.VerifyPassword(password, user.passwordHash))
            {
                SendJson(stream, 401, new { error = "Invalid email or password." });
                return;
            }

            string token = SecurityHelper.CreateToken(user);
            int unread = _db.Read(db => db.notifications.Count(n => n.userId == user.id && !n.isRead));

            SendJson(stream, 200, new
            {
                message = "Signed in successfully.",
                token = token,
                user = PublicUser(user),
                unreadNotifications = unread
            });
        }

        private static void HandleGetMe(NetworkStream stream, AuthPayload auth)
        {
            var data = _db.Read(db =>
            {
                var u = db.users.FirstOrDefault(x => x.id == auth.userId);
                if (u == null) return null;
                int unread = db.notifications.Count(n => n.userId == u.id && !n.isRead);
                return new { user = PublicUser(u), unreadNotifications = unread };
            });

            if (data == null) { SendJson(stream, 401, new { error = "User account not found." }); return; }
            SendJson(stream, 200, data);
        }

        private static void HandleGetReports(SimpleHttpRequest req, NetworkStream stream, AuthPayload auth)
        {
            string type = (req.QueryString["type"] ?? "").Trim().ToLowerInvariant();
            string category = (req.QueryString["category"] ?? "").Trim();
            string q = (req.QueryString["q"] ?? "").Trim().ToLowerInvariant();
            string status = (req.QueryString["status"] ?? "").Trim();

            var list = _db.Read(db =>
            {
                var query = db.reports.Where(r => r.moderationStatus == "Approved");

                if (type == "lost" || type == "found")
                    query = query.Where(r => r.type == type);

                if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "All", StringComparison.OrdinalIgnoreCase))
                    query = query.Where(r => string.Equals(r.category, category, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
                    query = query.Where(r => string.Equals(r.status, status, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(q))
                {
                    query = query.Where(r =>
                        (r.title ?? "").ToLowerInvariant().Contains(q) ||
                        (r.description ?? "").ToLowerInvariant().Contains(q) ||
                        (r.location ?? "").ToLowerInvariant().Contains(q) ||
                        (r.category ?? "").ToLowerInvariant().Contains(q));
                }

                return query
                    .OrderByDescending(r => r.createdAt)
                    .Select(r => SanitizeReport(r, auth))
                    .ToList();
            });

            SendJson(stream, 200, new { reports = list, count = list.Count });
        }

        private static void HandleCreateReport(SimpleHttpRequest req, NetworkStream stream, AuthPayload auth)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }

            string type = SecurityHelper.CleanText(GetStr(body, "type"), 10).ToLowerInvariant();
            string title = SecurityHelper.CleanText(GetStr(body, "title"), 100);
            string category = SecurityHelper.CleanText(GetStr(body, "category"), 40);
            string description = SecurityHelper.CleanText(GetStr(body, "description"), 1000);
            string location = SecurityHelper.CleanText(GetStr(body, "location"), 140);
            string itemDate = SecurityHelper.CleanText(GetStr(body, "itemDate"), 20);
            string contactName = SecurityHelper.CleanText(GetStr(body, "contactName"), 80);
            string contactEmail = SecurityHelper.CleanText(GetStr(body, "contactEmail"), 120);
            string contactPhone = SecurityHelper.CleanText(GetStr(body, "contactPhone"), 30);
            string imageBase64 = GetStr(body, "imageBase64");
            string imageFileName = GetStr(body, "imageFileName");

            if (type != "lost" && type != "found")
            { SendJson(stream, 400, new { error = "Report type must be 'lost' or 'found'." }); return; }
            if (title.Length < 2)
            { SendJson(stream, 400, new { error = "Please enter an item name (at least 2 characters)." }); return; }
            if (!SecurityHelper.AllowedCategories.Contains(category))
            { SendJson(stream, 400, new { error = "Please select a valid category." }); return; }
            if (description.Length < 8)
            { SendJson(stream, 400, new { error = "Please provide a detailed item description (at least 8 characters) for accurate AI matching." }); return; }
            if (location.Length < 2)
            { SendJson(stream, 400, new { error = "Please enter the campus location." }); return; }
            if (!SecurityHelper.IsValidDate(itemDate))
            { SendJson(stream, 400, new { error = "Please enter a valid date (YYYY-MM-DD)." }); return; }
            if (contactName.Length < 2)
            { SendJson(stream, 400, new { error = "Contact name is required." }); return; }
            if (!SecurityHelper.IsValidEmail(contactEmail))
            { SendJson(stream, 400, new { error = "A valid contact email is required." }); return; }

            string imageUrl = "";
            if (!string.IsNullOrWhiteSpace(imageBase64))
            {
                string imgErr;
                imageUrl = SecurityHelper.SaveUploadedImage(imageBase64, imageFileName, _uploadsDir, out imgErr);
                if (imageUrl == null)
                {
                    SendJson(stream, 400, new { error = imgErr });
                    return;
                }
            }

            string now = DateTime.UtcNow.ToString("o");
            var report = new ItemReport
            {
                id = "rep_" + type + "_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                type = type,
                title = title,
                category = category,
                description = description,
                location = location,
                itemDate = itemDate,
                imageUrl = imageUrl,
                contactName = contactName,
                contactEmail = contactEmail,
                contactPhone = contactPhone,
                userId = auth.userId,
                status = "Pending",
                moderationStatus = "Approved",
                moderationNote = "",
                createdAt = now,
                updatedAt = now
            };

            bool isDuplicate = false;
            List<MatchRecord> newMatches = null;
            List<object> enrichedMatches = new List<object>();

            _db.Write(db =>
            {
                if (_db.IsDuplicateReportUnsafe(db, report))
                {
                    isDuplicate = true;
                    return 0;
                }

                db.reports.Add(report);
                newMatches = _db.RunMatchingForReportUnsafe(db, report);

                foreach (var m in newMatches)
                {
                    var counterpartId = report.type == "lost" ? m.foundReportId : m.lostReportId;
                    var counterpart = db.reports.FirstOrDefault(r => r.id == counterpartId);
                    enrichedMatches.Add(new
                    {
                        match = m,
                        counterpart = counterpart != null ? SanitizeReport(counterpart, auth, true) : null
                    });
                }
                return 1;
            });

            if (isDuplicate)
            {
                SendJson(stream, 409, new
                {
                    error = "Duplicate report detected: you already submitted a very similar " + type + " report within the last 24 hours. Please check your Student Dashboard."
                });
                return;
            }

            SendJson(stream, 201, new
            {
                message = newMatches.Count > 0
                    ? string.Format("Report submitted! Possible Match Found! AI identified {0} potential match(es).", newMatches.Count)
                    : "Report submitted successfully! Our AI engine will notify you immediately if a matching item is reported.",
                report = report,
                matchesFound = newMatches.Count,
                matches = enrichedMatches
            });
        }

        private static void HandleAiCompare(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }

            var lost = new ItemReport
            {
                title = SecurityHelper.CleanText(GetStr(body, "lostTitle"), 120),
                description = SecurityHelper.CleanText(GetStr(body, "lostDesc"), 1000),
                category = SecurityHelper.CleanText(GetStr(body, "lostCategory"), 40),
                location = SecurityHelper.CleanText(GetStr(body, "lostLocation"), 140),
                itemDate = DateTime.UtcNow.ToString("yyyy-MM-dd")
            };
            var found = new ItemReport
            {
                title = SecurityHelper.CleanText(GetStr(body, "foundTitle"), 120),
                description = SecurityHelper.CleanText(GetStr(body, "foundDesc"), 1000),
                category = SecurityHelper.CleanText(GetStr(body, "foundCategory"), 40),
                location = SecurityHelper.CleanText(GetStr(body, "foundLocation"), 140),
                itemDate = DateTime.UtcNow.ToString("yyyy-MM-dd")
            };

            var corpus = _db.Read(db => db.reports.ToList());
            var provider = AiMatchingService.GetActiveProvider();
            var result = provider.ComputeSimilarity(lost, found, corpus);

            SendJson(stream, 200, new
            {
                similarityScore = result.SimilarityScore,
                confidenceLabel = result.ConfidenceLabel,
                isMatch = result.SimilarityScore >= AiMatchingService.MatchThreshold,
                threshold = AiMatchingService.MatchThreshold,
                matchedKeywords = result.MatchedKeywords,
                breakdown = result.Breakdown,
                engineMode = result.EngineMode,
                isProductionAi = provider.IsProduction
            });
        }

        private static void HandleStudentDashboard(NetworkStream stream, AuthPayload auth)
        {
            var payload = _db.Read(db =>
            {
                var myReports = db.reports
                    .Where(r => r.userId == auth.userId)
                    .OrderByDescending(r => r.createdAt)
                    .ToList();

                var myReportIds = new HashSet<string>(myReports.Select(r => r.id));

                var myMatches = db.matches
                    .Where(m => m.status != "Dismissed" &&
                                (myReportIds.Contains(m.lostReportId) || myReportIds.Contains(m.foundReportId)))
                    .OrderByDescending(m => m.similarityScore)
                    .Select(m =>
                    {
                        var lost = db.reports.FirstOrDefault(r => r.id == m.lostReportId);
                        var found = db.reports.FirstOrDefault(r => r.id == m.foundReportId);
                        return new
                        {
                            match = m,
                            lostReport = lost != null ? SanitizeReport(lost, auth, true) : null,
                            foundReport = found != null ? SanitizeReport(found, auth, true) : null
                        };
                    })
                    .ToList();

                var myNotifications = db.notifications
                    .Where(n => n.userId == auth.userId)
                    .OrderByDescending(n => n.createdAt)
                    .ToList();

                var myInquiries = db.inquiries
                    .Where(i => i.userId == auth.userId)
                    .OrderByDescending(i => i.createdAt)
                    .ToList();

                return new
                {
                    lostReports = myReports.Where(r => r.type == "lost").ToList(),
                    foundReports = myReports.Where(r => r.type == "found").ToList(),
                    matches = myMatches,
                    notifications = myNotifications,
                    unreadCount = myNotifications.Count(n => !n.isRead),
                    inquiries = myInquiries
                };
            });

            SendJson(stream, 200, payload);
        }

        private static void HandleMarkNotificationsRead(SimpleHttpRequest req, NetworkStream stream, AuthPayload auth)
        {
            var body = ReadJsonBody(req) ?? new Dictionary<string, object>();
            string notificationId = GetStr(body, "notificationId");

            int updated = _db.Write(db =>
            {
                int count = 0;
                foreach (var n in db.notifications)
                {
                    if (n.userId != auth.userId) continue;
                    if (string.IsNullOrWhiteSpace(notificationId) || n.id == notificationId)
                    {
                        if (!n.isRead)
                        {
                            n.isRead = true;
                            count++;
                        }
                    }
                }
                return count;
            });

            SendJson(stream, 200, new { ok = true, markedRead = updated });
        }

        private static void HandleCreateInquiry(SimpleHttpRequest req, NetworkStream stream, AuthPayload auth)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }

            string name = SecurityHelper.CleanText(GetStr(body, "name"), 80);
            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120);
            string reportId = SecurityHelper.CleanText(GetStr(body, "reportId"), 60);
            string subject = SecurityHelper.CleanText(GetStr(body, "subject"), 120);
            string message = SecurityHelper.CleanText(GetStr(body, "message"), 1000);
            string preferredPickupTime = SecurityHelper.CleanText(GetStr(body, "preferredPickupTime"), 80);

            if (name.Length < 2) { SendJson(stream, 400, new { error = "Your name is required." }); return; }
            if (!SecurityHelper.IsValidEmail(email)) { SendJson(stream, 400, new { error = "Please provide a valid email address." }); return; }
            if (message.Length < 5) { SendJson(stream, 400, new { error = "Please enter a brief message for the office staff." }); return; }

            var inquiry = new OfficeInquiry
            {
                id = "inq_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                userId = auth != null ? auth.userId : "",
                name = name,
                email = email,
                reportId = reportId,
                subject = string.IsNullOrWhiteSpace(subject) ? "Item Collection Inquiry" : subject,
                message = message,
                preferredPickupTime = preferredPickupTime,
                status = "Open",
                createdAt = DateTime.UtcNow.ToString("o")
            };

            _db.Write(db =>
            {
                db.inquiries.Add(inquiry);
                return 1;
            });

            SendJson(stream, 201, new
            {
                message = "Your inquiry has been sent to the Campus Lost & Found Office (Admin Block, Room 102).",
                inquiry = inquiry
            });
        }

        private static void HandleAdminOverview(NetworkStream stream)
        {
            var data = _db.Read(db =>
            {
                var allReports = db.reports.OrderByDescending(r => r.createdAt).ToList();
                var allMatches = db.matches
                    .OrderByDescending(m => m.similarityScore)
                    .Select(m => new
                    {
                        match = m,
                        lostReport = db.reports.FirstOrDefault(r => r.id == m.lostReportId),
                        foundReport = db.reports.FirstOrDefault(r => r.id == m.foundReportId)
                    })
                    .ToList();

                var inquiries = db.inquiries.OrderByDescending(i => i.createdAt).ToList();
                var users = db.users.Select(PublicUser).ToList();

                var stats = new
                {
                    totalReports = allReports.Count,
                    totalLost = allReports.Count(r => r.type == "lost"),
                    totalFound = allReports.Count(r => r.type == "found"),
                    pendingReview = allReports.Count(r => r.moderationStatus == "PendingReview"),
                    approvedReports = allReports.Count(r => r.moderationStatus == "Approved"),
                    rejectedReports = allReports.Count(r => r.moderationStatus == "Rejected"),
                    activeMatches = db.matches.Count(m => m.status == "Suggested" || m.status == "Confirmed"),
                    returnedItems = allReports.Count(r => r.status == "Returned"),
                    openInquiries = inquiries.Count(i => i.status != "Resolved")
                };

                return new
                {
                    stats = stats,
                    reports = allReports,
                    matches = allMatches,
                    inquiries = inquiries,
                    users = users,
                    aiEngine = AiMatchingService.GetActiveProvider().EngineName
                };
            });

            SendJson(stream, 200, data);
        }

        private static void HandleAdminReviewReport(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }

            string reportId = GetStr(body, "reportId");
            string modStatus = GetStr(body, "moderationStatus");
            string itemStatus = GetStr(body, "status");
            string note = SecurityHelper.CleanText(GetStr(body, "note"), 300);

            if (string.IsNullOrWhiteSpace(reportId))
            { SendJson(stream, 400, new { error = "reportId is required." }); return; }

            var updated = _db.Write(db =>
            {
                var rep = db.reports.FirstOrDefault(r => r.id == reportId);
                if (rep == null) return null;

                string now = DateTime.UtcNow.ToString("o");
                if (!string.IsNullOrWhiteSpace(modStatus))
                {
                    if (modStatus != "Approved" && modStatus != "Rejected" && modStatus != "PendingReview")
                        return null;
                    rep.moderationStatus = modStatus;
                }
                if (!string.IsNullOrWhiteSpace(itemStatus))
                {
                    if (itemStatus != "Pending" && itemStatus != "Matched" && itemStatus != "Returned")
                        return null;
                    rep.status = itemStatus;
                }
                if (!string.IsNullOrEmpty(note))
                {
                    rep.moderationNote = note;
                }
                rep.updatedAt = now;

                if (!string.IsNullOrWhiteSpace(rep.userId))
                {
                    db.notifications.Add(new NotificationItem
                    {
                        id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                        userId = rep.userId,
                        type = "status_update",
                        title = "Report Status Updated",
                        message = string.Format("Your {0} report '{1}' is now {2} (Review: {3}).{4}",
                            rep.type, rep.title, rep.status, rep.moderationStatus,
                            string.IsNullOrWhiteSpace(note) ? "" : " Note: " + note),
                        relatedReportId = rep.id,
                        relatedMatchId = "",
                        isRead = false,
                        createdAt = now
                    });
                }

                if (rep.moderationStatus == "Approved" && rep.status != "Returned")
                {
                    _db.RunMatchingForReportUnsafe(db, rep);
                }

                return rep;
            });

            if (updated == null) { SendJson(stream, 404, new { error = "Report not found or invalid status value." }); return; }
            SendJson(stream, 200, new { message = "Report updated successfully.", report = updated });
        }

        private static void HandleAdminMatchAction(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }

            string matchId = GetStr(body, "matchId");
            string action = GetStr(body, "action");
            string adminNote = SecurityHelper.CleanText(GetStr(body, "adminNote"), 300);

            if (string.IsNullOrWhiteSpace(matchId) ||
                (action != "Confirmed" && action != "Dismissed" && action != "Returned" && action != "Suggested"))
            {
                SendJson(stream, 400, new { error = "Valid matchId and action (Confirmed, Dismissed, Returned) are required." });
                return;
            }

            var updated = _db.Write(db =>
            {
                var m = db.matches.FirstOrDefault(x => x.id == matchId);
                if (m == null) return null;

                string now = DateTime.UtcNow.ToString("o");
                m.status = action;
                if (!string.IsNullOrWhiteSpace(adminNote)) m.adminNote = adminNote;
                m.updatedAt = now;

                var lost = db.reports.FirstOrDefault(r => r.id == m.lostReportId);
                var found = db.reports.FirstOrDefault(r => r.id == m.foundReportId);

                if (action == "Returned")
                {
                    if (lost != null) { lost.status = "Returned"; lost.updatedAt = now; }
                    if (found != null) { found.status = "Returned"; found.updatedAt = now; }
                }
                else if (action == "Confirmed")
                {
                    if (lost != null && lost.status == "Pending") { lost.status = "Matched"; lost.updatedAt = now; }
                    if (found != null && found.status == "Pending") { found.status = "Matched"; found.updatedAt = now; }
                }

                if (lost != null && !string.IsNullOrWhiteSpace(lost.userId))
                {
                    db.notifications.Add(new NotificationItem
                    {
                        id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                        userId = lost.userId,
                        type = "status_update",
                        title = action == "Returned" ? "Item Marked as Returned!" : "Match " + action + " by Admin",
                        message = action == "Returned"
                            ? string.Format("Your lost item '{0}' has been marked as Returned by the Campus Office.", lost.title)
                            : string.Format("Admin marked match for '{0}' as {1}.", lost.title, action),
                        relatedReportId = lost.id,
                        relatedMatchId = m.id,
                        isRead = false,
                        createdAt = now
                    });
                }

                if (found != null && !string.IsNullOrWhiteSpace(found.userId) && (lost == null || found.userId != lost.userId))
                {
                    db.notifications.Add(new NotificationItem
                    {
                        id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                        userId = found.userId,
                        type = "status_update",
                        title = action == "Returned" ? "Found Item Returned to Owner!" : "Match " + action + " by Admin",
                        message = action == "Returned"
                            ? string.Format("Thank you! Found item '{0}' has been returned to its owner.", found.title)
                            : string.Format("Admin marked match for '{0}' as {1}.", found.title, action),
                        relatedReportId = found.id,
                        relatedMatchId = m.id,
                        isRead = false,
                        createdAt = now
                    });
                }

                return m;
            });

            if (updated == null) { SendJson(stream, 404, new { error = "Match record not found." }); return; }
            SendJson(stream, 200, new { message = "Match updated to " + action + ".", match = updated });
        }

        private static void HandleAdminRescan(NetworkStream stream)
        {
            int newCount = _db.Write(db =>
            {
                int added = 0;
                var activeLost = db.reports.Where(r => r.type == "lost" && r.moderationStatus == "Approved" && r.status != "Returned").ToList();
                foreach (var l in activeLost)
                {
                    added += _db.RunMatchingForReportUnsafe(db, l).Count;
                }
                return added;
            });

            SendJson(stream, 200, new
            {
                message = newCount > 0
                    ? string.Format("AI Rescan complete: discovered {0} new possible match(es)!", newCount)
                    : "AI Rescan complete: all active reports are up to date.",
                newMatches = newCount
            });
        }

        private static void HandleAdminUpdateInquiry(SimpleHttpRequest req, NetworkStream stream)
        {
            var body = ReadJsonBody(req);
            if (body == null) { SendJson(stream, 400, new { error = "Invalid JSON payload." }); return; }
            string id = GetStr(body, "id");
            string status = GetStr(body, "status");

            if (status != "Open" && status != "Scheduled" && status != "Resolved")
            { SendJson(stream, 400, new { error = "Invalid inquiry status." }); return; }

            var updated = _db.Write(db =>
            {
                var inq = db.inquiries.FirstOrDefault(i => i.id == id);
                if (inq == null) return null;
                inq.status = status;
                return inq;
            });

            if (updated == null) { SendJson(stream, 404, new { error = "Inquiry not found." }); return; }
            SendJson(stream, 200, new { message = "Inquiry status updated.", inquiry = updated });
        }

        // Helpers
        private static AuthPayload GetAuth(SimpleHttpRequest req)
        {
            string header;
            if (!req.Headers.TryGetValue("Authorization", out header) || string.IsNullOrWhiteSpace(header))
                return null;
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return SecurityHelper.VerifyToken(header.Substring(7).Trim());
            }
            return null;
        }

        private static object PublicUser(User u)
        {
            return new
            {
                id = u.id,
                name = u.name,
                email = u.email,
                studentId = u.studentId,
                department = u.department,
                phone = u.phone,
                role = u.role,
                createdAt = u.createdAt
            };
        }

        private static object SanitizeReport(ItemReport r, AuthPayload auth, bool showFullContact = false)
        {
            bool isPrivileged = showFullContact ||
                                (auth != null && (auth.role == "admin" || auth.userId == r.userId));
            return new
            {
                id = r.id,
                type = r.type,
                title = r.title,
                category = r.category,
                description = r.description,
                location = r.location,
                itemDate = r.itemDate,
                imageUrl = r.imageUrl,
                contactName = r.contactName,
                contactEmail = isPrivileged ? r.contactEmail : MaskEmail(r.contactEmail),
                contactPhone = isPrivileged ? r.contactPhone : MaskPhone(r.contactPhone),
                userId = r.userId,
                status = r.status,
                moderationStatus = r.moderationStatus,
                moderationNote = r.moderationNote,
                createdAt = r.createdAt,
                updatedAt = r.updatedAt
            };
        }

        private static string MaskEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@")) return "Campus Office";
            var parts = email.Split('@');
            string left = parts[0].Length > 2 ? parts[0].Substring(0, 2) + "***" : "***";
            return left + "@" + parts[1];
        }

        private static string MaskPhone(string phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return "";
            return phone.Length > 4 ? "******" + phone.Substring(phone.Length - 4) : "****";
        }

        private static Dictionary<string, object> ReadJsonBody(SimpleHttpRequest req)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(req.BodyText)) return null;
                return _json.Deserialize<Dictionary<string, object>>(req.BodyText);
            }
            catch
            {
                return null;
            }
        }

        private static string GetStr(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return val.ToString();
            return "";
        }

        private static void SendJson(NetworkStream stream, int statusCode, object data)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(_json.Serialize(data));
            WriteHttpResponse(stream, statusCode, ReasonPhrase(statusCode), "application/json; charset=utf-8", bytes);
        }

        private static void ServeUploadedFile(NetworkStream stream, string relPath)
        {
            string safeName = Path.GetFileName(relPath);
            string fullPath = Path.Combine(_uploadsDir, safeName);
            if (!File.Exists(fullPath))
            {
                WriteHttpResponse(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not Found"));
                return;
            }
            ServeFileBytes(stream, fullPath);
        }

        private static void ServeFrontendFile(NetworkStream stream, string urlPath)
        {
            string rel = (urlPath == "/" || string.IsNullOrWhiteSpace(urlPath)) ? "index.html" : urlPath.TrimStart('/');
            rel = rel.Replace('/', Path.DirectorySeparatorChar);

            string fullBase = Path.GetFullPath(_frontendDir);
            string candidate = Path.GetFullPath(Path.Combine(fullBase, rel));

            if (!candidate.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase))
            {
                WriteHttpResponse(stream, 403, "Forbidden", "text/plain", Encoding.UTF8.GetBytes("Forbidden"));
                return;
            }

            if (!File.Exists(candidate))
            {
                candidate = Path.Combine(fullBase, "index.html");
            }

            ServeFileBytes(stream, candidate);
        }

        private static void ServeFileBytes(NetworkStream stream, string filePath)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            WriteHttpResponse(stream, 200, "OK", GetMimeType(Path.GetExtension(filePath)), bytes);
        }

        private static void WriteHttpResponse(NetworkStream stream, int statusCode, string reason, string contentType, byte[] body)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", statusCode, reason);
            sb.AppendFormat("Content-Type: {0}\r\n", contentType);
            sb.AppendFormat("Content-Length: {0}\r\n", body.Length);
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }

        private static string ReasonPhrase(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 201: return "Created";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 409: return "Conflict";
                default: return "Internal Server Error";
            }
        }

        private static string GetMimeType(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": return "application/javascript; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                default: return "application/octet-stream";
            }
        }
    }
}
