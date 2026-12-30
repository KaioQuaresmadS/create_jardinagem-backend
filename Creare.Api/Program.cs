using Creare.Api.Data;
using Creare.Api.Authentication;
using Creare.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
var databaseProvider = builder.Configuration["Database:Provider"] ?? "PostgreSQL";
var databaseConnection = builder.Configuration.GetConnectionString("Creare");
builder.Services.AddDbContext<CreareDbContext>(options =>
{
    if (databaseProvider.Equals("SQLite", StringComparison.OrdinalIgnoreCase))
        options.UseSqlite(databaseConnection ?? "Data Source=Data/creare-dev.db");
    else
        options.UseNpgsql(databaseConnection);
});
builder.Services.AddScoped<BookingService>();
builder.Services.AddAuthentication("GoogleIdToken")
    .AddScheme<AuthenticationSchemeOptions, GoogleIdTokenHandler>("GoogleIdToken", _ => { });
builder.Services.AddAuthentication().AddCookie("AdminCookie", options =>
{
    options.Cookie.Name = "CreareAdmin";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.Path = "/";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization(options => options.AddPolicy("AdminOnly", policy =>
    policy.AddAuthenticationSchemes("AdminCookie").RequireAuthenticatedUser().RequireRole("Admin")));
builder.Services.AddRateLimiter(options => options.AddPolicy("AdminLogin", context =>
    RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        })));
var frontendOrigin = builder.Configuration["Frontend:Origin"] ?? "http://localhost:4200";
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.WithOrigins(frontendOrigin)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

var app = builder.Build();

// Cria o esquema inicial até adicionarmos as migrações versionadas.
using (var scope = app.Services.CreateScope())
{
    var database = scope.ServiceProvider.GetRequiredService<CreareDbContext>();
    Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "Data"));
    await database.Database.EnsureCreatedAsync();
    if (database.Database.IsNpgsql())
    {
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN IF NOT EXISTS \"GoogleSubject\" character varying(255) NOT NULL DEFAULT ''");
        await database.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Appointments_GoogleSubject\" ON \"Appointments\" (\"GoogleSubject\")");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN IF NOT EXISTS \"Price\" numeric(18,2) NULL");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN IF NOT EXISTS \"PaidAtUtc\" timestamp with time zone NULL");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN IF NOT EXISTS \"PaymentMethod\" character varying(30) NOT NULL DEFAULT 'Pagar na hora'");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN IF NOT EXISTS \"ResponseDeadline\" date NULL");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN IF NOT EXISTS \"ResponseMessage\" character varying(2000) NULL");
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN IF NOT EXISTS \"RespondedAtUtc\" timestamp with time zone NULL");
        await database.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"Expenses\" (\"Id\" uuid PRIMARY KEY, \"Date\" date NOT NULL, \"Category\" character varying(40) NOT NULL, \"Description\" character varying(240) NOT NULL, \"Amount\" numeric(18,2) NOT NULL, \"CreatedAtUtc\" timestamp with time zone NOT NULL)");
        await database.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Expenses_Date\" ON \"Expenses\" (\"Date\")");
        await database.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"PortfolioItems\" (\"Id\" uuid PRIMARY KEY, \"Title\" character varying(100) NOT NULL, \"Category\" character varying(80) NOT NULL, \"Description\" character varying(1500) NOT NULL, \"PhotoFileName\" character varying(100) NOT NULL, \"DisplayOrder\" integer NOT NULL, \"CreatedAtUtc\" timestamp with time zone NOT NULL)");
        await database.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_PortfolioItems_DisplayOrder\" ON \"PortfolioItems\" (\"DisplayOrder\")");
    }
    else if (database.Database.IsSqlite())
    {
        var connection = database.Database.GetDbConnection();
        await database.Database.OpenConnectionAsync();
        try
        {
            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info(\"QuoteRequests\")";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) existingColumns.Add(reader.GetString(1));
            }

            if (!existingColumns.Contains("ResponseDeadline"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN \"ResponseDeadline\" TEXT NULL");
            if (!existingColumns.Contains("ResponseMessage"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN \"ResponseMessage\" TEXT NULL");
            if (!existingColumns.Contains("RespondedAtUtc"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"QuoteRequests\" ADD COLUMN \"RespondedAtUtc\" TEXT NULL");

            var appointmentColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info(\"Appointments\")";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) appointmentColumns.Add(reader.GetString(1));
            }
            if (!appointmentColumns.Contains("Price"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN \"Price\" TEXT NULL");
            if (!appointmentColumns.Contains("PaidAtUtc"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN \"PaidAtUtc\" TEXT NULL");
            if (!appointmentColumns.Contains("PaymentMethod"))
                await database.Database.ExecuteSqlRawAsync("ALTER TABLE \"Appointments\" ADD COLUMN \"PaymentMethod\" TEXT NOT NULL DEFAULT 'Pagar na hora'");

            await database.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"Expenses\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"Date\" TEXT NOT NULL, \"Category\" TEXT NOT NULL, \"Description\" TEXT NOT NULL, \"Amount\" TEXT NOT NULL, \"CreatedAtUtc\" TEXT NOT NULL)");
            await database.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Expenses_Date\" ON \"Expenses\" (\"Date\")");
            await database.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"PortfolioItems\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"Title\" TEXT NOT NULL, \"Category\" TEXT NOT NULL, \"Description\" TEXT NOT NULL, \"PhotoFileName\" TEXT NOT NULL, \"DisplayOrder\" INTEGER NOT NULL, \"CreatedAtUtc\" TEXT NOT NULL)");
            await database.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_PortfolioItems_DisplayOrder\" ON \"PortfolioItems\" (\"DisplayOrder\")");
        }
        finally { await database.Database.CloseConnectionAsync(); }
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("Frontend");
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/admin"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store, private";
            context.Response.Headers.Vary = "Cookie";
            return Task.CompletedTask;
        });
    }
    await next();
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
