using SkiaSharp;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<AccountStore>();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddSignalR();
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
app.MapHub<PresenceHub>("/hubs/presence");
app.MapHub<ChatHub>("/hubs/chat");
app.MapHub<GroupHub>("/hubs/groups");
app.MapGet("/", () => Results.Ok(new
{
    name = "MSN Messenger Reborn 2005",
    status = "account-api-preview",
    message = "Account, contacts, presence, and realtime private chat endpoints are available."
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

app.MapGet("/api/profile", async (HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    return Results.Ok(await store.GetProfileAsync(user.UserId));
});
app.MapPut("/api/profile", async (HttpContext context, UpdateProfileRequest request, AccountStore store, IHubContext<PresenceHub> hub) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var displayName = (request.DisplayName ?? string.Empty).Trim();
    var personalMessage = (request.PersonalMessage ?? string.Empty).Trim();
    if (displayName.Length is < 2 or > 32)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Weergavenaam moet 2 tot 32 tekens bevatten."] });
    if (personalMessage.Length > 120)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["personalMessage"] = ["Persoonlijk bericht mag maximaal 120 tekens bevatten."] });
    var updated = await store.UpdateProfileAsync(user.UserId, displayName, personalMessage);
    if (updated is null) return Results.NotFound();
    var contacts = await store.GetContactsAsync(user.UserId);
    foreach (var contact in contacts)
        await hub.Clients.Group($"user:{contact.UserId}").SendAsync("ProfileChanged", updated.UserId, updated.DisplayName, updated.PersonalMessage);
    return Results.Ok(updated);
});

app.MapPut("/api/profile/avatar", async (HttpContext context, IFormFile file, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (file.Length is <= 0 or > 256 * 1024)
        return Results.BadRequest(new { error = "Avatar moet tussen 1 byte en 256 KB zijn." });

    var declaredType = file.ContentType.ToLowerInvariant();
    if (declaredType is not ("image/png" or "image/jpeg"))
        return Results.BadRequest(new { error = "Gebruik een PNG- of JPEG-afbeelding." });

    await using var input = new MemoryStream();
    await file.CopyToAsync(input, context.RequestAborted);
    var sourceBytes = input.ToArray();

    // Decode the actual image, enforce pixel limits before allocating the bitmap,
    // then re-encode a clean raster image. Never persist the untrusted upload bytes.
    using var encodedStream = new SKMemoryStream(sourceBytes);
    using var codec = SKCodec.Create(encodedStream);
    if (codec is null || codec.Info.Width is <= 0 or > 2048 || codec.Info.Height is <= 0 or > 2048
        || (long)codec.Info.Width * codec.Info.Height > 1_000_000)
        return Results.BadRequest(new { error = "Afbeelding is ongeldig of heeft te grote afmetingen." });

    var sourceFormat = codec.EncodedFormat;
    if ((declaredType == "image/png" && sourceFormat != SKEncodedImageFormat.Png)
        || (declaredType == "image/jpeg" && sourceFormat != SKEncodedImageFormat.Jpeg))
        return Results.BadRequest(new { error = "Bestandsinhoud komt niet overeen met het afbeeldingstype." });

    using var bitmap = new SKBitmap(codec.Info);
    var decodeResult = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
    if (decodeResult != SKCodecResult.Success && decodeResult != SKCodecResult.IncompleteInput)
        return Results.BadRequest(new { error = "Afbeelding kon niet veilig worden gedecodeerd." });
    if (decodeResult == SKCodecResult.IncompleteInput)
        return Results.BadRequest(new { error = "Afbeeldingsbestand is onvolledig." });

    using var image = SKImage.FromBitmap(bitmap);
    using var normalized = image.Encode(sourceFormat, 90);
    if (normalized is null || normalized.Size is <= 0 or > 256 * 1024)
        return Results.BadRequest(new { error = "Genormaliseerde avatar is te groot." });

    var safeBytes = normalized.ToArray();
    var safeContentType = sourceFormat == SKEncodedImageFormat.Png ? "image/png" : "image/jpeg";
    await store.SaveAvatarAsync(user.UserId, safeBytes, safeContentType);
    return Results.Ok(new { updated = true, length = safeBytes.Length, width = bitmap.Width, height = bitmap.Height });
}).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(300 * 1024), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 300 * 1024 });

app.MapGet("/api/profile/avatar", async (HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var avatar = await store.GetAvatarAsync(user.UserId);
    return avatar is null ? Results.NoContent() : Results.File(avatar.Value.Bytes, avatar.Value.ContentType);
});

app.MapGet("/api/contacts/{contactId}/avatar", async (string contactId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(contactId, "N", out _) || !await store.AreContactsAsync(user.UserId, contactId)) return Results.NotFound();
    var avatar = await store.GetAvatarAsync(contactId);
    return avatar is null ? Results.NoContent() : Results.File(avatar.Value.Bytes, avatar.Value.ContentType);
});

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


app.MapGet("/api/conversations/{contactId}/messages", async (string contactId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(contactId, "N", out _)) return Results.BadRequest();
    if (!await store.AreContactsAsync(user.UserId, contactId)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (await store.IsE2eeRequiredAsync(user.UserId, contactId))
        return Results.Conflict(new { code = "E2EE_REQUIRED", error = "Dit gesprek vereist end-to-end-versleuteling. De oude onversleutelde berichtgeschiedenis wordt niet aangeboden." });
    return Results.Ok(await store.GetMessagesAsync(user.UserId, contactId, 100));
});

