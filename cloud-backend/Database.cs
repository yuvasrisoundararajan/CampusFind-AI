using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace CampusFind
{
    public class DatabaseStore
    {
        private readonly string _dbPath;
        private readonly object _lock = new object();
        private readonly JsonSerializerOptions _jsonOptions;
        private DatabaseState _state = new DatabaseState();

        public DatabaseStore(string dataDir)
        {
            Directory.CreateDirectory(dataDir);
            _dbPath = Path.Combine(dataDir, "campusfind.db.json");
            _jsonOptions = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };
            LoadOrSeed();
        }

        private void LoadOrSeed()
        {
            lock (_lock)
            {
                if (File.Exists(_dbPath))
                {
                    try
                    {
                        string raw = File.ReadAllText(_dbPath, Encoding.UTF8);
                        var loaded = JsonSerializer.Deserialize<DatabaseState>(raw, _jsonOptions);
                        if (loaded != null && loaded.users != null && loaded.users.Count > 0)
                        {
                            _state = loaded;
                            if (_state.reports == null) _state.reports = new List<ItemReport>();
                            if (_state.matches == null) _state.matches = new List<MatchRecord>();
                            if (_state.notifications == null) _state.notifications = new List<NotificationItem>();
                            if (_state.inquiries == null) _state.inquiries = new List<OfficeInquiry>();
                            return;
                        }
                    }
                    catch
                    {
                        // Re-seed if corrupted
                    }
                }

                _state = BuildSeedData();
                SaveUnsafe();
            }
        }

        private void SaveUnsafe()
        {
            string serialized = JsonSerializer.Serialize(_state, _jsonOptions);
            string tempPath = _dbPath + ".tmp";
            File.WriteAllText(tempPath, serialized, Encoding.UTF8);
            if (File.Exists(_dbPath))
            {
                File.Replace(tempPath, _dbPath, null);
            }
            else
            {
                File.Move(tempPath, _dbPath);
            }
        }

        private DatabaseState BuildSeedData()
        {
            var db = new DatabaseState();
            string now = DateTime.UtcNow.ToString("o");
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            string yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
            string twoDaysAgo = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd");
            string threeDaysAgo = DateTime.UtcNow.AddDays(-3).ToString("yyyy-MM-dd");

            db.users.AddRange(new[]
            {
                new User
                {
                    id = "usr_student_1",
                    name = "Aarav Sharma",
                    email = "aarav@campus.edu",
                    studentId = "CS2024-104",
                    department = "Computer Science",
                    phone = "+91 98765 43210",
                    role = "student",
                    passwordHash = SecurityHelper.HashPassword("Student@123"),
                    createdAt = DateTime.UtcNow.AddDays(-10).ToString("o")
                },
                new User
                {
                    id = "usr_student_2",
                    name = "Priya Patel",
                    email = "priya@campus.edu",
                    studentId = "EC2024-058",
                    department = "Electronics & Comm.",
                    phone = "+91 98111 22334",
                    role = "student",
                    passwordHash = SecurityHelper.HashPassword("Student@123"),
                    createdAt = DateTime.UtcNow.AddDays(-9).ToString("o")
                },
                new User
                {
                    id = "usr_student_3",
                    name = "Rohan Verma",
                    email = "rohan@campus.edu",
                    studentId = "ME2023-219",
                    department = "Mechanical Engg.",
                    phone = "+91 99220 55441",
                    role = "student",
                    passwordHash = SecurityHelper.HashPassword("Student@123"),
                    createdAt = DateTime.UtcNow.AddDays(-8).ToString("o")
                },
                new User
                {
                    id = "usr_admin_1",
                    name = "Dr. Meera Nair",
                    email = "admin@campus.edu",
                    studentId = "STAFF-01",
                    department = "Student Affairs & Lost/Found Office",
                    phone = "+91 98000 10001",
                    role = "admin",
                    passwordHash = SecurityHelper.HashPassword("Admin@123"),
                    createdAt = DateTime.UtcNow.AddDays(-30).ToString("o")
                }
            });

            db.reports.AddRange(new[]
            {
                new ItemReport
                {
                    id = "rep_lost_1",
                    type = "lost",
                    title = "Black Water Bottle",
                    category = "Accessories",
                    description = "I lost my black water bottle near the library. It has a matte finish and a small silver cap.",
                    location = "Near Central Library",
                    itemDate = yesterday,
                    imageUrl = "",
                    contactName = "Aarav Sharma",
                    contactEmail = "aarav@campus.edu",
                    contactPhone = "+91 98765 43210",
                    userId = "usr_student_1",
                    status = "Matched",
                    moderationStatus = "Approved",
                    moderationNote = "Verified by campus office",
                    createdAt = DateTime.UtcNow.AddHours(-26).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-20).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_found_1",
                    type = "found",
                    title = "Black Bottle",
                    category = "Accessories",
                    description = "Black bottle discovered outside the library steps. Matte insulated flask with silver lid.",
                    location = "Outside Central Library",
                    itemDate = yesterday,
                    imageUrl = "",
                    contactName = "Priya Patel",
                    contactEmail = "priya@campus.edu",
                    contactPhone = "+91 98111 22334",
                    userId = "usr_student_2",
                    status = "Matched",
                    moderationStatus = "Approved",
                    moderationNote = "Deposited at Reception Desk",
                    createdAt = DateTime.UtcNow.AddHours(-21).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-20).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_lost_2",
                    type = "lost",
                    title = "Apple AirPods Pro Case",
                    category = "Electronics",
                    description = "Lost white AirPods Pro charging case with a navy blue silicone cover in Lecture Hall 204.",
                    location = "Block B, Lecture Hall 204",
                    itemDate = twoDaysAgo,
                    imageUrl = "",
                    contactName = "Aarav Sharma",
                    contactEmail = "aarav@campus.edu",
                    contactPhone = "+91 98765 43210",
                    userId = "usr_student_1",
                    status = "Matched",
                    moderationStatus = "Approved",
                    moderationNote = "Approved",
                    createdAt = DateTime.UtcNow.AddHours(-44).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-38).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_found_2",
                    type = "found",
                    title = "White Earbuds Charging Case",
                    category = "Electronics",
                    description = "Found white wireless earbuds case inside a dark blue silicone sleeve near Room 204.",
                    location = "Block B, Second Floor Hallway",
                    itemDate = twoDaysAgo,
                    imageUrl = "",
                    contactName = "Rohan Verma",
                    contactEmail = "rohan@campus.edu",
                    contactPhone = "+91 99220 55441",
                    userId = "usr_student_3",
                    status = "Matched",
                    moderationStatus = "Approved",
                    moderationNote = "Held safely at Student Affairs Office",
                    createdAt = DateTime.UtcNow.AddHours(-39).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-38).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_lost_3",
                    type = "lost",
                    title = "Student ID Card - Priya Patel",
                    category = "ID Cards",
                    description = "Dropped my college smart ID card on a blue lanyard while buying lunch at the main canteen.",
                    location = "Main Cafeteria",
                    itemDate = threeDaysAgo,
                    imageUrl = "",
                    contactName = "Priya Patel",
                    contactEmail = "priya@campus.edu",
                    contactPhone = "+91 98111 22334",
                    userId = "usr_student_2",
                    status = "Returned",
                    moderationStatus = "Approved",
                    moderationNote = "Returned to student after ID verification",
                    createdAt = DateTime.UtcNow.AddDays(-3).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddDays(-2).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_found_3",
                    type = "found",
                    title = "College ID Card with Blue Lanyard",
                    category = "ID Cards",
                    description = "Found student smart ID badge belonging to Priya Patel near the cafeteria counter.",
                    location = "Main Canteen Counter",
                    itemDate = threeDaysAgo,
                    imageUrl = "",
                    contactName = "Campus Security Desk",
                    contactEmail = "admin@campus.edu",
                    contactPhone = "+91 98000 10001",
                    userId = "usr_admin_1",
                    status = "Returned",
                    moderationStatus = "Approved",
                    moderationNote = "Handed over to owner",
                    createdAt = DateTime.UtcNow.AddDays(-3).AddHours(2).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddDays(-2).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_lost_4",
                    type = "lost",
                    title = "Data Structures & Algorithms Textbook",
                    category = "Books",
                    description = "Left my thick blue Data Structures textbook by Cormen with yellow sticky notes in the Computer Lab.",
                    location = "CS Lab 3",
                    itemDate = today,
                    imageUrl = "",
                    contactName = "Rohan Verma",
                    contactEmail = "rohan@campus.edu",
                    contactPhone = "+91 99220 55441",
                    userId = "usr_student_3",
                    status = "Pending",
                    moderationStatus = "Approved",
                    moderationNote = "Approved",
                    createdAt = DateTime.UtcNow.AddHours(-6).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-6).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_found_4",
                    type = "found",
                    title = "Navy Blue Nike Backpack",
                    category = "Bags",
                    description = "Found an unattended navy blue Nike backpack near the basketball court benches containing two spiral notebooks.",
                    location = "Sports Complex Benches",
                    itemDate = today,
                    imageUrl = "",
                    contactName = "Priya Patel",
                    contactEmail = "priya@campus.edu",
                    contactPhone = "+91 98111 22334",
                    userId = "usr_student_2",
                    status = "Pending",
                    moderationStatus = "Approved",
                    moderationNote = "Submitted to Sports Office",
                    createdAt = DateTime.UtcNow.AddHours(-4).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-4).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_lost_5",
                    type = "lost",
                    title = "Casio fx-991EX Scientific Calculator",
                    category = "Electronics",
                    description = "Misplaced my black Casio fx-991EX scientific calculator after the Engineering Math quiz.",
                    location = "Exam Hall A",
                    itemDate = today,
                    imageUrl = "",
                    contactName = "Aarav Sharma",
                    contactEmail = "aarav@campus.edu",
                    contactPhone = "+91 98765 43210",
                    userId = "usr_student_1",
                    status = "Pending",
                    moderationStatus = "PendingReview",
                    moderationNote = "",
                    createdAt = DateTime.UtcNow.AddHours(-2).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-2).ToString("o")
                },
                new ItemReport
                {
                    id = "rep_found_5",
                    type = "found",
                    title = "Silver Hostel Keychain",
                    category = "Other",
                    description = "Picked up a bunch of 3 silver keys with a red leather tag outside Hostel Block C.",
                    location = "Hostel Block C Gate",
                    itemDate = yesterday,
                    imageUrl = "",
                    contactName = "Rohan Verma",
                    contactEmail = "rohan@campus.edu",
                    contactPhone = "+91 99220 55441",
                    userId = "usr_student_3",
                    status = "Pending",
                    moderationStatus = "Approved",
                    moderationNote = "Left with Hostel Warden",
                    createdAt = DateTime.UtcNow.AddHours(-12).ToString("o"),
                    updatedAt = DateTime.UtcNow.AddHours(-12).ToString("o")
                }
            });

            // Compute genuine AI matches across seed reports
            var provider = AiMatchingService.GetActiveProvider();
            var lostList = db.reports.Where(r => r.type == "lost").ToList();
            var foundList = db.reports.Where(r => r.type == "found").ToList();

            foreach (var lost in lostList)
            {
                foreach (var found in foundList)
                {
                    var res = provider.ComputeSimilarity(lost, found, db.reports);
                    if (res.SimilarityScore >= AiMatchingService.MatchThreshold)
                    {
                        bool isReturned = lost.status == "Returned" && found.status == "Returned";
                        string mStatus = isReturned ? "Returned" : "Confirmed";
                        var m = new MatchRecord
                        {
                            id = "match_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                            lostReportId = lost.id,
                            foundReportId = found.id,
                            similarityScore = res.SimilarityScore,
                            confidenceLabel = res.ConfidenceLabel,
                            matchedKeywords = res.MatchedKeywords,
                            breakdown = res.Breakdown,
                            engineMode = res.EngineMode,
                            status = mStatus,
                            adminNote = isReturned ? "Owner verified & collected" : "AI auto-detected high similarity pair",
                            createdAt = now,
                            updatedAt = now
                        };
                        db.matches.Add(m);

                        if (!isReturned)
                        {
                            db.notifications.Add(new NotificationItem
                            {
                                id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                                userId = lost.userId,
                                type = "match_found",
                                title = "Possible Match Found!",
                                message = string.Format("Your lost '{0}' matched ({1}% similarity) with found item '{2}' at {3}.",
                                    lost.title, res.SimilarityScore, found.title, found.location),
                                relatedReportId = lost.id,
                                relatedMatchId = m.id,
                                isRead = false,
                                createdAt = now
                            });
                            db.notifications.Add(new NotificationItem
                            {
                                id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                                userId = found.userId,
                                type = "match_found",
                                title = "Possible Match Found!",
                                message = string.Format("Found item '{0}' matched ({1}% similarity) with lost report '{2}' by {3}.",
                                    found.title, res.SimilarityScore, lost.title, lost.contactName),
                                relatedReportId = found.id,
                                relatedMatchId = m.id,
                                isRead = false,
                                createdAt = now
                            });
                        }
                    }
                }
            }

            db.inquiries.Add(new OfficeInquiry
            {
                id = "inq_seed_1",
                userId = "usr_student_1",
                name = "Aarav Sharma",
                email = "aarav@campus.edu",
                reportId = "rep_lost_1",
                subject = "Pickup inquiry for Black Water Bottle",
                message = "Can I collect my black water bottle today at 4:00 PM from Room 102?",
                preferredPickupTime = "Today, 4:00 PM",
                status = "Scheduled",
                createdAt = DateTime.UtcNow.AddHours(-5).ToString("o")
            });

            return db;
        }

        public T Read<T>(Func<DatabaseState, T> fn)
        {
            lock (_lock)
            {
                return fn(_state);
            }
        }

        public T Write<T>(Func<DatabaseState, T> fn)
        {
            lock (_lock)
            {
                T result = fn(_state);
                SaveUnsafe();
                return result;
            }
        }

        public bool IsDuplicateReportUnsafe(DatabaseState db, ItemReport candidate)
        {
            var provider = new PrototypeNlpMatchingProvider();
            DateTime now = DateTime.UtcNow;

            foreach (var existing in db.reports)
            {
                if (!string.Equals(existing.type, candidate.type, StringComparison.OrdinalIgnoreCase)) continue;
                if (existing.moderationStatus == "Rejected") continue;

                bool sameUser = (!string.IsNullOrWhiteSpace(candidate.userId) && existing.userId == candidate.userId) ||
                                (!string.IsNullOrWhiteSpace(candidate.contactEmail) &&
                                 string.Equals(existing.contactEmail, candidate.contactEmail, StringComparison.OrdinalIgnoreCase));

                if (!sameUser) continue;

                DateTime existingCreated;
                bool recent = DateTime.TryParse(existing.createdAt, out existingCreated) &&
                              (now - existingCreated.ToUniversalTime()).TotalHours <= 24;
                if (!recent) continue;

                // Exact normalized match
                if (string.Equals(existing.title.Trim(), candidate.title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.category, candidate.category, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.location.Trim(), candidate.location.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Very high NLP similarity duplicate check
                var sim = provider.ComputeSimilarity(existing, candidate, db.reports);
                if (sim.SimilarityScore >= 88)
                {
                    return true;
                }
            }
            return false;
        }

        public List<MatchRecord> RunMatchingForReportUnsafe(DatabaseState db, ItemReport newReport)
        {
            var createdMatches = new List<MatchRecord>();
            if (newReport.moderationStatus == "Rejected" || newReport.status == "Returned")
                return createdMatches;

            var provider = AiMatchingService.GetActiveProvider();
            string oppositeType = newReport.type == "lost" ? "found" : "lost";
            string now = DateTime.UtcNow.ToString("o");

            var candidates = db.reports.Where(r =>
                r.type == oppositeType &&
                r.moderationStatus != "Rejected" &&
                r.status != "Returned" &&
                r.id != newReport.id).ToList();

            foreach (var other in candidates)
            {
                var lost = newReport.type == "lost" ? newReport : other;
                var found = newReport.type == "found" ? newReport : other;

                bool alreadyExists = db.matches.Any(m => m.lostReportId == lost.id && m.foundReportId == found.id);
                if (alreadyExists) continue;

                var sim = provider.ComputeSimilarity(lost, found, db.reports);
                if (sim.SimilarityScore >= AiMatchingService.MatchThreshold)
                {
                    var match = new MatchRecord
                    {
                        id = "match_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                        lostReportId = lost.id,
                        foundReportId = found.id,
                        similarityScore = sim.SimilarityScore,
                        confidenceLabel = sim.ConfidenceLabel,
                        matchedKeywords = sim.MatchedKeywords,
                        breakdown = sim.Breakdown,
                        engineMode = sim.EngineMode,
                        status = "Suggested",
                        adminNote = "",
                        createdAt = now,
                        updatedAt = now
                    };
                    db.matches.Add(match);
                    createdMatches.Add(match);

                    if (lost.status == "Pending") lost.status = "Matched";
                    if (found.status == "Pending") found.status = "Matched";
                    lost.updatedAt = now;
                    found.updatedAt = now;

                    // Create "Possible Match Found!" notifications for both reporters
                    if (!string.IsNullOrWhiteSpace(lost.userId))
                    {
                        db.notifications.Add(new NotificationItem
                        {
                            id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                            userId = lost.userId,
                            type = "match_found",
                            title = "Possible Match Found!",
                            message = string.Format("Your lost '{0}' matched ({1}% similarity) with found item '{2}' at {3}.",
                                lost.title, sim.SimilarityScore, found.title, found.location),
                            relatedReportId = lost.id,
                            relatedMatchId = match.id,
                            isRead = false,
                            createdAt = now
                        });
                    }
                    if (!string.IsNullOrWhiteSpace(found.userId) && found.userId != lost.userId)
                    {
                        db.notifications.Add(new NotificationItem
                        {
                            id = "notif_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                            userId = found.userId,
                            type = "match_found",
                            title = "Possible Match Found!",
                            message = string.Format("Found item '{0}' matched ({1}% similarity) with lost report '{2}'.",
                                found.title, sim.SimilarityScore, lost.title),
                            relatedReportId = found.id,
                            relatedMatchId = match.id,
                            isRead = false,
                            createdAt = now
                        });
                    }
                }
            }

            return createdMatches;
        }
    }
}
