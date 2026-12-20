# CampusFind AI – Smart Lost & Found

**Tagline:** *"Lost Something? Let's Find It!"*

CampusFind AI is a modern, responsive, AI-powered college lost-and-found web application designed to replace manual visits to the staff room or college office with digital reporting, persistent storage, role-based dashboards, and intelligent text-similarity matching.

---

## Key Features

- **Homepage & Live Campus Stats**: Project overview, instant statistics (Total Lost, Total Found, AI Matches, Returned Items), quick CTAs (*Report Lost Item* / *Report Found Item*), recent items showcase, and College Office contact banner.
- **Report Lost & Found Forms**: Validated forms supporting all required fields (`Electronics`, `ID Cards`, `Books`, `Bags`, `Accessories`, `Other`), optional image uploads (PNG/JPG/WEBP/GIF up to 5 MB stored on disk), quick campus location chips, duplicate submission protection, and instant AI match check upon submission.
- **AI Smart Matching System**:
  - Compares item names, descriptions, categories, locations, and date proximity.
  - Detects semantic matches (e.g., *"I lost my black water bottle near the library."* vs *"Black bottle discovered outside the library."*).
  - Generates similarity percentages, matched keyword explanations, and `"Possible Match Found!"` notifications.
  - **Clean Prototype vs. Production Separation**: `backend/AiMatchingEngine.cs` separates `PrototypeNlpMatchingProvider` (active local TF-IDF + Cosine + Bigram Dice + Synonym Expansion) from `ProductionAiEmbeddingProvider` (ready for OpenAI/Gemini dense embeddings via `CAMPUSFIND_AI_API_KEY`).
- **Student Dashboard**: View submitted lost/found reports, track statuses (`Pending`, `Matched`, `Returned`), inspect AI matches side-by-side, and manage notifications.
- **Admin Dashboard (RBAC Protected)**: Restricted to `admin` role (enforced by server-side HMAC-SHA256 tokens and `403 Forbidden` guards). Approve/reject reports, manage AI matches, mark items as returned, trigger AI re-scans, and handle Campus Office pickup inquiries.
- **Browse, Search & Filters**: Live keyword search, Lost/Found tabs, category chips, and status filtering.
- **Campus Office Collection Desk**: Room & schedule details plus online pickup inquiry form.

---

## Technology Stack

- **Frontend**: Responsive HTML5, CSS3 (Blue / White / Light-Grey theme), Vanilla JavaScript SPA
- **Backend**: C# / .NET Framework `HttpListener` REST API (`backend/Server.cs`, `Security.cs`, `AiMatchingEngine.cs`, `Database.cs`, `Models.cs`)
- **Database & Storage**: Persistent JSON file database (`data/campusfind.db.json`) + local image storage (`data/uploads/`)
- **Security**: PBKDF2 password hashing (`Rfc2898DeriveBytes`), HMAC-SHA256 signed session tokens, role-based access control (Student vs. Admin), server-side validation, and duplicate prevention.

---

## Running the Application

1. Double-click `start.bat` or run in PowerShell:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\start.ps1
   ```
2. Open **http://localhost:8080** in your browser.

### Demo Accounts

| Role | Email | Password |
| :--- | :--- | :--- |
| **Student** | `aarav@campus.edu` | `Student@123` |
| **Student** | `priya@campus.edu` | `Student@123` |
| **Admin (College Staff)** | `admin@campus.edu` | `Admin@123` |

*(You can also register a new student account directly via the **Student Register** tab.)*

---

## Switching to Production AI Embeddings (Optional)

Set the following environment variables before starting `start.ps1` to route matching through a production embedding endpoint:
```powershell
$env:CAMPUSFIND_AI_API_KEY = "your-api-key"
$env:CAMPUSFIND_AI_ENDPOINT = "https://api.openai.com/v1/embeddings"
$env:CAMPUSFIND_AI_MODEL = "text-embedding-3-small"
```
If unset or unreachable, `AiMatchingService` automatically runs the local `PrototypeNlpMatchingProvider`.
