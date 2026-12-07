using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BLL.DTOs.Responce;
using DAL.EntityConfig;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using UserProfileApi.Protos;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class UserCommentControllerTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string ModerationUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string OtherUserId = "2";
    private readonly HttpClient _client;

    private readonly CustomWebApplicationFactory _factory = new();

    public UserCommentControllerTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        DatabaseSeeder.Seed(db);
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = null;
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData("a", " ")]
    [InlineData("😀", "😀")]
    public async Task CreateComment_Accepts500Characters(string character, string lastCharacter)
    {
        var text = string.Concat(Enumerable.Repeat(character, 499)) + lastCharacter;

        var created = await CreatePublishedComment(text);

        var saved = await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{created.id}");
        saved!.comment.Should().Be(text);
    }

    [Theory]
    [InlineData("a", " ")]
    [InlineData("😀", "😀")]
    public async Task CreateComment_Rejects501CharactersWithoutSaving(string character, string lastCharacter)
    {
        var eventId = Guid.NewGuid().ToString("N")[..24];
        var text = string.Concat(Enumerable.Repeat(character, 500)) + lastCharacter;
        using var request = new HttpRequestMessage(HttpMethod.Post, CommentsUrl);
        Authenticate(request, AuthorId, "user");
        request.Content = JsonContent.Create(new { event_id = eventId, comment = text, rating = 3 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors["comment"].Should().Equal("Comment must be 500 characters or fewer.");
        var comments = await _client.GetFromJsonAsync<List<UserCommentResponceDTO>>(
            $"{CommentsUrl}/ByEventId/{eventId}");
        comments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("a", " ")]
    [InlineData("😀", "😀")]
    public async Task EditComment_Accepts500Characters(string character, string lastCharacter)
    {
        var original = await CreatePublishedComment();
        var text = string.Concat(Enumerable.Repeat(character, 499)) + lastCharacter;
        using var request = CreateRequest(HttpMethod.Put, original.id, AuthorId, "user");
        request.Content = JsonContent.Create(new { comment = text, rating = 5 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await _factory.PublishByModelAsync(original.id);
        var saved = await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{original.id}");
        saved!.comment.Should().Be(text);
    }

    [Theory]
    [InlineData("a", " ")]
    [InlineData("😀", "😀")]
    public async Task EditComment_Rejects501CharactersWithoutChangingComment(string character, string lastCharacter)
    {
        var original = await CreatePublishedComment();
        var text = string.Concat(Enumerable.Repeat(character, 500)) + lastCharacter;
        using var request = CreateRequest(HttpMethod.Put, original.id, AuthorId, "user");
        request.Content = JsonContent.Create(new { comment = text, rating = 5 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors["comment"].Should().Equal("Comment must be 500 characters or fewer.");
        var saved = await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{original.id}");
        saved.Should().BeEquivalentTo(original);
    }

    [Theory]
    [InlineData(AuthorId, "user", HttpStatusCode.NoContent)]
    [InlineData(OtherUserId, "user", HttpStatusCode.Forbidden)]
    [InlineData(OtherUserId, "admin", HttpStatusCode.Forbidden)]
    [InlineData(null, null, HttpStatusCode.Unauthorized)]
    public async Task EditComment_RequiresAuthor(string? subject, string? role, HttpStatusCode expectedStatus)
    {
        var original = await CreatePublishedComment();
        using var request = CreateRequest(HttpMethod.Put, original.id, subject, role);
        request.Content = JsonContent.Create(new { comment = "Updated comment", rating = 5 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(expectedStatus);
        if (expectedStatus == HttpStatusCode.NoContent)
            await _factory.PublishByModelAsync(original.id);
        var comment = await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{original.id}");
        if (expectedStatus == HttpStatusCode.NoContent)
        {
            comment!.comment.Should().Be("Updated comment");
            comment.rating.Should().Be(5);
            comment.user_id.Should().Be(AuthorId);
        }
        else
        {
            comment.Should().BeEquivalentTo(original);
        }
    }

    [Theory]
    [InlineData(AuthorId, "user", HttpStatusCode.NoContent)]
    [InlineData(OtherUserId, "admin", HttpStatusCode.Forbidden)]
    [InlineData(OtherUserId, "user", HttpStatusCode.Forbidden)]
    [InlineData(null, null, HttpStatusCode.Unauthorized)]
    public async Task DeleteComment_RequiresAuthor(string? subject, string? role, HttpStatusCode expectedStatus)
    {
        var original = await CreatePublishedComment();
        using var request = CreateRequest(HttpMethod.Delete, original.id, subject, role);

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(expectedStatus);
        using var getResponse = await _client.GetAsync($"{CommentsUrl}/ByEventId/{original.event_id}");
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var comments = await getResponse.Content.ReadFromJsonAsync<List<UserCommentResponceDTO>>();
        if (expectedStatus == HttpStatusCode.NoContent)
            comments.Should().BeEmpty();
        else
            comments.Should().BeEquivalentTo(new[] { original });
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task MutateComment_MissingComment_ReturnsNotFound(string method)
    {
        using var request = CreateRequest(new HttpMethod(method), int.MaxValue, AuthorId, "user");
        if (method == "PUT")
            request.Content = JsonContent.Create(new { comment = "Updated comment", rating = 5 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateComment_AppearsInPreviouslyReadAuthorList()
    {
        var before = await GetAuthorComments();

        var created = await CreatePublishedComment();

        var after = await GetAuthorComments();
        after.Select(comment => comment.id).Should().BeEquivalentTo(
            before.Select(comment => comment.id).Append(created.id));
    }

    [Fact]
    public async Task EditComment_UpdatesPreviouslyReadAuthorList()
    {
        var original = await CreatePublishedComment();
        var before = await GetAuthorComments();
        before.Should().Contain(comment => comment.id == original.id && comment.comment == original.comment);

        using var request = CreateRequest(HttpMethod.Put, original.id, AuthorId, "user");
        // a text edit would hide the comment so only the rating shows the list was refreshed
        request.Content = JsonContent.Create(new { original.comment, rating = 5 });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = await GetAuthorComments();
        after.Should().ContainSingle(comment => comment.id == original.id)
            .Which.rating.Should().Be(5);
    }

    [Theory]
    [InlineData(AuthorId, "user")]
    [InlineData(AuthorId, "admin")]
    public async Task DeleteComment_RemovesCommentFromPreviouslyReadAuthorList(string subject, string role)
    {
        var original = await CreatePublishedComment();
        var before = await GetAuthorComments();
        before.Should().Contain(comment => comment.id == original.id);

        using var request = CreateRequest(HttpMethod.Delete, original.id, subject, role);
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = await GetAuthorComments();
        after.Select(comment => comment.id).Should().BeEquivalentTo(
            before.Select(comment => comment.id).Where(id => id != original.id));
    }

    [Fact]
    public async Task RejectedCommentDisappearsFromPublicListsAndReturnsAfterRestore()
    {
        var original = await CreatePublishedComment();
        using var channel = GrpcChannel.ForAddress(_client.BaseAddress!,
            new GrpcChannelOptions { HttpClient = _client });
        var eventComments = new Method<GetEventCommentsRequest, EventCommentsResponse>(
            MethodType.Unary, "users.UserProfile", "GetEventComments",
            Marshallers.Create(message => message.ToByteArray(), GetEventCommentsRequest.Parser.ParseFrom),
            Marshallers.Create(message => message.ToByteArray(), EventCommentsResponse.Parser.ParseFrom));

        await AssertListed(true);
        await Moderate(original.id, reject: true);
        await AssertListed(false);
        await Moderate(original.id, reject: false);
        await AssertListed(true);

        async Task AssertListed(bool visible)
        {
            foreach (var path in new[]
                     {
                         $"ByEventId/{original.event_id}", $"ByUserId/{AuthorId}",
                         $"paginated?event_id={original.event_id}"
                     })
            {
                var comments = await _client.GetFromJsonAsync<List<UserCommentResponceDTO>>($"{CommentsUrl}/{path}");
                Assert.Equal(visible, comments!.Any(comment => comment.id == original.id));
            }

            var grpcResponse = await channel.CreateCallInvoker().AsyncUnaryCall(
                eventComments, null, new CallOptions(), new GetEventCommentsRequest { EventId = original.event_id });
            Assert.Equal(visible, grpcResponse.Comments.Any(comment => comment.Id == original.id));
        }
    }

    [Fact]
    public async Task RejectedCommentCannotBeReadEditedOrDeletedByItsAuthor()
    {
        var original = await CreatePublishedComment();
        await Moderate(original.id, reject: true);

        foreach (var path in new[] { $"{original.id}", $"userInfoByComment/{original.id}" })
        {
            using var anonymousRead = await _client.GetAsync($"{CommentsUrl}/{path}");
            Assert.Equal(HttpStatusCode.NotFound, anonymousRead.StatusCode);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{CommentsUrl}/{path}");
            Authenticate(request, AuthorId, "user");
            using var authorRead = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, authorRead.StatusCode);
        }

        using var edit = CreateRequest(HttpMethod.Put, original.id, AuthorId, "user");
        edit.Content = JsonContent.Create(new { comment = "Should not change", rating = 5 });
        using var editResponse = await _client.SendAsync(edit);
        Assert.Equal(HttpStatusCode.NotFound, editResponse.StatusCode);

        using var delete = CreateRequest(HttpMethod.Delete, original.id, AuthorId, "user");
        using var deleteResponse = await _client.SendAsync(delete);
        Assert.Equal(HttpStatusCode.NotFound, deleteResponse.StatusCode);

        using var adminDelete = CreateRequest(HttpMethod.Delete, original.id, OtherUserId, "admin");
        using var adminDeleteResponse = await _client.SendAsync(adminDelete);
        Assert.Equal(HttpStatusCode.Forbidden, adminDeleteResponse.StatusCode);

        await Moderate(original.id, reject: false);
        var restored = await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{original.id}");
        restored.Should().BeEquivalentTo(original);
        using var authorInfo = await _client.GetAsync($"{CommentsUrl}/userInfoByComment/{original.id}");
        Assert.Equal(HttpStatusCode.OK, authorInfo.StatusCode);
    }

    private async Task Moderate(int id, bool reject)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            reject ? $"{ModerationUrl}/reject" : $"{ModerationUrl}/{id}/restore");
        Authenticate(request, TestAuthHandler.DefaultSub, "admin");
        request.Content = reject
            ? JsonContent.Create(new { items = new[] { new { id, version = 1 } }, reasonCode = "spam" })
            : JsonContent.Create(new { version = 1 });

        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("ByEventId/{0}")]
    [InlineData("ByUserId/" + AuthorId)]
    [InlineData("mine?eventId={0}")]
    public async Task CommentLists_ReturnNewestFirst(string route)
    {
        var eventId = Guid.NewGuid().ToString("N")[..24];
        var older = await CreatePublishedComment("Older comment", eventId);
        var newer = await CreatePublishedComment("Newer comment", eventId);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{CommentsUrl}/{string.Format(route, eventId)}");
        Authenticate(request, AuthorId, "user");

        using var response = await _client.SendAsync(request);
        var comments = await response.Content.ReadFromJsonAsync<List<UserCommentResponceDTO>>();

        comments!.Where(c => c.event_id == eventId).Select(c => c.id).Should().Equal(newer.id, older.id);
    }

    private async Task<List<UserCommentResponceDTO>> GetAuthorComments()
    {
        return (await _client.GetFromJsonAsync<List<UserCommentResponceDTO>>(
            $"{CommentsUrl}/ByUserId/{AuthorId}"))!;
    }

    private async Task<UserCommentResponceDTO> CreatePublishedComment(string text = "Original comment",
        string? eventId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, CommentsUrl);
        Authenticate(request, AuthorId, "user");
        request.Content = JsonContent.Create(new
        {
            event_id = eventId ?? Guid.NewGuid().ToString("N")[..24],
            comment = text,
            rating = 3
        });

        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<UserCommentResponceDTO>())!;

        await _factory.PublishByModelAsync(created.id);
        return (await _client.GetFromJsonAsync<UserCommentResponceDTO>($"{CommentsUrl}/{created.id}"))!;
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, int commentId, string? subject, string? role)
    {
        var request = new HttpRequestMessage(method, $"{CommentsUrl}/{commentId}");
        if (subject is not null)
            Authenticate(request, subject, role ?? string.Empty);

        return request;
    }

    private static void Authenticate(HttpRequestMessage request, string subject, string role)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Sub", subject);
        request.Headers.Add("X-Test-Roles", role);
    }
}
