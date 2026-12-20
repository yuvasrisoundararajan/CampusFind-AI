using CampusFind;

var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

// Configure data and uploads
string dataDir = Path.Combine(
    app.Environment.ContentRootPath, "data");

string uploadsDir = Path.Combine(dataDir, "uploads");

Directory.CreateDirectory(dataDir);
Directory.CreateDirectory(uploadsDir);

SecurityHelper.InitializeSecret(dataDir);

var database = new DatabaseStore(dataDir);

var handlers = new ApiHandlers(database, uploadsDir);

// Serve frontend files
app.UseDefaultFiles();
app.UseStaticFiles();

// Serve uploaded images
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(
        uploadsDir),
    RequestPath = "/uploads"
});

// API routes
app.MapGet("/api/health", handlers.Health);
app.MapGet("/api/stats", handlers.GetStats);

app.MapPost("/api/auth/register", handlers.Register);
app.MapPost("/api/auth/login", handlers.Login);
app.MapGet("/api/auth/me", handlers.GetMe);

app.MapGet("/api/reports", handlers.GetReports);
app.MapPost("/api/reports", handlers.CreateReport);

app.MapPost("/api/ai/compare", handlers.AiCompare);
app.MapPost("/api/office/inquiries", handlers.CreateInquiry);

app.MapGet("/api/student/dashboard", handlers.StudentDashboard);
app.MapPost("/api/notifications/read", handlers.MarkNotificationsRead);

app.MapGet("/api/admin/overview", handlers.AdminOverview);
app.MapPost("/api/admin/reports/review", handlers.AdminReviewReport);
app.MapPost("/api/admin/matches/action", handlers.AdminMatchAction);
app.MapPost("/api/admin/ai/rescan", handlers.AdminRescan);
app.MapPost("/api/admin/inquiries/update", handlers.AdminUpdateInquiry);

app.Run();