app.MapGet("/api/conversations/{contactId}/e2ee", async (string contactId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(contactId, "N", out _) || !await store.AreContactsAsync(user.UserId, contactId))
        return Results.NotFound();
    return Results.Ok(await store.GetE2eeStatusAsync(user.UserId, contactId));
});

app.MapPost("/api/conversations/{contactId}/e2ee/require", async (string contactId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(contactId, "N", out _) || !await store.AreContactsAsync(user.UserId, contactId))
        return Results.NotFound();
    await store.SetE2eeIntentAsync(user.UserId, contactId);
    return Results.Ok(await store.GetE2eeStatusAsync(user.UserId, contactId));
});


app.MapPost("/api/groups", async (HttpContext context, CreateGroupRequest request, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var name = (request.Name ?? string.Empty).Trim();
    if (name.Length is < 2 or > 48) return Results.BadRequest(new { error = "Groepsnaam moet 2 tot 48 tekens bevatten." });
    var group = await store.CreateGroupAsync(user.UserId, name, request.MemberUserIds ?? []);
    return group is null ? Results.BadRequest(new { error = "Alle leden moeten geaccepteerde contacten zijn." }) : Results.Created("/api/groups/" + group.GroupId, group);
});
app.MapGet("/api/groups", async (HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    return user is null ? Results.Unauthorized() : Results.Ok(await store.GetGroupsAsync(user.UserId));
});
app.MapGet("/api/groups/{groupId}/messages", async (string groupId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(groupId, "N", out _) || !await store.IsGroupMemberAsync(groupId, user.UserId)) return Results.NotFound();
    return Results.Ok(await store.GetGroupMessagesAsync(groupId, 100));
});


// Attachment metadata is stored separately from message text; bytes stay outside wwwroot.
app.MapPost("/api/files/private/{recipientId}", async (string recipientId, HttpContext context, IFormFile file, AccountStore store, IWebHostEnvironment env) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(recipientId, "N", out _) || !await store.AreContactsAsync(user.UserId, recipientId))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (await store.IsE2eeRequiredAsync(user.UserId, recipientId))
        return Results.Conflict(new { code = "E2EE_REQUIRED", error = "Onversleutelde bijlagen zijn geblokkeerd voor dit gesprek." });
    if (file.Length is <= 0 or > 10 * 1024 * 1024) return Results.BadRequest(new { error = "Bestand moet tussen 1 byte en 10 MB zijn." });
    var originalName = SafeAttachmentName(file.FileName);
    if (originalName is null) return Results.BadRequest(new { error = "Ongeldige bestandsnaam." });
    var fileId = Guid.NewGuid().ToString("N");
    var root = Path.Combine(env.ContentRootPath, "private-uploads");
    Directory.CreateDirectory(root);
    var storedPath = Path.Combine(root, fileId + ".bin");
    try
    {
        await using (var output = new FileStream(storedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await file.CopyToAsync(output, context.RequestAborted);
        var metadata = await store.SaveAttachmentAsync(fileId, "private", user.UserId, recipientId, null, originalName, "application/octet-stream", file.Length, storedPath);
        return Results.Created("/api/files/" + fileId, metadata);
    }
    catch
    {
        if (System.IO.File.Exists(storedPath)) System.IO.File.Delete(storedPath);
        throw;
    }
}).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(11 * 1024 * 1024), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 11 * 1024 * 1024 });

app.MapPost("/api/files/group/{groupId}", async (string groupId, HttpContext context, IFormFile file, AccountStore store, IWebHostEnvironment env) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(groupId, "N", out _) || !await store.IsGroupMemberAsync(groupId, user.UserId)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (file.Length is <= 0 or > 10 * 1024 * 1024) return Results.BadRequest(new { error = "Bestand moet tussen 1 byte en 10 MB zijn." });
    var originalName = SafeAttachmentName(file.FileName);
    if (originalName is null) return Results.BadRequest(new { error = "Ongeldige bestandsnaam." });
    var fileId = Guid.NewGuid().ToString("N");
    var root = Path.Combine(env.ContentRootPath, "private-uploads");
    Directory.CreateDirectory(root);
    var storedPath = Path.Combine(root, fileId + ".bin");
    try
    {
        await using (var output = new FileStream(storedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await file.CopyToAsync(output, context.RequestAborted);
        var metadata = await store.SaveAttachmentAsync(fileId, "group", user.UserId, null, groupId, originalName, "application/octet-stream", file.Length, storedPath);
        return Results.Created("/api/files/" + fileId, metadata);
    }
    catch
    {
        if (System.IO.File.Exists(storedPath)) System.IO.File.Delete(storedPath);
        throw;
    }
}).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(11 * 1024 * 1024), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 11 * 1024 * 1024 });

app.MapGet("/api/conversations/{contactId}/attachments", async (string contactId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(contactId, "N", out _) || !await store.AreContactsAsync(user.UserId, contactId))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (await store.IsE2eeRequiredAsync(user.UserId, contactId))
        return Results.Conflict(new { code = "E2EE_REQUIRED", error = "Onversleutelde bijlagenhistorie is geblokkeerd voor dit gesprek." });
    return Results.Ok(await store.GetPrivateAttachmentsAsync(user.UserId, contactId, 100));
});
app.MapGet("/api/groups/{groupId}/attachments", async (string groupId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(groupId, "N", out _) || !await store.IsGroupMemberAsync(groupId, user.UserId))
        return Results.NotFound();
    return Results.Ok(await store.GetGroupAttachmentsAsync(groupId, 100));
});

