using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace MessengerReborn.Client;

public sealed class AuthService
{
    private readonly HttpClient _http;
    public Uri BaseAddress => _http.BaseAddress!;

    public AuthService(string? baseUrl = null)
    {
        var url = baseUrl ?? Environment.GetEnvironmentVariable("MESSENGER_API_URL") ?? "http://localhost:5080/";
        _http = new HttpClient { BaseAddress = new Uri(url.EndsWith('/') ? url : url + '/') };
        _http.Timeout = TimeSpan.FromSeconds(8);
    }

    public async Task<AuthSession> RegisterAsync(string email, string displayName, string password, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/register",
            new { Email = email, DisplayName = displayName, Password = password }, cancellationToken);
        return await ReadSessionAsync(response, cancellationToken);
    }

    public async Task<AuthSession> LoginAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/login",
            new { Email = email, Password = password }, cancellationToken);
        return await ReadSessionAsync(response, cancellationToken);
    }


    public async Task<ProfileDto> GetProfileAsync(string token, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "api/profile", token);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<ProfileDto>(cancellationToken: cancellationToken)
            ?? throw new AuthApiException("Geen profiel ontvangen.");
    }

    public async Task<ProfileDto> UpdateProfileAsync(string token, string displayName, string personalMessage, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Put, "api/profile", token);
        request.Content = JsonContent.Create(new { DisplayName = displayName, PersonalMessage = personalMessage });
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<ProfileDto>(cancellationToken: cancellationToken)
            ?? throw new AuthApiException("Geen bijgewerkt profiel ontvangen.");
    }

    public async Task UploadAvatarAsync(string token, string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            Path.GetExtension(filePath).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
        content.Add(fileContent, "file", Path.GetFileName(filePath));
        using var request = AuthorizedRequest(HttpMethod.Put, "api/profile/avatar", token);
        request.Content = content;
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
    }

    public async Task<byte[]?> GetAvatarAsync(string token, string? contactId = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(contactId) ? "api/profile/avatar" : $"api/contacts/{contactId}/avatar";
        using var request = AuthorizedRequest(HttpMethod.Get, path, token);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NoContent || response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ContactDto>> GetContactsAsync(string token, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "api/contacts", token);
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<ContactDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<ContactRequestDto>> GetIncomingRequestsAsync(string token, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "api/contact-requests", token);
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<ContactRequestDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task AddContactAsync(string token, string email, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, "api/contact-requests", token);
        request.Content = JsonContent.Create(new { Email = email });
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
    }

    public async Task RespondToContactRequestAsync(string token, string requestId, bool accept, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"api/contact-requests/{requestId}/respond", token);
        request.Content = JsonContent.Create(new { Accept = accept });
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
    }

    public async Task<IReadOnlyList<MessageDto>> GetMessagesAsync(string token, string contactId, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"api/conversations/{contactId}/messages", token);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<List<MessageDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<GroupDto>> GetGroupsAsync(string token, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "api/groups", token); using var response = await _http.SendAsync(request, cancellationToken); response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<GroupDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<GroupDto> CreateGroupAsync(string token, string name, IReadOnlyList<string> memberIds, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, "api/groups", token); request.Content = JsonContent.Create(new { Name = name, MemberUserIds = memberIds });
        using var response = await _http.SendAsync(request, cancellationToken); if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<GroupDto>(cancellationToken: cancellationToken) ?? throw new AuthApiException("Geen groepsgegevens ontvangen.");
    }

    public async Task<IReadOnlyList<GroupMessageDto>> GetGroupMessagesAsync(string token, string groupId, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"api/groups/{groupId}/messages", token); using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<List<GroupMessageDto>>(cancellationToken: cancellationToken) ?? [];
    }
    public async Task<List<AttachmentDto>> GetPrivateAttachmentsAsync(string token, string contactId, CancellationToken cancellationToken = default)
        => await GetAttachmentsAsync(token, $"api/conversations/{contactId}/attachments", cancellationToken);

    public async Task<List<AttachmentDto>> GetGroupAttachmentsAsync(string token, string groupId, CancellationToken cancellationToken = default)
        => await GetAttachmentsAsync(token, $"api/groups/{groupId}/attachments", cancellationToken);

    private async Task<List<AttachmentDto>> GetAttachmentsAsync(string token, string endpoint, CancellationToken cancellationToken)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, endpoint, token);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<List<AttachmentDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<AttachmentDto> UploadPrivateFileAsync(string token, string recipientId, string filePath, CancellationToken cancellationToken = default)
        => await UploadFileAsync(token, $"api/files/private/{recipientId}", filePath, cancellationToken);

    public async Task<AttachmentDto> UploadGroupFileAsync(string token, string groupId, string filePath, CancellationToken cancellationToken = default)
        => await UploadFileAsync(token, $"api/files/group/{groupId}", filePath, cancellationToken);

    private async Task<AttachmentDto> UploadFileAsync(string token, string endpoint, string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(stream);
        content.Add(fileContent, "file", Path.GetFileName(filePath));
        using var request = AuthorizedRequest(HttpMethod.Post, endpoint, token);
        request.Content = content;
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<AttachmentDto>(cancellationToken: cancellationToken)
            ?? throw new AuthApiException("Geen bestandsbevestiging ontvangen.");
    }

    public async Task DownloadFileAsync(string token, string fileId, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"api/files/{fileId}", token);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(destination, cancellationToken);
    }

    private static HttpRequestMessage AuthorizedRequest(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    public async Task LogoutAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/logout");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized)
            throw new AuthApiException(await GetErrorAsync(response, cancellationToken));
    }

    private static async Task<AuthSession> ReadSessionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
            throw new AuthApiException(await GetErrorAsync(response, cancellationToken));

        var session = await response.Content.ReadFromJsonAsync<AuthSession>(cancellationToken: cancellationToken);
        return session ?? throw new AuthApiException("De server stuurde geen geldig accountantwoord terug.");
    }

    private static async Task<string> GetErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return "E-mailadres of wachtwoord is niet juist.";
        if (response.StatusCode == HttpStatusCode.Conflict)
            return "Er bestaat al een account met dit e-mailadres.";
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            return "Te veel pogingen. Wacht even en probeer opnieuw.";
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("errors", out var errors))
            {
                var messages = errors.EnumerateObject()
                    .SelectMany(p => p.Value.EnumerateArray().Select(v => v.GetString()))
                    .Where(v => !string.IsNullOrWhiteSpace(v));
                return string.Join(Environment.NewLine, messages);
            }
            if (json.RootElement.TryGetProperty("error", out var error))
                return error.GetString() ?? "De aanvraag is mislukt.";
        }
        catch (JsonException) { }
        return $"De server gaf foutcode {(int)response.StatusCode}.";
    }
}

public sealed class AuthSession
{
    public string AccessToken { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class AuthApiException(string message) : Exception(message) { }

public sealed record ProfileDto(string UserId, string Email, string DisplayName, string PersonalMessage);
public sealed record ContactDto(string UserId, string Email, string DisplayName, string Status, string PersonalMessage);
public sealed record ContactRequestDto(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);

public sealed record MessageDto(string MessageId, string SenderUserId, string RecipientUserId, string Body, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);

public sealed record GroupDto(string GroupId, string Name, string OwnerUserId, int MemberCount, DateTimeOffset CreatedAt);
public sealed record GroupMessageDto(string MessageId, string GroupId, string SenderUserId, string Body, DateTimeOffset CreatedAt);

public sealed record AttachmentDto(string FileId, string Scope, string SenderUserId, string? RecipientUserId, string? GroupId, string FileName, long Length, DateTimeOffset CreatedAt);
