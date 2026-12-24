using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace MessengerReborn.Server.Tests;

public sealed class AccountAndContactsFlowTests
{
    [Fact]
    public async Task Two_accounts_can_register_connect_and_read_a_conversation()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-tests-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MESSENGER_DB_PATH"] = databasePath
                })));

        using var client = factory.CreateClient();

        var aliceResponse = await client.PostAsJsonAsync("/api/auth/register",
            new { Email = "alice@example.test", DisplayName = "Alice", Password = "Correct-Horse-123!" });
        Assert.Equal(HttpStatusCode.Created, aliceResponse.StatusCode);
        var alice = await aliceResponse.Content.ReadFromJsonAsync<AuthDto>();
        Assert.NotNull(alice);

        var bobResponse = await client.PostAsJsonAsync("/api/auth/register",
            new { Email = "bob@example.test", DisplayName = "Bob", Password = "Another-Strong-456!" });
        Assert.Equal(HttpStatusCode.Created, bobResponse.StatusCode);
        var bob = await bobResponse.Content.ReadFromJsonAsync<AuthDto>();
        Assert.NotNull(bob);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var addContact = await client.PostAsJsonAsync("/api/contact-requests", new { Email = "bob@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, addContact.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var requests = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests");
        var request = Assert.Single(requests!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond",
            new { Accept = true });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var aliceContacts = await client.GetFromJsonAsync<List<ContactDto>>("/api/contacts");
        Assert.Contains(aliceContacts!, contact => contact.UserId == bob.UserId);

        var history = await client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{bob.UserId}/messages");
        Assert.NotNull(history);
        Assert.Empty(history);

        client.DefaultRequestHeaders.Authorization = null;
        var unauthorized = await client.GetAsync("/api/contacts");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    private sealed record AuthDto(string AccessToken, string UserId, string Email, string DisplayName, DateTimeOffset ExpiresAt);
    private sealed record ContactRequestDto(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);
    private sealed record ContactDto(string UserId, string Email, string DisplayName, string Status);
    private sealed record MessageDto(string MessageId, string SenderUserId, string RecipientUserId, string Body, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);
}