app.MapGet("/api/files/{fileId}", async (string fileId, HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var attachment = await store.GetAttachmentAsync(fileId);
    if (attachment is null) return Results.NotFound();
    if (attachment.Scope == "private" && attachment.RecipientUserId is not null
        && await store.IsE2eeRequiredAsync(attachment.SenderUserId, attachment.RecipientUserId))
        return Results.Conflict(new { code = "E2EE_REQUIRED", error = "Onversleutelde bijlagen zijn geblokkeerd voor dit gesprek." });
    var allowed = attachment.Scope == "private"
        ? attachment.SenderUserId == user.UserId || attachment.RecipientUserId == user.UserId
        : attachment.GroupId is not null && await store.IsGroupMemberAsync(attachment.GroupId, user.UserId);
    if (!allowed) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!System.IO.File.Exists(attachment.StoredPath)) return Results.NotFound();
    return Results.File(attachment.StoredPath, "application/octet-stream", attachment.FileName, enableRangeProcessing: true);
});

app.MapGet("/api/contacts", async (HttpContext context, AccountStore store, PresenceTracker presence) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var contacts = await store.GetContactsAsync(user.UserId);
    return Results.Ok(contacts.Select(contact => contact with { Status = presence.IsOnline(contact.UserId) ? "online" : "offline" }));
});

app.MapGet("/api/contact-requests", async (HttpContext context, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    return Results.Ok(await store.GetIncomingRequestsAsync(user.UserId));
});

