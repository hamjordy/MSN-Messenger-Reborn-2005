using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<AccountStore>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("auth", limiter =>
    {
        limiter.PermitLimit = 8;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
    });
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseRateLimiter();
app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Ok(new
{
    name = "MSN Messenger Reborn 2005",
    status = "account-api-preview",
    message = "Account registration and sign-in endpoints are available. Realtime chat is not enabled yet."
}));

app.MapPost("/api/auth/register", async (RegisterRequest request, AccountStore store, PasswordHasher<string> hasher) =>
{
    var email = NormalizeEmail(request.Email);
    var displayName = (request.DisplayName ?? string.Empty).Trim();
    if (!IsValidEmail(email))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Enter a valid email address."] });
    if (displayName.Length is < 2 or > 32)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Display name must contain 2 to 32 characters."] });
    if (request.Password is null || request.Password.Length is < 12 or > 128)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Password must contain 12 to 128 characters."] });

    var userId = Guid.NewGuid().ToString("N");
    var passwordHash = hasher.HashPassword(userId, request.Password);
    var created = await store.CreateUserAsync(userId, email, displayName, passwordHash);
    if (!created)
        return Results.Conflict(new { error = "An account with this email address already exists." });

    var session = await store.CreateSessionAsync(userId);
    return Results.Created("/api/auth/me", new AuthResponse(session.Token, userId, email, displayName, session.ExpiresAt));
}).RequireRateLimiting("auth");

app.MapPost("/api/auth/login", async (LoginRequest request, AccountStore store, PasswordHasher<string> hasher) =>
{
    var email = NormalizeEmail(request.Email);
    if (!IsValidEmail(email) || string.IsNullOrEmpty(request.Password))
        return Results.Unauthorized();

    var account = await store.FindUserAsync(email);
    if (account is null || hasher.VerifyHashedPassword(account.UserId, account.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        return Results.Unauthorized();

    var session = await store.CreateSessionAsync(account.UserId);
    return Results.Ok(new AuthResponse(session.Token, account.UserId, account.Email, account.DisplayName, session.ExpiresAt));
}).RequireRateLimiting("auth");

app.MapGet("/api/auth/me", async (HttpContext context, AccountStore store) =>
{
    var token = ReadBearerToken(context);
    if (token is null) return Results.Unauthorized();
    var account = await store.FindBySessionAsync(token);
    return account is null
        ? Results.Unauthorized()
        : Results.Ok(new AccountResponse(account.UserId, account.Email, account.DisplayName));
});

app.MapPost("/api/auth/logout", async (HttpContext context, AccountStore store) =>
{
    var token = ReadBearerToken(context);
    if (token is null) return Results.Unauthorized();
    await store.RevokeSessionAsync(token);
    return Results.NoContent();
});

app.Run();

static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToUpperInvariant();
static bool IsValidEmail(string email) => email.Length is >= 6 and <= 254
    && System.Net.Mail.MailAddress.TryCreate(email, out var address)
    && string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
static string? ReadBearerToken(HttpContext context)
{
    var header = context.Request.Headers.Authorization.ToString();
    return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
}

public sealed record RegisterRequest(string? Email, string? DisplayName, string? Password);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record AuthResponse(string AccessToken, string UserId, string Email, string DisplayName, DateTimeOffset ExpiresAt);
public sealed record AccountResponse(string UserId, string Email, string DisplayName);
public sealed record AccountRecord(string UserId, string Email, string DisplayName, string PasswordHash);
public sealed record SessionRecord(string Token, DateTimeOffset ExpiresAt);

public sealed class AccountStore
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _initialization = new(1, 1);
    private bool _initialized;

    public AccountStore(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configuredPath = configuration["MESSENGER_DB_PATH"] ?? Environment.GetEnvironmentVariable("MESSENGER_DB_PATH");
        var databasePath = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(environment.ContentRootPath, "data", "messenger.db")
            : Path.GetFullPath(configuredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        await _initialization.WaitAsync();
        try
        {
            if (!_initialized)
            {
                await using var setup = new SqliteConnection(_connectionString);
                await setup.OpenAsync();
                await using var command = setup.CreateCommand();
                command.CommandText = """
                    PRAGMA journal_mode = WAL;
                    CREATE TABLE IF NOT EXISTS Users (
                        UserId TEXT PRIMARY KEY,
                        Email TEXT NOT NULL COLLATE NOCASE UNIQUE,
                        DisplayName TEXT NOT NULL,
                        PasswordHash TEXT NOT NULL,
                        CreatedAt TEXT NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS Sessions (
                        TokenHash TEXT PRIMARY KEY,
                        UserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        ExpiresAt TEXT NOT NULL,
                        CreatedAt TEXT NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_Sessions_UserId ON Sessions(UserId);
                    """;
                await command.ExecuteNonQueryAsync();
                _initialized = true;
            }
        }
        finally { _initialization.Release(); }

        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task<bool> CreateUserAsync(string id, string email, string displayName, string passwordHash)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO Users(UserId, Email, DisplayName, PasswordHash, CreatedAt) VALUES ($id, $email, $name, $hash, $created)";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$email", email);
        cmd.Parameters.AddWithValue("$name", displayName);
        cmd.Parameters.AddWithValue("$hash", passwordHash);
        cmd.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        try { await cmd.ExecuteNonQueryAsync(); return true; }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { return false; }
    }

    public async Task<AccountRecord?> FindUserAsync(string email)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT UserId, Email, DisplayName, PasswordHash FROM Users WHERE Email = $email";
        cmd.Parameters.AddWithValue("$email", email);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync()
            ? new AccountRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    public async Task<SessionRecord> CreateSessionAsync(string userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var expires = DateTimeOffset.UtcNow.AddHours(24);
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO Sessions(TokenHash, UserId, ExpiresAt, CreatedAt) VALUES ($hash, $id, $expires, $created)";
        cmd.Parameters.AddWithValue("$hash", tokenHash);
        cmd.Parameters.AddWithValue("$id", userId);
        cmd.Parameters.AddWithValue("$expires", expires.ToString("O"));
        cmd.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
        return new SessionRecord(token, expires);
    }

    public async Task<AccountResponse?> FindBySessionAsync(string token)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT U.UserId, U.Email, U.DisplayName
            FROM Sessions S JOIN Users U ON U.UserId = S.UserId
            WHERE S.TokenHash = $hash AND S.ExpiresAt > $now
            """;
        cmd.Parameters.AddWithValue("$hash", hash);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync()
            ? new AccountResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2))
            : null;
    }

    public async Task RevokeSessionAsync(string token)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM Sessions WHERE TokenHash = $hash";
        cmd.Parameters.AddWithValue("$hash", hash);
        await cmd.ExecuteNonQueryAsync();
    }
}
