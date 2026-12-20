using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace CampusFind
{
    public class ApiHandlers
    {
        private readonly DatabaseStore _db;
        private readonly string _uploadsDir;

        public ApiHandlers(DatabaseStore db, string uploadsDir)
        {
            _db = db;
            _uploadsDir = uploadsDir;
        }

        // ==================== Helpers ====================

        private static async Task<(bool Ok, JsonElement Body)> TryReadBodyAsync(HttpRequest request)
        {
            try
            {
                JsonElement body = await JsonSerializer.DeserializeAsync<JsonElement>(
                    request.Body,
                    cancellationToken: request.HttpContext.RequestAborted);

                return (body.ValueKind == JsonValueKind.Object, body);
            }
            catch
            {
                return (false, default);
            }
        }

        private static string GetStr(JsonElement body, string key)
        {
            if (body.ValueKind == JsonValueKind.Object &&
                body.TryGetProperty(key, out JsonElement value))
            {
                return value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? ""
                    : value.ValueKind == JsonValueKind.Null
                        ? ""
                        : value.ToString();
            }

            return "";
        }

        private static AuthPayload? GetAuth(HttpContext context)
        {
            string? header = context.Request.Headers.Authorization.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(header))
                return null;

            if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return null;

            return SecurityHelper.VerifyToken(header.Substring(7).Trim());
        }

        private static IResult? RequireAdmin(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            if (auth == null)
            {
                return Results.Json(
                    new { error = "Authentication required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!string.Equals(auth.role, "admin", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(
                    new { error = "Access denied. Only authorized college administrators can access this feature." },
                    statusCode: StatusCodes.Status403Forbidden);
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

        private static object SanitizeReport(ItemReport r, AuthPayload? auth, bool showFullContact = false)
        {
            bool isPrivileged = showFullContact ||
                                (auth != null &&
                                 (string.Equals(auth.role, "admin", StringComparison.OrdinalIgnoreCase) ||
                                  auth.userId == r.userId));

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
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
                return "Campus Office";

            string[] parts = email.Split('@');
            string left = parts[0].Length > 2 ? parts[0].Substring(0, 2) + "***" : "***";
            return left + "@" + parts[1];
        }

        private static string MaskPhone(string phone)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return "";

            return phone.Length > 4 ? "******" + phone.Substring(phone.Length - 4) : "****";
        }

        // ==================== Public & Auth Endpoints ====================

        public IResult Health()
        {
            IMatchingProvider provider = AiMatchingService.GetActiveProvider();

            return Results.Ok(new
            {
                ok = true,
                app = "CampusFind AI - Smart Lost & Found",
                aiEngine = provider.EngineName,
                isProductionAi = provider.IsProduction,
                timestamp = DateTime.UtcNow.ToString("o")
            });
        }

        public IResult GetStats()
        {
            var stats = _db.Read(db =>
            {
                List<ItemReport> approved = db.reports
                    .Where(r => r.moderationStatus != "Rejected")
                    .ToList();

                int totalLost = approved.Count(r => r.type == "lost");
                int totalFound = approved.Count(r => r.type == "found");
                int returnedCount = approved.Count(r => r.status == "Returned");
                int successfulMatches = db.matches.Count(m => m.status != "Dismissed");
                int pendingReview = db.reports.Count(r => r.moderationStatus == "PendingReview");

                var categories = new[]
                {
                    "Electronics", "ID Cards", "Books", "Bags", "Accessories", "Other"
                }
                .Select(c => new
                {
                    category = c,
                    lost = approved.Count(r => r.type == "lost" && r.category == c),
                    found = approved.Count(r => r.type == "found" && r.category == c)
                })
                .ToList();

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
                    totalLost,
                    totalFound,
                    successfulMatches,
                    returnedItems = returnedCount,
                    pendingReview,
                    totalReports = approved.Count,
                    categories,
                    recentLost,
                    recentFound
                };
            });

            return Results.Ok(stats);
        }

        public async Task<IResult> Register(HttpContext context)
        {
            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON request body." });

            string name = SecurityHelper.CleanText(GetStr(body, "name"), 80);
            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120).ToLowerInvariant();
            string password = GetStr(body, "password");
            string studentId = SecurityHelper.CleanText(GetStr(body, "studentId"), 40);
            string department = SecurityHelper.CleanText(GetStr(body, "department"), 80);
            string phone = SecurityHelper.CleanText(GetStr(body, "phone"), 30);

            if (name.Length < 2)
                return Results.BadRequest(new { error = "Full name must be at least 2 characters." });
            if (!SecurityHelper.IsValidEmail(email))
                return Results.BadRequest(new { error = "Please provide a valid college email address." });
            if (password.Length < 6)
                return Results.BadRequest(new { error = "Password must be at least 6 characters long." });
            if (studentId.Length < 2)
                return Results.BadRequest(new { error = "Student Roll/ID number is required." });

            User? created = _db.Write(db =>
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
                return Results.Conflict(new
                {
                    error = "An account with this email already exists. Please sign in instead."
                });
            }

            string token = SecurityHelper.CreateToken(created);

            return Results.Json(new
            {
                message = "Account created successfully! Welcome to CampusFind AI.",
                token,
                user = PublicUser(created)
            }, statusCode: StatusCodes.Status201Created);
        }

        public async Task<IResult> Login(HttpContext context)
        {
            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON request body." });

            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120).ToLowerInvariant();
            string password = GetStr(body, "password");

            if (!SecurityHelper.IsValidEmail(email) || string.IsNullOrEmpty(password))
                return Results.BadRequest(new { error = "Email and password are required." });

            User? user = _db.Read(db =>
                db.users.FirstOrDefault(u =>
                    string.Equals(u.email, email, StringComparison.OrdinalIgnoreCase)));

            if (user == null || !SecurityHelper.VerifyPassword(password, user.passwordHash))
            {
                return Results.Json(
                    new { error = "Invalid email or password." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            string token = SecurityHelper.CreateToken(user);
            int unread = _db.Read(db => db.notifications.Count(n => n.userId == user.id && !n.isRead));

            return Results.Ok(new
            {
                message = "Signed in successfully.",
                token,
                user = PublicUser(user),
                unreadNotifications = unread
            });
        }

        public IResult GetMe(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            if (auth == null)
            {
                return Results.Json(
                    new { error = "Authentication required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var data = _db.Read<object?>(db =>
            {
                User? user = db.users.FirstOrDefault(x => x.id == auth.userId);
                if (user == null)
                    return null;

                int unread = db.notifications.Count(n => n.userId == user.id && !n.isRead);
                return new
                {
                    user = PublicUser(user),
                    unreadNotifications = unread
                };
            });

            if (data == null)
            {
                return Results.Json(
                    new { error = "User account not found." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(data);
        }

        // ==================== Reports & AI Matching ====================

        public IResult GetReports(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            IQueryCollection queryParams = context.Request.Query;

            string type = (queryParams["type"].FirstOrDefault() ?? "").Trim().ToLowerInvariant();
            string category = (queryParams["category"].FirstOrDefault() ?? "").Trim();
            string q = (queryParams["q"].FirstOrDefault() ?? "").Trim().ToLowerInvariant();
            string status = (queryParams["status"].FirstOrDefault() ?? "").Trim();

            var list = _db.Read(db =>
            {
                IEnumerable<ItemReport> query = db.reports.Where(r => r.moderationStatus == "Approved");

                if (type == "lost" || type == "found")
                    query = query.Where(r => r.type == type);

                if (!string.IsNullOrWhiteSpace(category) &&
                    !string.Equals(category, "All", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(r =>
                        string.Equals(r.category, category, StringComparison.OrdinalIgnoreCase));
                }

                if (!string.IsNullOrWhiteSpace(status) &&
                    !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(r =>
                        string.Equals(r.status, status, StringComparison.OrdinalIgnoreCase));
                }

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

            return Results.Ok(new
            {
                reports = list,
                count = list.Count
            });
        }

        public async Task<IResult> CreateReport(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            if (auth == null)
            {
                return Results.Json(
                    new { error = "Please sign in as a student or staff member to submit a report." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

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
                return Results.BadRequest(new { error = "Report type must be 'lost' or 'found'." });
            if (title.Length < 2)
                return Results.BadRequest(new { error = "Please enter an item name (at least 2 characters)." });
            if (!SecurityHelper.AllowedCategories.Contains(category))
                return Results.BadRequest(new { error = "Please select a valid category." });
            if (description.Length < 8)
                return Results.BadRequest(new { error = "Please provide a detailed item description (at least 8 characters) for accurate AI matching." });
            if (location.Length < 2)
                return Results.BadRequest(new { error = "Please enter the campus location." });
            if (!SecurityHelper.IsValidDate(itemDate))
                return Results.BadRequest(new { error = "Please enter a valid date (YYYY-MM-DD)." });
            if (contactName.Length < 2)
                return Results.BadRequest(new { error = "Contact name is required." });
            if (!SecurityHelper.IsValidEmail(contactEmail))
                return Results.BadRequest(new { error = "A valid contact email is required." });

            string imageUrl = "";
            if (!string.IsNullOrWhiteSpace(imageBase64))
            {
                string? saved = SecurityHelper.SaveUploadedImage(
                    imageBase64, imageFileName, _uploadsDir, out string? imgErr);

                if (saved == null)
                    return Results.BadRequest(new { error = imgErr ?? "Invalid image upload." });

                imageUrl = saved;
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
            var newMatches = new List<MatchRecord>();
            var enrichedMatches = new List<object>();

            _db.Write(db =>
            {
                if (_db.IsDuplicateReportUnsafe(db, report))
                {
                    isDuplicate = true;
                    return 0;
                }

                db.reports.Add(report);
                newMatches = _db.RunMatchingForReportUnsafe(db, report);

                foreach (MatchRecord m in newMatches)
                {
                    string counterpartId = report.type == "lost" ? m.foundReportId : m.lostReportId;
                    ItemReport? counterpart = db.reports.FirstOrDefault(r => r.id == counterpartId);

                    enrichedMatches.Add(new
                    {
                        match = m,
                        counterpart = counterpart != null ? SanitizeReport(counterpart, auth ) : null
                    });
                }

                return 1;
            });

            if (isDuplicate)
            {
                return Results.Conflict(new
                {
                    error = "Duplicate report detected: you already submitted a very similar " +
                            type + " report within the last 24 hours. Please check your Student Dashboard."
                });
            }

            return Results.Json(new
            {
                message = newMatches.Count > 0
                    ? string.Format("Report submitted! Possible Match Found! AI identified {0} potential match(es).", newMatches.Count)
                    : "Report submitted successfully! Our AI engine will notify you immediately if a matching item is reported.",
                report = SanitizeReport(report, auth),
                matchesFound = newMatches.Count,
                matches = enrichedMatches
            }, statusCode: StatusCodes.Status201Created);
        }

        public async Task<IResult> AiCompare(HttpContext context)
        {
            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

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

            List<ItemReport> corpus = _db.Read(db => db.reports.ToList());
            IMatchingProvider provider = AiMatchingService.GetActiveProvider();
            MatchPairResult result = provider.ComputeSimilarity(lost, found, corpus);

            return Results.Ok(new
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

        // ==================== Student Dashboard, Notifications & Office ====================

        public IResult StudentDashboard(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            if (auth == null)
            {
                return Results.Json(
                    new { error = "Authentication required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var payload = _db.Read(db =>
            {
                List<ItemReport> myReports = db.reports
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
                        ItemReport? lost = db.reports.FirstOrDefault(r => r.id == m.lostReportId);
                        ItemReport? found = db.reports.FirstOrDefault(r => r.id == m.foundReportId);

                        return new
                        {
                            match = m,
                            lostReport = lost != null ? SanitizeReport(lost, auth ) : null,
                            foundReport = found != null ? SanitizeReport(found, auth ) : null
                        };
                    })
                    .ToList();

                List<NotificationItem> myNotifications = db.notifications
                    .Where(n => n.userId == auth.userId)
                    .OrderByDescending(n => n.createdAt)
                    .ToList();

                List<OfficeInquiry> myInquiries = db.inquiries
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

            return Results.Ok(payload);
        }

        public async Task<IResult> MarkNotificationsRead(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);
            if (auth == null)
            {
                return Results.Json(
                    new { error = "Authentication required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var (ok, body) = await TryReadBodyAsync(context.Request);
            string notificationId = ok ? GetStr(body, "notificationId") : "";

            int updated = _db.Write(db =>
            {
                int count = 0;
                foreach (NotificationItem n in db.notifications)
                {
                    if (n.userId != auth.userId)
                        continue;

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

            return Results.Ok(new
            {
                ok = true,
                markedRead = updated
            });
        }

        public async Task<IResult> CreateInquiry(HttpContext context)
        {
            AuthPayload? auth = GetAuth(context);

            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

            string name = SecurityHelper.CleanText(GetStr(body, "name"), 80);
            string email = SecurityHelper.CleanText(GetStr(body, "email"), 120);
            string reportId = SecurityHelper.CleanText(GetStr(body, "reportId"), 60);
            string subject = SecurityHelper.CleanText(GetStr(body, "subject"), 120);
            string message = SecurityHelper.CleanText(GetStr(body, "message"), 1000);
            string preferredPickupTime = SecurityHelper.CleanText(GetStr(body, "preferredPickupTime"), 80);

            if (name.Length < 2)
                return Results.BadRequest(new { error = "Your name is required." });
            if (!SecurityHelper.IsValidEmail(email))
                return Results.BadRequest(new { error = "Please provide a valid email address." });
            if (message.Length < 5)
                return Results.BadRequest(new { error = "Please enter a brief message for the office staff." });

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

            return Results.Json(new
            {
                message = "Your inquiry has been sent to the Campus Lost & Found Office (Admin Block, Room 102).",
                inquiry
            }, statusCode: StatusCodes.Status201Created);
        }

        // ==================== Admin Endpoints (RBAC Protected) ====================

        public IResult AdminOverview(HttpContext context)
        {
            IResult? forbidden = RequireAdmin(context);
            if (forbidden != null)
                return forbidden;

            var data = _db.Read(db =>
            {
                List<ItemReport> allReports = db.reports
                    .OrderByDescending(r => r.createdAt)
                    .ToList();

                var allMatches = db.matches
                    .OrderByDescending(m => m.similarityScore)
                    .Select(m => new
                    {
                        match = m,
                        lostReport = db.reports.FirstOrDefault(r => r.id == m.lostReportId),
                        foundReport = db.reports.FirstOrDefault(r => r.id == m.foundReportId)
                    })
                    .ToList();

                List<OfficeInquiry> inquiries = db.inquiries
                    .OrderByDescending(i => i.createdAt)
                    .ToList();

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
                    stats,
                    reports = allReports,
                    matches = allMatches,
                    inquiries,
                    users,
                    aiEngine = AiMatchingService.GetActiveProvider().EngineName
                };
            });

            return Results.Ok(data);
        }

        public async Task<IResult> AdminReviewReport(HttpContext context)
        {
            IResult? forbidden = RequireAdmin(context);
            if (forbidden != null)
                return forbidden;

            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

            string reportId = GetStr(body, "reportId");
            string modStatus = GetStr(body, "moderationStatus");
            string itemStatus = GetStr(body, "status");
            string note = SecurityHelper.CleanText(GetStr(body, "note"), 300);

            if (string.IsNullOrWhiteSpace(reportId))
                return Results.BadRequest(new { error = "reportId is required." });

            ItemReport? updated = _db.Write(db =>
            {
                ItemReport? rep = db.reports.FirstOrDefault(r => r.id == reportId);
                if (rep == null)
                    return null;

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
                        message = string.Format(
                            "Your {0} report '{1}' is now {2} (Review: {3}).{4}",
                            rep.type,
                            rep.title,
                            rep.status,
                            rep.moderationStatus,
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

            if (updated == null)
                return Results.NotFound(new { error = "Report not found or invalid status value." });

            return Results.Ok(new
            {
                message = "Report updated successfully.",
                report = updated
            });
        }

        public async Task<IResult> AdminMatchAction(HttpContext context)
        {
            IResult? forbidden = RequireAdmin(context);
            if (forbidden != null)
                return forbidden;

            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

            string matchId = GetStr(body, "matchId");
            string action = GetStr(body, "action");
            string adminNote = SecurityHelper.CleanText(GetStr(body, "adminNote"), 300);

            if (string.IsNullOrWhiteSpace(matchId) ||
                (action != "Confirmed" && action != "Dismissed" && action != "Returned" && action != "Suggested"))
            {
                return Results.BadRequest(new
                {
                    error = "Valid matchId and action (Confirmed, Dismissed, Returned) are required."
                });
            }

            MatchRecord? updated = _db.Write(db =>
            {
                MatchRecord? m = db.matches.FirstOrDefault(x => x.id == matchId);
                if (m == null)
                    return null;

                string now = DateTime.UtcNow.ToString("o");
                m.status = action;
                if (!string.IsNullOrWhiteSpace(adminNote))
                    m.adminNote = adminNote;
                m.updatedAt = now;

                ItemReport? lost = db.reports.FirstOrDefault(r => r.id == m.lostReportId);
                ItemReport? found = db.reports.FirstOrDefault(r => r.id == m.foundReportId);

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

            if (updated == null)
                return Results.NotFound(new { error = "Match record not found." });

            return Results.Ok(new
            {
                message = "Match updated to " + action + ".",
                match = updated
            });
        }

        public IResult AdminRescan(HttpContext context)
        {
            IResult? forbidden = RequireAdmin(context);
            if (forbidden != null)
                return forbidden;

            int newCount = _db.Write(db =>
            {
                int added = 0;
                List<ItemReport> activeLost = db.reports
                    .Where(r => r.type == "lost" && r.moderationStatus == "Approved" && r.status != "Returned")
                    .ToList();

                foreach (ItemReport l in activeLost)
                {
                    added += _db.RunMatchingForReportUnsafe(db, l).Count;
                }

                return added;
            });

            return Results.Ok(new
            {
                message = newCount > 0
                    ? string.Format("AI Rescan complete: discovered {0} new possible match(es)!", newCount)
                    : "AI Rescan complete: all active reports are up to date.",
                newMatches = newCount
            });
        }

        public async Task<IResult> AdminUpdateInquiry(HttpContext context)
        {
            IResult? forbidden = RequireAdmin(context);
            if (forbidden != null)
                return forbidden;

            var (ok, body) = await TryReadBodyAsync(context.Request);
            if (!ok)
                return Results.BadRequest(new { error = "Invalid JSON payload." });

            string id = GetStr(body, "id");
            string status = GetStr(body, "status");

            if (status != "Open" && status != "Scheduled" && status != "Resolved")
                return Results.BadRequest(new { error = "Invalid inquiry status." });

            OfficeInquiry? updated = _db.Write(db =>
            {
                OfficeInquiry? inq = db.inquiries.FirstOrDefault(i => i.id == id);
                if (inq == null)
                    return null;

                inq.status = status;
                return inq;
            });

            if (updated == null)
                return Results.NotFound(new { error = "Inquiry not found." });

            return Results.Ok(new
            {
                message = "Inquiry status updated.",
                inquiry = updated
            });
        }
    }
}