app.MapPost("/api/contact-requests", async (HttpContext context, CreateContactRequest request, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    var email = NormalizeEmail(request.Email);
    if (!IsValidEmail(email) || string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Vul een geldig e-mailadres van iemand anders in."] });
    var result = await store.CreateContactRequestAsync(user.UserId, email);
    return result switch
    {
        ContactRequestResult.Created => Results.Accepted("/api/contact-requests", new { status = "pending" }),
        ContactRequestResult.NotFound => Results.NotFound(new { error = "Geen account gevonden met dit e-mailadres." }),
        ContactRequestResult.AlreadyConnected => Results.Conflict(new { error = "Jullie zijn al contacten." }),
        ContactRequestResult.AlreadyPending => Results.Conflict(new { error = "Er staat al een contactverzoek open." }),
        _ => Results.BadRequest()
    };
});

app.MapPost("/api/contact-requests/{requestId}/respond", async (string requestId, HttpContext context, RespondContactRequest request, AccountStore store) =>
{
    var user = await GetCurrentAccountAsync(context, store);
    if (user is null) return Results.Unauthorized();
    if (!Guid.TryParseExact(requestId, "N", out _)) return Results.NotFound();
    var accepted = await store.RespondToRequestAsync(user.UserId, requestId, request.Accept);
    return accepted ? Results.Ok(new { status = request.Accept ? "accepted" : "declined" }) : Results.NotFound();
});

app.Run();

static async Task<AccountResponse?> GetCurrentAccountAsync(HttpContext context, AccountStore store)
{
    var token = ReadBearerToken(context);
    return token is null ? null : await store.FindBySessionAsync(token);
}

static string? SafeAttachmentName(string? name)
{
    if (string.IsNullOrWhiteSpace(name)) return null;
    var safe = Path.GetFileName(name.Replace('\\', '/')).Trim();
    if (safe.Length is < 1 or > 180 || safe.Any(char.IsControl) || safe is "." or "..") return null;
    return safe;
}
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
public sealed record ProfileResponse(string UserId, string Email, string DisplayName, string PersonalMessage);
public sealed record UpdateProfileRequest(string? DisplayName, string? PersonalMessage);
public sealed record AccountRecord(string UserId, string Email, string DisplayName, string PasswordHash);
public sealed record SessionRecord(string Token, DateTimeOffset ExpiresAt);
public sealed record CreateContactRequest(string? Email);
public sealed record RespondContactRequest(bool Accept);
public sealed record ContactResponse(string UserId, string Email, string DisplayName, string Status, string PersonalMessage);
public sealed record SendMessageRequest(string RecipientUserId, string Body);
public sealed record CreateGroupRequest(string? Name, List<string>? MemberUserIds);
public sealed record GroupResponse(string GroupId, string Name, string OwnerUserId, int MemberCount, DateTimeOffset CreatedAt);
public sealed record GroupMessageResponse(string MessageId, string GroupId, string SenderUserId, string Body, DateTimeOffset CreatedAt);
public sealed record AttachmentResponse(string FileId, string Scope, string SenderUserId, string? RecipientUserId, string? GroupId, string FileName, long Length, DateTimeOffset CreatedAt);
public sealed record StoredAttachment(string FileId, string Scope, string SenderUserId, string? RecipientUserId, string? GroupId, string FileName, string ContentType, long Length, string StoredPath);
public sealed record MessageResponse(string MessageId, string SenderUserId, string RecipientUserId, string Body, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);
public sealed record IncomingContactRequest(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);
public enum ContactRequestResult { Created, NotFound, AlreadyConnected, AlreadyPending }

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
                    CREATE TABLE IF NOT EXISTS Profiles (
                        UserId TEXT PRIMARY KEY REFERENCES Users(UserId) ON DELETE CASCADE,
                        PersonalMessage TEXT NOT NULL DEFAULT '',
                        UpdatedAt TEXT NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS UserAvatars (UserId TEXT PRIMARY KEY REFERENCES Users(UserId) ON DELETE CASCADE, ImageBytes BLOB NOT NULL, ContentType TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
                    CREATE INDEX IF NOT EXISTS IX_Sessions_UserId ON Sessions(UserId);
                    CREATE TABLE IF NOT EXISTS Contacts (
                        UserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        ContactUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        CreatedAt TEXT NOT NULL,
                        PRIMARY KEY(UserId, ContactUserId),
                        CHECK(UserId <> ContactUserId)
                    );
                    CREATE TABLE IF NOT EXISTS ContactRequests (
                        RequestId TEXT PRIMARY KEY,
                        SenderUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        ReceiverUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        CreatedAt TEXT NOT NULL,
                        UNIQUE(SenderUserId, ReceiverUserId),
                        CHECK(SenderUserId <> ReceiverUserId)
                    );
                    CREATE INDEX IF NOT EXISTS IX_ContactRequests_Receiver ON ContactRequests(ReceiverUserId);
                    CREATE TABLE IF NOT EXISTS ConversationE2eeIntents (
                        UserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        ContactUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        CreatedAt TEXT NOT NULL,
                        PRIMARY KEY(UserId, ContactUserId),
                        CHECK(UserId <> ContactUserId)
                    );
                    CREATE TABLE IF NOT EXISTS Messages (
                        MessageId TEXT PRIMARY KEY,
                        SenderUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        RecipientUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
                        Body TEXT NOT NULL,
                        CreatedAt TEXT NOT NULL,
                        DeliveredAt TEXT NULL,
                        CHECK(SenderUserId <> RecipientUserId)
                    );
                    CREATE INDEX IF NOT EXISTS IX_Messages_Conversation ON Messages(SenderUserId, RecipientUserId, CreatedAt);
                    CREATE TABLE IF NOT EXISTS Groups (GroupId TEXT PRIMARY KEY, Name TEXT NOT NULL, OwnerUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE, CreatedAt TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS GroupMembers (GroupId TEXT NOT NULL REFERENCES Groups(GroupId) ON DELETE CASCADE, UserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE, AddedAt TEXT NOT NULL, PRIMARY KEY(GroupId, UserId));
                    CREATE TABLE IF NOT EXISTS GroupMessages (MessageId TEXT PRIMARY KEY, GroupId TEXT NOT NULL REFERENCES Groups(GroupId) ON DELETE CASCADE, SenderUserId TEXT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE, Body TEXT NOT NULL, CreatedAt TEXT NOT NULL);
                    CREATE INDEX IF NOT EXISTS IX_GroupMessages_Group ON GroupMessages(GroupId, CreatedAt);
                    CREATE TABLE IF NOT EXISTS Attachments (
                        FileId TEXT PRIMARY KEY, Scope TEXT NOT NULL, SenderUserId TEXT NOT NULL REFERENCES Users(UserId),
                        RecipientUserId TEXT NULL REFERENCES Users(UserId), GroupId TEXT NULL REFERENCES Groups(GroupId),
                        FileName TEXT NOT NULL, ContentType TEXT NOT NULL, Length INTEGER NOT NULL, StoredPath TEXT NOT NULL, CreatedAt TEXT NOT NULL
                    );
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


    public async Task SetE2eeIntentAsync(string userId, string contactId)
    {
        await using var db = await OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO ConversationE2eeIntents(UserId, ContactUserId, CreatedAt)
            VALUES($user, $contact, $created)
            """;
        command.Parameters.AddWithValue("$user", userId);
        command.Parameters.AddWithValue("$contact", contactId);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> IsE2eeRequiredAsync(string userId, string contactId)
    {
        var status = await GetE2eeStatusAsync(userId, contactId);
        return status.Required;
    }

    public async Task<E2eeConversationStatus> GetE2eeStatusAsync(string userId, string contactId)
    {
        await using var db = await OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT
              EXISTS(SELECT 1 FROM ConversationE2eeIntents WHERE UserId=$user AND ContactUserId=$contact),
              EXISTS(SELECT 1 FROM ConversationE2eeIntents WHERE UserId=$contact AND ContactUserId=$user)
            """;
        command.Parameters.AddWithValue("$user", userId);
        command.Parameters.AddWithValue("$contact", contactId);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        var ownIntent = reader.GetInt32(0) == 1;
        var contactIntent = reader.GetInt32(1) == 1;
        return new E2eeConversationStatus(ownIntent, contactIntent, ownIntent && contactIntent);
    }

    public async Task<IReadOnlyList<ContactResponse>> GetContactsAsync(string userId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT U.UserId, U.Email, U.DisplayName, COALESCE(P.PersonalMessage, '')
            FROM Contacts C JOIN Users U ON U.UserId = C.ContactUserId
            LEFT JOIN Profiles P ON P.UserId = U.UserId
            WHERE C.UserId = $id ORDER BY U.DisplayName COLLATE NOCASE
            """;
        cmd.Parameters.AddWithValue("$id", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        var contacts = new List<ContactResponse>();
        while (await reader.ReadAsync())
            contacts.Add(new ContactResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2), "offline", reader.GetString(3)));
        return contacts;
    }

    public async Task<ProfileResponse?> GetProfileAsync(string userId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT U.UserId, U.Email, U.DisplayName, COALESCE(P.PersonalMessage, '')
            FROM Users U LEFT JOIN Profiles P ON P.UserId = U.UserId
            WHERE U.UserId = $id
            """;
        cmd.Parameters.AddWithValue("$id", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync()
            ? new ProfileResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    public async Task<ProfileResponse?> UpdateProfileAsync(string userId, string displayName, string personalMessage)
    {
        await using var db = await OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await using (var update = db.CreateCommand())
        {
            update.Transaction = (SqliteTransaction)tx;
            update.CommandText = "UPDATE Users SET DisplayName=$name WHERE UserId=$id";
            update.Parameters.AddWithValue("$name", displayName);
            update.Parameters.AddWithValue("$id", userId);
            if (await update.ExecuteNonQueryAsync() != 1) return null;
        }
        await using (var profile = db.CreateCommand())
        {
            profile.Transaction = (SqliteTransaction)tx;
            profile.CommandText = """
                INSERT INTO Profiles(UserId, PersonalMessage, UpdatedAt) VALUES($id, $message, $updated)
                ON CONFLICT(UserId) DO UPDATE SET PersonalMessage=excluded.PersonalMessage, UpdatedAt=excluded.UpdatedAt
                """;
            profile.Parameters.AddWithValue("$id", userId);
            profile.Parameters.AddWithValue("$message", personalMessage);
            profile.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
            await profile.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return await GetProfileAsync(userId);
    }

    public async Task<IReadOnlyList<IncomingContactRequest>> GetIncomingRequestsAsync(string userId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT R.RequestId, U.UserId, U.Email, U.DisplayName, R.CreatedAt
            FROM ContactRequests R JOIN Users U ON U.UserId = R.SenderUserId
            WHERE R.ReceiverUserId = $id ORDER BY R.CreatedAt
            """;
        cmd.Parameters.AddWithValue("$id", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        var requests = new List<IncomingContactRequest>();
        while (await reader.ReadAsync())
            requests.Add(new IncomingContactRequest(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4))));
        return requests;
    }

    public async Task<ContactRequestResult> CreateContactRequestAsync(string senderId, string email)
    {
        await using var db = await OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        string? receiverId = null;
        await using (var find = db.CreateCommand())
        {
            find.Transaction = (SqliteTransaction)tx;
            find.CommandText = "SELECT UserId FROM Users WHERE Email = $email";
            find.Parameters.AddWithValue("$email", email);
            receiverId = (string?)await find.ExecuteScalarAsync();
        }
        if (receiverId is null) return ContactRequestResult.NotFound;
        if (receiverId == senderId) return ContactRequestResult.AlreadyConnected;
        await using (var check = db.CreateCommand())
        {
            check.Transaction = (SqliteTransaction)tx;
            check.CommandText = "SELECT COUNT(*) FROM Contacts WHERE (UserId=$a AND ContactUserId=$b) OR (UserId=$b AND ContactUserId=$a)";
            check.Parameters.AddWithValue("$a", senderId); check.Parameters.AddWithValue("$b", receiverId);
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) > 0) return ContactRequestResult.AlreadyConnected;
        }
        await using (var check = db.CreateCommand())
        {
            check.Transaction = (SqliteTransaction)tx;
            check.CommandText = "SELECT COUNT(*) FROM ContactRequests WHERE (SenderUserId=$a AND ReceiverUserId=$b) OR (SenderUserId=$b AND ReceiverUserId=$a)";
            check.Parameters.AddWithValue("$a", senderId); check.Parameters.AddWithValue("$b", receiverId);
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) > 0) return ContactRequestResult.AlreadyPending;
        }
        await using (var add = db.CreateCommand())
        {
            add.Transaction = (SqliteTransaction)tx;
            add.CommandText = "INSERT INTO ContactRequests(RequestId,SenderUserId,ReceiverUserId,CreatedAt) VALUES($request,$sender,$receiver,$created)";
            add.Parameters.AddWithValue("$request", Guid.NewGuid().ToString("N"));
            add.Parameters.AddWithValue("$sender", senderId); add.Parameters.AddWithValue("$receiver", receiverId);
            add.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
            await add.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return ContactRequestResult.Created;
    }

    public async Task<bool> RespondToRequestAsync(string receiverId, string requestId, bool accept)
    {
        await using var db = await OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        string? senderId;
        await using (var find = db.CreateCommand())
        {
            find.Transaction = (SqliteTransaction)tx;
            find.CommandText = "SELECT SenderUserId FROM ContactRequests WHERE RequestId=$request AND ReceiverUserId=$receiver";
            find.Parameters.AddWithValue("$request", requestId); find.Parameters.AddWithValue("$receiver", receiverId);
            senderId = (string?)await find.ExecuteScalarAsync();
        }
        if (senderId is null) return false;
        if (accept)
        {
            foreach (var pair in new[] { (receiverId, senderId), (senderId, receiverId) })
            {
                await using var add = db.CreateCommand();
                add.Transaction = (SqliteTransaction)tx;
                add.CommandText = "INSERT OR IGNORE INTO Contacts(UserId,ContactUserId,CreatedAt) VALUES($user,$contact,$created)";
                add.Parameters.AddWithValue("$user", pair.Item1); add.Parameters.AddWithValue("$contact", pair.Item2);
                add.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
                await add.ExecuteNonQueryAsync();
            }
        }
        await using (var remove = db.CreateCommand())
        {
            remove.Transaction = (SqliteTransaction)tx;
            remove.CommandText = "DELETE FROM ContactRequests WHERE RequestId=$request AND ReceiverUserId=$receiver";
            remove.Parameters.AddWithValue("$request", requestId); remove.Parameters.AddWithValue("$receiver", receiverId);
            await remove.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return true;
    }

    public async Task<bool> AreContactsAsync(string userId, string contactId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Contacts WHERE UserId=$u AND ContactUserId=$c";
        cmd.Parameters.AddWithValue("$u", userId); cmd.Parameters.AddWithValue("$c", contactId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    public async Task<MessageResponse> SaveMessageAsync(string senderId, string recipientId, string body)
    {
        await using var db = await OpenAsync();
        var message = new MessageResponse(Guid.NewGuid().ToString("N"), senderId, recipientId, body, DateTimeOffset.UtcNow, null);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO Messages(MessageId,SenderUserId,RecipientUserId,Body,CreatedAt) VALUES($id,$sender,$recipient,$body,$created)";
        cmd.Parameters.AddWithValue("$id", message.MessageId);
        cmd.Parameters.AddWithValue("$sender", senderId); cmd.Parameters.AddWithValue("$recipient", recipientId);
        cmd.Parameters.AddWithValue("$body", body); cmd.Parameters.AddWithValue("$created", message.CreatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
        return message;
    }

    public async Task<IReadOnlyList<MessageResponse>> GetMessagesAsync(string userId, string contactId, int limit)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT MessageId, SenderUserId, RecipientUserId, Body, CreatedAt, DeliveredAt
            FROM Messages
            WHERE (SenderUserId=$u AND RecipientUserId=$c) OR (SenderUserId=$c AND RecipientUserId=$u)
            ORDER BY CreatedAt DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$u", userId); cmd.Parameters.AddWithValue("$c", contactId);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<MessageResponse>();
        while (await reader.ReadAsync())
            rows.Add(new MessageResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                DateTimeOffset.Parse(reader.GetString(4)), reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5))));
        rows.Reverse();
        return rows;
    }

    public async Task MarkDeliveredAsync(string messageId, string recipientId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Messages SET DeliveredAt=$now WHERE MessageId=$id AND RecipientUserId=$recipient AND DeliveredAt IS NULL";
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", messageId); cmd.Parameters.AddWithValue("$recipient", recipientId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<GroupResponse?> CreateGroupAsync(string ownerId, string name, IReadOnlyList<string> memberIds)
    {
        var members = memberIds.Where(x => !string.IsNullOrWhiteSpace(x) && x != ownerId).Distinct().ToList();
        if (members.Count is < 1 or > 49) return null;
        await using var db = await OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        foreach (var member in members)
        {
            await using var check = db.CreateCommand(); check.Transaction = (SqliteTransaction)tx;
            check.CommandText = "SELECT COUNT(*) FROM Contacts WHERE UserId=$owner AND ContactUserId=$member";
            check.Parameters.AddWithValue("$owner", ownerId); check.Parameters.AddWithValue("$member", member);
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) != 1) return null;
        }
        var id = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow;
        await using (var add = db.CreateCommand()) {
            add.Transaction = (SqliteTransaction)tx; add.CommandText = "INSERT INTO Groups(GroupId,Name,OwnerUserId,CreatedAt) VALUES($id,$name,$owner,$created)";
            add.Parameters.AddWithValue("$id", id); add.Parameters.AddWithValue("$name", name); add.Parameters.AddWithValue("$owner", ownerId); add.Parameters.AddWithValue("$created", now.ToString("O")); await add.ExecuteNonQueryAsync(); }
        foreach (var member in members.Append(ownerId)) {
            await using var add = db.CreateCommand(); add.Transaction = (SqliteTransaction)tx;
            add.CommandText = "INSERT INTO GroupMembers(GroupId,UserId,AddedAt) VALUES($group,$user,$created)";
            add.Parameters.AddWithValue("$group", id); add.Parameters.AddWithValue("$user", member); add.Parameters.AddWithValue("$created", now.ToString("O")); await add.ExecuteNonQueryAsync(); }
        await tx.CommitAsync(); return new GroupResponse(id, name, ownerId, members.Count + 1, now);
    }

    public async Task<IReadOnlyList<GroupResponse>> GetGroupsAsync(string userId)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT G.GroupId,G.Name,G.OwnerUserId,(SELECT COUNT(*) FROM GroupMembers M WHERE M.GroupId=G.GroupId),G.CreatedAt FROM Groups G JOIN GroupMembers M ON M.GroupId=G.GroupId WHERE M.UserId=$user ORDER BY G.CreatedAt DESC";
        cmd.Parameters.AddWithValue("$user", userId); await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<GroupResponse>(); while (await reader.ReadAsync()) rows.Add(new GroupResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), DateTimeOffset.Parse(reader.GetString(4)))); return rows;
    }

    public async Task<bool> IsGroupMemberAsync(string groupId, string userId)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM GroupMembers WHERE GroupId=$group AND UserId=$user"; cmd.Parameters.AddWithValue("$group", groupId); cmd.Parameters.AddWithValue("$user", userId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 1;
    }

    public async Task<GroupMessageResponse> SaveGroupMessageAsync(string groupId, string senderId, string body)
    {
        await using var db = await OpenAsync(); var message = new GroupMessageResponse(Guid.NewGuid().ToString("N"), groupId, senderId, body, DateTimeOffset.UtcNow);
        await using var cmd = db.CreateCommand(); cmd.CommandText = "INSERT INTO GroupMessages(MessageId,GroupId,SenderUserId,Body,CreatedAt) VALUES($id,$group,$sender,$body,$created)";
        cmd.Parameters.AddWithValue("$id", message.MessageId); cmd.Parameters.AddWithValue("$group", groupId); cmd.Parameters.AddWithValue("$sender", senderId); cmd.Parameters.AddWithValue("$body", body); cmd.Parameters.AddWithValue("$created", message.CreatedAt.ToString("O")); await cmd.ExecuteNonQueryAsync(); return message;
    }

    public async Task<IReadOnlyList<GroupMessageResponse>> GetGroupMessagesAsync(string groupId, int limit)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT MessageId,GroupId,SenderUserId,Body,CreatedAt FROM GroupMessages WHERE GroupId=$group ORDER BY CreatedAt DESC LIMIT $limit"; cmd.Parameters.AddWithValue("$group", groupId); cmd.Parameters.AddWithValue("$limit", limit);
        await using var reader = await cmd.ExecuteReaderAsync(); var rows = new List<GroupMessageResponse>();
        while (await reader.ReadAsync()) rows.Add(new GroupMessageResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4)))); rows.Reverse(); return rows;
    }
    public async Task<AttachmentResponse> SaveAttachmentAsync(string fileId, string scope, string senderId, string? recipientId, string? groupId, string fileName, string contentType, long length, string storedPath)
    {
        var created = DateTimeOffset.UtcNow;
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO Attachments(FileId,Scope,SenderUserId,RecipientUserId,GroupId,FileName,ContentType,Length,StoredPath,CreatedAt) VALUES($id,$scope,$sender,$recipient,$group,$name,$type,$length,$path,$created)";
        cmd.Parameters.AddWithValue("$id", fileId); cmd.Parameters.AddWithValue("$scope", scope); cmd.Parameters.AddWithValue("$sender", senderId);
        cmd.Parameters.AddWithValue("$recipient", (object?)recipientId ?? DBNull.Value); cmd.Parameters.AddWithValue("$group", (object?)groupId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$name", fileName); cmd.Parameters.AddWithValue("$type", string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        cmd.Parameters.AddWithValue("$length", length); cmd.Parameters.AddWithValue("$path", storedPath); cmd.Parameters.AddWithValue("$created", created.ToString("O"));
        await cmd.ExecuteNonQueryAsync(); return new AttachmentResponse(fileId, scope, senderId, recipientId, groupId, fileName, length, created);
    }

    public async Task<List<AttachmentResponse>> GetPrivateAttachmentsAsync(string userId, string contactId, int limit)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT FileId,Scope,SenderUserId,RecipientUserId,GroupId,FileName,Length,CreatedAt
            FROM Attachments WHERE Scope='private'
            AND ((SenderUserId=$user AND RecipientUserId=$contact) OR (SenderUserId=$contact AND RecipientUserId=$user))
            ORDER BY CreatedAt DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$user", userId); cmd.Parameters.AddWithValue("$contact", contactId); cmd.Parameters.AddWithValue("$limit", limit);
        var items = new List<AttachmentResponse>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            items.Add(new AttachmentResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5), reader.GetInt64(6), DateTimeOffset.Parse(reader.GetString(7))));
        items.Reverse();
        return items;
    }

    public async Task<List<AttachmentResponse>> GetGroupAttachmentsAsync(string groupId, int limit)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT FileId,Scope,SenderUserId,RecipientUserId,GroupId,FileName,Length,CreatedAt
            FROM Attachments WHERE Scope='group' AND GroupId=$group
            ORDER BY CreatedAt DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$group", groupId); cmd.Parameters.AddWithValue("$limit", limit);
        var items = new List<AttachmentResponse>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            items.Add(new AttachmentResponse(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5), reader.GetInt64(6), DateTimeOffset.Parse(reader.GetString(7))));
        items.Reverse();
        return items;
    }

    public async Task<StoredAttachment?> GetAttachmentAsync(string fileId)
    {
        await using var db = await OpenAsync(); await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT FileId,Scope,SenderUserId,RecipientUserId,GroupId,FileName,ContentType,Length,StoredPath FROM Attachments WHERE FileId=$id";
        cmd.Parameters.AddWithValue("$id", fileId); await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? new StoredAttachment(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetString(5), reader.GetString(6), reader.GetInt64(7), reader.GetString(8)) : null;
    }

    public async Task SaveAvatarAsync(string userId, byte[] bytes, string contentType)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO UserAvatars(UserId, ImageBytes, ContentType, UpdatedAt)
            VALUES($id, $bytes, $type, $updated)
            ON CONFLICT(UserId) DO UPDATE SET ImageBytes=excluded.ImageBytes,
                ContentType=excluded.ContentType, UpdatedAt=excluded.UpdatedAt
            """;
        cmd.Parameters.AddWithValue("$id", userId);
        cmd.Parameters.AddWithValue("$bytes", bytes);
        cmd.Parameters.AddWithValue("$type", contentType);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<(byte[] Bytes, string ContentType)?> GetAvatarAsync(string userId)
    {
        await using var db = await OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT ImageBytes, ContentType FROM UserAvatars WHERE UserId=$id";
        cmd.Parameters.AddWithValue("$id", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ((byte[])reader[0], reader.GetString(1)) : null;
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


public sealed class PresenceTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _connections = new();
    public bool IsOnline(string userId) => _connections.TryGetValue(userId, out var connections) && !connections.IsEmpty;
    public bool Add(string userId, string connectionId)
    {
        var connections = _connections.GetOrAdd(userId, _ => new ConcurrentDictionary<string, byte>());
        var wasOffline = connections.IsEmpty;
        connections.TryAdd(connectionId, 0);
        return wasOffline;
    }
    public bool Remove(string userId, string connectionId)
    {
        if (!_connections.TryGetValue(userId, out var connections)) return false;
        connections.TryRemove(connectionId, out _);
        if (!connections.IsEmpty) return false;
        _connections.TryRemove(userId, out _);
        return true;
    }
}

public sealed class PresenceHub(AccountStore accounts, PresenceTracker presence) : Hub
{

    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var token = httpContext?.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(token))
        {
            var authorization = httpContext?.Request.Headers.Authorization.ToString();
            if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
                token = authorization[7..].Trim();
        }
        if (string.IsNullOrWhiteSpace(token))
        {
            Context.Abort();
            return;
        }

        var account = await accounts.FindBySessionAsync(token);
        if (account is null)
        {
            Context.Abort();
            return;
        }

        Context.Items["userId"] = account.UserId;
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{account.UserId}");
        var becameOnline = presence.Add(account.UserId, Context.ConnectionId);
        if (becameOnline)
        {
            var contacts = await accounts.GetContactsAsync(account.UserId);
            foreach (var contact in contacts)
                await Clients.Group($"user:{contact.UserId}").SendAsync("PresenceChanged", account.UserId, "online");
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue("userId", out var userIdValue) && userIdValue is string userId
            && presence.Remove(userId, Context.ConnectionId))
        {
            var contacts = await accounts.GetContactsAsync(userId);
            foreach (var contact in contacts)
                await Clients.Group($"user:{contact.UserId}").SendAsync("PresenceChanged", userId, "offline");
        }
        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class ChatHub(AccountStore accounts) : Hub
{

    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var token = httpContext?.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(token))
        {
            var authorization = httpContext?.Request.Headers.Authorization.ToString();
            if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
                token = authorization[7..].Trim();
        }
        var account = string.IsNullOrWhiteSpace(token) ? null : await accounts.FindBySessionAsync(token);
        if (account is null) { Context.Abort(); return; }
        Context.Items["userId"] = account.UserId;
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{account.UserId}");
        await base.OnConnectedAsync();
    }

    public async Task SendPrivateMessage(string recipientUserId, string body)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null) throw new HubException("Niet aangemeld.");
        body = (body ?? string.Empty).Trim();
        if (body.Length is < 1 or > 4000) throw new HubException("Bericht moet 1 tot 4000 tekens bevatten.");
        if (!await accounts.AreContactsAsync(userId, recipientUserId))
            throw new HubException("Je kunt alleen berichten sturen naar geaccepteerde contacten.");
        if (await accounts.IsE2eeRequiredAsync(userId, recipientUserId))
            throw new HubException("E2EE_REQUIRED: dit gesprek accepteert geen onversleutelde SignalR-berichten.");

        var saved = await accounts.SaveMessageAsync(userId, recipientUserId, body);
        await Clients.Group($"user:{recipientUserId}").SendAsync("PrivateMessage", saved);
        await Clients.Caller.SendAsync("PrivateMessage", saved);
    }

    public async Task SharePrivateAttachment(string fileId, string recipientUserId)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null || !await accounts.AreContactsAsync(userId, recipientUserId))
            throw new HubException("Geen toegang tot dit gesprek.");
        if (await accounts.IsE2eeRequiredAsync(userId, recipientUserId))
            throw new HubException("E2EE_REQUIRED: onversleutelde bijlagen zijn geblokkeerd.");
        var file = await accounts.GetAttachmentAsync(fileId);
        if (file is null || file.Scope != "private" || file.SenderUserId != userId || file.RecipientUserId != recipientUserId)
            throw new HubException("Bestand kan niet worden gedeeld.");
        var dto = new AttachmentResponse(file.FileId, file.Scope, file.SenderUserId, file.RecipientUserId, file.GroupId, file.FileName, file.Length, DateTimeOffset.UtcNow);
        await Clients.Group($"user:{recipientUserId}").SendAsync("PrivateAttachment", dto);
        await Clients.Caller.SendAsync("PrivateAttachment", dto);
    }

    public async Task AcknowledgeDelivered(string messageId)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null) throw new HubException("Niet aangemeld.");
        await accounts.MarkDeliveredAsync(messageId, userId);
    }
}


public sealed class GroupHub(AccountStore accounts) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext(); var token = http?.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(token)) { var header = http?.Request.Headers.Authorization.ToString(); if (header?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true) token = header[7..].Trim(); }
        var account = string.IsNullOrWhiteSpace(token) ? null : await accounts.FindBySessionAsync(token);
        if (account is null) { Context.Abort(); return; }
        Context.Items["userId"] = account.UserId; await base.OnConnectedAsync();
    }
    public async Task JoinGroup(string groupId)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null || !await accounts.IsGroupMemberAsync(groupId, userId)) throw new HubException("Je bent geen lid van deze groep.");
        await Groups.AddToGroupAsync(Context.ConnectionId, "group:" + groupId);
    }
    public async Task ShareGroupAttachment(string fileId, string groupId)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null || !await accounts.IsGroupMemberAsync(groupId, userId))
            throw new HubException("Je bent geen lid van deze groep.");
        var file = await accounts.GetAttachmentAsync(fileId);
        if (file is null || file.Scope != "group" || file.SenderUserId != userId || file.GroupId != groupId)
            throw new HubException("Bestand kan niet worden gedeeld.");
        var dto = new AttachmentResponse(file.FileId, file.Scope, file.SenderUserId, null, file.GroupId, file.FileName, file.Length, DateTimeOffset.UtcNow);
        await Clients.Group("group:" + groupId).SendAsync("GroupAttachment", dto);
    }
    public async Task SendGroupMessage(string groupId, string body)
    {
        var userId = Context.Items.TryGetValue("userId", out var value) ? value as string : null;
        if (userId is null || !await accounts.IsGroupMemberAsync(groupId, userId)) throw new HubException("Je bent geen lid van deze groep.");
        body = (body ?? string.Empty).Trim(); if (body.Length is < 1 or > 4000) throw new HubException("Bericht moet 1 tot 4000 tekens bevatten.");
        var saved = await accounts.SaveGroupMessageAsync(groupId, userId, body);
        await Clients.Group("group:" + groupId).SendAsync("GroupMessage", saved); await Clients.Caller.SendAsync("GroupMessage", saved);
    }
}

public sealed record E2eeConversationStatus(bool OwnIntent, bool ContactIntent, bool Required);

public partial class Program { }
