using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;
using SkiaSharp;

namespace MessengerReborn.Server.Tests;

public sealed class AvatarFlowTests
{

    [Fact]
    public async Task Avatar_upload_round_trips_for_owner_and_accepted_contacts_only()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var alice = await RegisterAsync(client, "avatar-alice@example.test", "Alice");
        var bob = await RegisterAsync(client, "avatar-bob@example.test", "Bob");
        var outsider = await RegisterAsync(client, "avatar-outsider@example.test", "Charlie");
        await AcceptContactAsync(client, alice, bob);

        client.DefaultRequestHeaders.Authorization = Bearer(alice.AccessToken);
        var bytes = CreatePngBytes();
        var upload = await UploadAvatarAsync(client, bytes, "avatar.png", "image/png");
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        var own = await client.GetAsync("/api/profile/avatar");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("image/png", own.Content.Headers.ContentType?.MediaType);
        Assert.NotEqual(bytes, await own.Content.ReadAsByteArrayAsync());
        Assert.True((await own.Content.ReadAsByteArrayAsync()).Length > 0);

        client.DefaultRequestHeaders.Authorization = Bearer(bob.AccessToken);
        var contactAvatar = await client.GetAsync($"/api/contacts/{alice.UserId}/avatar");
        Assert.Equal(HttpStatusCode.OK, contactAvatar.StatusCode);
        Assert.Equal(await own.Content.ReadAsByteArrayAsync(), await contactAvatar.Content.ReadAsByteArrayAsync());

        client.DefaultRequestHeaders.Authorization = Bearer(outsider.AccessToken);
        var forbidden = await client.GetAsync($"/api/contacts/{alice.UserId}/avatar");
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }

    [Fact]
    public async Task Avatar_upload_rejects_mismatched_content_and_oversized_files_without_replacing_saved_avatar()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var alice = await RegisterAsync(client, "avatar-validation@example.test", "Alice");
        client.DefaultRequestHeaders.Authorization = Bearer(alice.AccessToken);

        var validBytes = Convert.FromBase64String(PngBase64);
        var firstUpload = await UploadAvatarAsync(client, validBytes, "first.png", "image/png");
        Assert.Equal(HttpStatusCode.OK, firstUpload.StatusCode);

        var mismatch = await UploadAvatarAsync(client, System.Text.Encoding.UTF8.GetBytes("not an image"), "fake.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);

        var truncatedPng = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0 };
        var truncated = await UploadAvatarAsync(client, truncatedPng, "truncated.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, truncated.StatusCode);

        var wrongMime = await UploadAvatarAsync(client, validBytes, "fake.jpg", "image/jpeg");
        Assert.Equal(HttpStatusCode.BadRequest, wrongMime.StatusCode);

        var oversized = await UploadAvatarAsync(client, new byte[256 * 1024 + 1], "large.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);

        var stillSaved = await client.GetAsync("/api/profile/avatar");
        Assert.Equal(HttpStatusCode.OK, stillSaved.StatusCode);
        Assert.NotEqual(validBytes, await stillSaved.Content.ReadAsByteArrayAsync());
        Assert.True((await stillSaved.Content.ReadAsByteArrayAsync()).Length > 0);
    }

    [Fact]
    public async Task Avatar_endpoints_require_authentication_and_return_no_content_when_no_avatar_exists()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var alice = await RegisterAsync(client, "avatar-empty@example.test", "Alice");

        var unauthorized = await client.GetAsync("/api/profile/avatar");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        client.DefaultRequestHeaders.Authorization = Bearer(alice.AccessToken);
        var empty = await client.GetAsync("/api/profile/avatar");
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
    }

    private static byte[] CreatePngBytes()
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"messenger-avatar-tests-{Guid.NewGuid():N}.db");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MESSENGER_DB_PATH"] = databasePath
                })));
    }

    private static AuthenticationHeaderValue Bearer(string token) => new("Bearer", token);

    private static async Task<AuthDto> RegisterAsync(HttpClient client, string email, string displayName)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            Email = email,
            DisplayName = displayName,
            Password = "Correct-Horse-123!"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthDto>())!;
    }

    private static async Task AcceptContactAsync(HttpClient client, AuthDto sender, AuthDto recipient)
    {
        client.DefaultRequestHeaders.Authorization = Bearer(sender.AccessToken);
        var sent = await client.PostAsJsonAsync("/api/contact-requests", new { Email = recipient.Email });
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);

        client.DefaultRequestHeaders.Authorization = Bearer(recipient.AccessToken);
        var incoming = await client.GetFromJsonAsync<List<ContactRequestDto>>("/api/contact-requests");
        var request = Assert.Single(incoming!);
        var accepted = await client.PostAsJsonAsync($"/api/contact-requests/{request.RequestId}/respond", new { Accept = true });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    private static async Task<HttpResponseMessage> UploadAvatarAsync(HttpClient client, byte[] bytes, string fileName, string contentType)
    {
        using var multipart = new MultipartFormDataContent();
        var image = new ByteArrayContent(bytes);
        image.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        multipart.Add(image, "file", fileName);
        return await client.PutAsync("/api/profile/avatar", multipart);
    }

    private sealed record AuthDto(string AccessToken, string UserId, string Email, string DisplayName, DateTimeOffset ExpiresAt);
    private sealed record ContactRequestDto(string RequestId, string UserId, string Email, string DisplayName, DateTimeOffset CreatedAt);
}
