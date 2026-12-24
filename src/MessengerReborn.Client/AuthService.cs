using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace MessengerReborn.Client;

public sealed class AuthService
{
    private readonly HttpClient _http;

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
