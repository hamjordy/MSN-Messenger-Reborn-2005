using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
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


    [Fact]
    public async Task Connected_contacts_can_exchange_realtime_messages_and_delivery_is_acknowledged()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-chat-tests-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MESSENGER_DB_PATH"] = databasePath
                })));
        using var client = factory.CreateClient();

        var aliceResponse = await client.PostAsJsonAsync("/api/auth/register",
            new { Email = "chat-alice@example.test", DisplayName = "Alice", Password = "Correct-Horse-123!" });
        var alice = await aliceResponse.Content.ReadFromJsonAsync<AuthDto>();
        Assert.Equal(HttpStatusCode.Created, aliceResponse.StatusCode);
        Assert.NotNull(alice);

        var bobResponse = await client.PostAsJsonAsync("/api/auth/register",
            new { Email = "chat-bob@example.test", DisplayName = "Bob", Password = "Another-Strong-456!" });
        var bob = await bobResponse.Content.ReadFromJsonAsync<AuthDto>();
        Assert.Equal(HttpStatusCode.Created, bobResponse.StatusCode);
        Assert.NotNull(bob);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var add = await client.PostAsJsonAsync("/api/contact-requests", new { Email = "chat-bob@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, add.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var incoming = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests");
        var request = Assert.Single(incoming!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond", new { Accept = true });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var received = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bobHub = CreateChatConnection(factory, bob.AccessToken);
        bobHub.On<MessageDto>("PrivateMessage", message => received.TrySetResult(message));
        await bobHub.StartAsync();

        await using var aliceHub = CreateChatConnection(factory, alice.AccessToken);
        await aliceHub.StartAsync();
        await aliceHub.InvokeAsync("SendPrivateMessage", bob.UserId, "Hallo Bob!");

        var completed = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(received.Task, completed);
        var deliveredMessage = await received.Task;
        Assert.Equal("Hallo Bob!", deliveredMessage.Body);
        Assert.Equal(alice.UserId, deliveredMessage.SenderUserId);
        Assert.Equal(bob.UserId, deliveredMessage.RecipientUserId);

        await bobHub.InvokeAsync("AcknowledgeDelivered", deliveredMessage.MessageId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var history = await client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{bob.UserId}/messages");
        var saved = Assert.Single(history!);
        Assert.Equal("Hallo Bob!", saved.Body);
        Assert.NotNull(saved.DeliveredAt);
    }

    [Fact]
    public async Task Group_members_can_exchange_realtime_messages_and_read_history()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-group-tests-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["MESSENGER_DB_PATH"] = databasePath })));
        using var client = factory.CreateClient();
        var aResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "group-a@example.test", DisplayName = "Alice", Password = "Correct-Horse-123!" });
        var alice = await aResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, aResponse.StatusCode); Assert.NotNull(alice);
        var bResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "group-b@example.test", DisplayName = "Bob", Password = "Another-Strong-456!" });
        var bob = await bResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, bResponse.StatusCode); Assert.NotNull(bob);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var requestResponse = await client.PostAsJsonAsync("/api/contact-requests", new { Email = "group-b@example.test" }); Assert.Equal(HttpStatusCode.Accepted, requestResponse.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var requests = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests"); var request = Assert.Single(requests!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond", new { Accept = true }); Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var create = await client.PostAsJsonAsync("/api/groups", new { Name = "De MSN-vrienden", MemberUserIds = new[] { bob.UserId } });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode); var group = await create.Content.ReadFromJsonAsync<GroupDto>(); Assert.NotNull(group);
        var groups = await client.GetFromJsonAsync<List<GroupDto>>("/api/groups"); Assert.Contains(groups!, item => item.GroupId == group.GroupId && item.MemberCount == 2);
        var received = new TaskCompletionSource<GroupMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bobHub = new HubConnectionBuilder().WithUrl("http://localhost/hubs/groups", options => { options.Transports = HttpTransportType.LongPolling; options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler(); options.AccessTokenProvider = () => Task.FromResult<string?>(bob.AccessToken); }).Build();
        bobHub.On<GroupMessageDto>("GroupMessage", message => received.TrySetResult(message)); await bobHub.StartAsync(); await bobHub.InvokeAsync("JoinGroup", group.GroupId);
        await using var aliceHub = new HubConnectionBuilder().WithUrl("http://localhost/hubs/groups", options => { options.Transports = HttpTransportType.LongPolling; options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler(); options.AccessTokenProvider = () => Task.FromResult<string?>(alice.AccessToken); }).Build();
        await aliceHub.StartAsync(); await aliceHub.InvokeAsync("JoinGroup", group.GroupId); await aliceHub.InvokeAsync("SendGroupMessage", group.GroupId, "Hallo groep!");
        var finished = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(10))); Assert.Same(received.Task, finished);
        Assert.Equal("Hallo groep!", (await received.Task).Body);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var history = await client.GetFromJsonAsync<List<GroupMessageDto>>($"/api/groups/{group.GroupId}/messages"); Assert.Single(history!); Assert.Equal("Hallo groep!", history![0].Body);
    }

    [Fact]
    public async Task Group_attachments_are_realtime_and_downloadable_only_by_group_members()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-group-files-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["MESSENGER_DB_PATH"] = databasePath })));
        using var client = factory.CreateClient();

        var aliceResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "group-file-a@example.test", DisplayName = "Alice", Password = "Correct-Horse-123!" });
        var alice = await aliceResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, aliceResponse.StatusCode); Assert.NotNull(alice);
        var bobResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "group-file-b@example.test", DisplayName = "Bob", Password = "Another-Strong-456!" });
        var bob = await bobResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, bobResponse.StatusCode); Assert.NotNull(bob);
        var outsiderResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "group-file-c@example.test", DisplayName = "Charlie", Password = "Third-Strong-789!" });
        var outsider = await outsiderResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, outsiderResponse.StatusCode); Assert.NotNull(outsider);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var add = await client.PostAsJsonAsync("/api/contact-requests", new { Email = "group-file-b@example.test" }); Assert.Equal(HttpStatusCode.Accepted, add.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var incoming = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests");
        var request = Assert.Single(incoming!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond", new { Accept = true }); Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var create = await client.PostAsJsonAsync("/api/groups", new { Name = "Bestanden testgroep", MemberUserIds = new[] { bob.UserId } });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var group = await create.Content.ReadFromJsonAsync<GroupDto>(); Assert.NotNull(group);

        var received = new TaskCompletionSource<AttachmentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bobHub = CreateGroupConnection(factory, bob.AccessToken);
        bobHub.On<AttachmentDto>("GroupAttachment", file => received.TrySetResult(file));
        await bobHub.StartAsync();
        await bobHub.InvokeAsync("JoinGroup", group.GroupId);

        await using var aliceHub = CreateGroupConnection(factory, alice.AccessToken);
        await aliceHub.StartAsync();
        await aliceHub.InvokeAsync("JoinGroup", group.GroupId);

        using var multipart = new MultipartFormDataContent();
        multipart.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("group file payload")), "file", "group-note.txt");
        var upload = await client.PostAsync($"/api/files/group/{group.GroupId}", multipart);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var attachment = await upload.Content.ReadFromJsonAsync<AttachmentDto>(); Assert.NotNull(attachment);
        await aliceHub.InvokeAsync("ShareGroupAttachment", attachment.FileId, group.GroupId);

        var finished = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(received.Task, finished);
        Assert.Equal(attachment.FileId, (await received.Task).FileId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var download = await client.GetAsync($"/api/files/{attachment.FileId}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("group file payload", await download.Content.ReadAsStringAsync());
        var attachmentHistory = await client.GetFromJsonAsync<List<AttachmentDto>>($"/api/groups/{group.GroupId}/attachments");
        Assert.Contains(attachmentHistory!, item => item.FileId == attachment.FileId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsider.AccessToken);
        var deniedHistory = await client.GetAsync($"/api/groups/{group.GroupId}/attachments");
        Assert.Equal(HttpStatusCode.NotFound, deniedHistory.StatusCode);
        var deniedDownload = await client.GetAsync($"/api/files/{attachment.FileId}");
        Assert.Equal(HttpStatusCode.Forbidden, deniedDownload.StatusCode);
        using var outsiderUpload = new MultipartFormDataContent();
        outsiderUpload.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "intruder.bin");
        var deniedUpload = await client.PostAsync($"/api/files/group/{group.GroupId}", outsiderUpload);
        Assert.Equal(HttpStatusCode.Forbidden, deniedUpload.StatusCode);
    }

    [Fact]
    public async Task Private_attachment_is_downloadable_only_by_the_conversation_participants()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-files-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["MESSENGER_DB_PATH"] = databasePath })));
        using var client = factory.CreateClient();
        var aResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "file-a@example.test", DisplayName = "Alice", Password = "Correct-Horse-123!" });
        var alice = await aResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, aResponse.StatusCode); Assert.NotNull(alice);
        var bResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "file-b@example.test", DisplayName = "Bob", Password = "Another-Strong-456!" });
        var bob = await bResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.Equal(HttpStatusCode.Created, bResponse.StatusCode); Assert.NotNull(bob);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var requestResponse = await client.PostAsJsonAsync("/api/contact-requests", new { Email = "file-b@example.test" }); Assert.Equal(HttpStatusCode.Accepted, requestResponse.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var incoming = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests"); var contactRequest = Assert.Single(incoming!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{contactRequest.RequestId}/respond", new { Accept = true }); Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        using var multipart = new MultipartFormDataContent();
        multipart.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("hello attachment")), "file", @"C:\fakepath\hello.txt");
        var upload = await client.PostAsync($"/api/files/private/{bob.UserId}", multipart);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var attachment = await upload.Content.ReadFromJsonAsync<AttachmentDto>(); Assert.NotNull(attachment);
        Assert.Equal("hello.txt", attachment.FileName);

        var receivedAttachment = new TaskCompletionSource<AttachmentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bobHub = CreateChatConnection(factory, bob.AccessToken);
        bobHub.On<AttachmentDto>("PrivateAttachment", item => receivedAttachment.TrySetResult(item));
        await bobHub.StartAsync();
        await using var aliceHub = CreateChatConnection(factory, alice.AccessToken);
        await aliceHub.StartAsync();
        await aliceHub.InvokeAsync("SharePrivateAttachment", attachment.FileId, bob.UserId);
        var notificationFinished = await Task.WhenAny(receivedAttachment.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(receivedAttachment.Task, notificationFinished);
        Assert.Equal(attachment.FileId, (await receivedAttachment.Task).FileId);

        using var tooLarge = new MultipartFormDataContent();
        tooLarge.Add(new ByteArrayContent(new byte[10 * 1024 * 1024 + 1]), "file", "too-large.bin");
        var oversizedUpload = await client.PostAsync($"/api/files/private/{bob.UserId}", tooLarge);
        Assert.Equal(HttpStatusCode.BadRequest, oversizedUpload.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.AccessToken);
        var download = await client.GetAsync($"/api/files/{attachment.FileId}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("hello attachment", await download.Content.ReadAsStringAsync());
        var attachmentHistory = await client.GetFromJsonAsync<List<AttachmentDto>>($"/api/conversations/{alice.UserId}/attachments");
        Assert.Contains(attachmentHistory!, item => item.FileId == attachment.FileId);

        var outsiderResponse = await client.PostAsJsonAsync("/api/auth/register", new { Email = "file-c@example.test", DisplayName = "Charlie", Password = "Third-Strong-789!" });
        var outsider = await outsiderResponse.Content.ReadFromJsonAsync<AuthDto>(); Assert.NotNull(outsider);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsider.AccessToken);
        var forbidden = await client.GetAsync($"/api/files/{attachment.FileId}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Profile_can_be_updated_and_is_returned_to_the_authenticated_user()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-profile-{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["MESSENGER_DB_PATH"] = databasePath })));
        using var client = factory.CreateClient();

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            Email = "profile-user@example.test",
            DisplayName = "Old Name",
            Password = "Correct-Horse-123!"
        });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var account = await register.Content.ReadFromJsonAsync<AuthDto>();
        Assert.NotNull(account);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account!.AccessToken);

        var initial = await client.GetFromJsonAsync<ProfileDto>("/api/profile");
        Assert.NotNull(initial);
        Assert.Equal("Old Name", initial!.DisplayName);
        Assert.Equal(string.Empty, initial.PersonalMessage);

        var update = await client.PutAsJsonAsync("/api/profile", new
        {
            DisplayName = "New Display",
            PersonalMessage = "Back online!"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var changed = await update.Content.ReadFromJsonAsync<ProfileDto>();
        Assert.NotNull(changed);
        Assert.Equal("New Display", changed!.DisplayName);
        Assert.Equal("Back online!", changed.PersonalMessage);

        var tooLong = await client.PutAsJsonAsync("/api/profile", new
        {
            DisplayName = "New Display",
            PersonalMessage = new string('x', 121)
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    private sealed record ProfileDto(string UserId, string Email, string DisplayName, string PersonalMessage);
    private sealed record AttachmentDto(string FileId, string Scope, string SenderUserId, string? RecipientUserId, string? GroupId, string FileName, long Length, DateTimeOffset CreatedAt);
    private sealed record GroupDto(string GroupId, string Name, string OwnerUserId, int MemberCount, DateTimeOffset CreatedAt);
    private sealed record GroupMessageDto(string MessageId, string GroupId, string SenderUserId, string Body, DateTimeOffset CreatedAt);
    private static HubConnection CreateGroupConnection(WebApplicationFactory<Program> factory, string token) =>
        new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/groups", options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    private static HubConnection CreateChatConnection(WebApplicationFactory<Program> factory, string token) =>
        new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/chat", options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    private sealed record AuthDto(string AccessToken, string UserId, string Email, string DisplayName, DateTimeOffset ExpiresAt);
    private sealed record ContactRequestDto(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);
    private sealed record ContactDto(string UserId, string Email, string DisplayName, string Status);
    private sealed record MessageDto(string MessageId, string SenderUserId, string RecipientUserId, string Body, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);
}
