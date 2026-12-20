using System;
using System.Collections.Generic;

namespace CampusFind
{
    public class User
    {
        public string id { get; set; }
        public string name { get; set; }
        public string email { get; set; }
        public string studentId { get; set; }
        public string department { get; set; }
        public string phone { get; set; }
        public string role { get; set; } // "student" or "admin"
        public string passwordHash { get; set; }
        public string createdAt { get; set; }
    }

    public class ItemReport
    {
        public string id { get; set; }
        public string type { get; set; } // "lost" or "found"
        public string title { get; set; }
        public string category { get; set; } // Electronics, ID Cards, Books, Bags, Accessories, Other
        public string description { get; set; }
        public string location { get; set; }
        public string itemDate { get; set; } // YYYY-MM-DD
        public string imageUrl { get; set; } // optional /uploads/... or data URL
        public string contactName { get; set; }
        public string contactEmail { get; set; }
        public string contactPhone { get; set; }
        public string userId { get; set; }
        public string status { get; set; } // Pending, Matched, Returned
        public string moderationStatus { get; set; } // PendingReview, Approved, Rejected
        public string moderationNote { get; set; }
        public string createdAt { get; set; }
        public string updatedAt { get; set; }
    }

    public class ScoreBreakdown
    {
        public int nameScore { get; set; }
        public int descriptionScore { get; set; }
        public int categoryScore { get; set; }
        public int locationScore { get; set; }
        public int dateBonus { get; set; }
    }

    public class MatchRecord
    {
        public string id { get; set; }
        public string lostReportId { get; set; }
        public string foundReportId { get; set; }
        public int similarityScore { get; set; } // 0 - 100
        public string confidenceLabel { get; set; } // High Match, Strong Match, Possible Match
        public List<string> matchedKeywords { get; set; }
        public ScoreBreakdown breakdown { get; set; }
        public string engineMode { get; set; }
        public string status { get; set; } // Suggested, Confirmed, Dismissed, Returned
        public string adminNote { get; set; }
        public string createdAt { get; set; }
        public string updatedAt { get; set; }
    }

    public class NotificationItem
    {
        public string id { get; set; }
        public string userId { get; set; }
        public string type { get; set; } // match_found, status_update, moderation, office_reply
        public string title { get; set; }
        public string message { get; set; }
        public string relatedReportId { get; set; }
        public string relatedMatchId { get; set; }
        public bool isRead { get; set; }
        public string createdAt { get; set; }
    }

    public class OfficeInquiry
    {
        public string id { get; set; }
        public string userId { get; set; }
        public string name { get; set; }
        public string email { get; set; }
        public string reportId { get; set; }
        public string subject { get; set; }
        public string message { get; set; }
        public string preferredPickupTime { get; set; }
        public string status { get; set; } // Open, Scheduled, Resolved
        public string createdAt { get; set; }
    }

    public class DatabaseState
    {
        public List<User> users { get; set; }
        public List<ItemReport> reports { get; set; }
        public List<MatchRecord> matches { get; set; }
        public List<NotificationItem> notifications { get; set; }
        public List<OfficeInquiry> inquiries { get; set; }

        public DatabaseState()
        {
            users = new List<User>();
            reports = new List<ItemReport>();
            matches = new List<MatchRecord>();
            notifications = new List<NotificationItem>();
            inquiries = new List<OfficeInquiry>();
        }
    }
}
