using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace MessengerReborn.Server.Tests;

public sealed class E2eePolicyTests
{
    [Fact]
    public async Task Mutual_intent_disables_legacy_private_message_and_attachment_routes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"e2ee-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["MESSENGER_DB_PATH"] = path })));
        using var client = factory.CreateClient();
        var alice = await Register(client, "e2ee-a@example.test", "Alice", "Correct-Horse-123!");
        var bob = await Register(client, "e2ee-b@example.test", "Bob", "Another-Strong-456!");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/contact-requests", new { Email = "e2ee-b@example.test" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var requests = await client.GetFromJsonAsync<List<RequestDto>>("/api/contact-requests");
        var request = Assert.Single(requests!);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond", new { Accept = true })).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var first = await client.PostAsync($"/api/conversations/{bob.UserId}/e2ee/require", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var pending = await first.Content.ReadFromJsonAsync<StatusDto>();
        Assert.False(pending!.Required);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var second = await client.PostAsync($"/api/conversations/{alice.UserId}/e2ee/require", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var active = await second.Content.ReadFromJsonAsync<StatusDto>();
        Assert.True(active!.Required);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var history = await client.GetAsync($"/api/conversations/{bob.UserId}/messages");
        Assert.Equal(HttpStatusCode.Conflict, history.StatusCode);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "blocked.bin");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/files/private/{bob.UserId}", form)).StatusCode);

        await using var hub = new HubConnectionBuilder().WithUrl("http://localhost/hubs/chat", options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult<string?>(alice.AccessToken);
        }).Build();
        await hub.StartAsync();
        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("SendPrivateMessage", bob.UserId, "blocked"));
        Assert.Contains("E2EE_REQUIRED", error.Message);
    }

    private static async Task<AuthDto> Register(HttpClient client, string email, string name, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new { Email = email, DisplayName = name, Password = password });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthDto>())!;
    }

    private sealed record AuthDto(string AccessToken, string UserId, string Email, string DisplayName, DateTimeOffset ExpiresAt);
    private sealed record RequestDto(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);
    private sealed record StatusDto(bool OwnIntent, bool ContactIntent, bool Required);
}
