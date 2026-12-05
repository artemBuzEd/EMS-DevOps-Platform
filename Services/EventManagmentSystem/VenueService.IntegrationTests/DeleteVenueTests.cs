using System.Collections.Concurrent;
using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EMS.DAL.ADO.NET.Entities;
using EMS.DAL.ADO.NET.Repositories.Contracts;
using Moq;
using RegistrationService.Services;

namespace VenueService.IntegrationTests;

public class DeleteVenueTests
{
    private const int VenueId = 3;
    private static readonly string VenuePath = $"/api/Venue/GetVenuesById/{VenueId}";

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"reason":" \t "}""")]
    public async Task VenueRemainsWhenReasonIsMissingOrBlank(string? body)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId,
            body is null ? null : new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.OK, venue.StatusCode);
    }

    [Fact]
    public async Task VenueRemainsWhenReasonExceedsTheLimit()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason = new string('x', 501) }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.OK, venue.StatusCode);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("organizer", HttpStatusCode.Forbidden)]
    public async Task DeleteRequiresAnAdmin(string? role, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole(role);

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason = "Retired venue" }));

        Assert.Equal(expectedStatus, response.StatusCode);
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.OK, venue.StatusCode);
    }

    [Fact]
    public async Task MissingVenueReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId + 1, JsonContent.Create(new { reason = "Retired venue" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task VenueWithUpcomingEventsRemainsAndTheResponseIncludesTheCount()
    {
        using var factory = CreateFactory(upcomingEvents: 3);
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason = "Retired venue" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, body.GetProperty("upcomingEvents").GetInt32());
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.OK, venue.StatusCode);
    }

    [Fact]
    public async Task VenueRemainsWhenEventCatalogIsUnavailable()
    {
        using var factory = CreateFactory(upcomingEvents: null);
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason = "Retired venue" }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.OK, venue.StatusCode);
    }

    [Fact]
    public async Task AdminCanDeleteAnUnusedVenueWithATrimmedReasonAtTheLimit()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");
        var reason = $"  {new string('x', 500)}\t ";

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var venue = await client.GetAsync(VenuePath);
        Assert.Equal(HttpStatusCode.NotFound, venue.StatusCode);
    }

    [Fact]
    public async Task AFailedCommitDoesNotReportASuccessfulDeletion()
    {
        var transaction = new Mock<IDbTransaction>();
        transaction.Setup(t => t.Commit()).Throws(new InvalidOperationException("Commit failed"));
        using var factory = CreateFactory(transaction: transaction.Object);
        using var client = factory.CreateClientForRole("admin");

        using var response = await DeleteVenue(client, VenueId, JsonContent.Create(new { reason = "Retired venue" }));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task OnlyOneConcurrentDeleteReportsSuccess()
    {
        using var factory = CreateFactory(checker: new ConcurrentDeleteChecker());
        using var client = factory.CreateClientForRole("admin");
        var reason = new { reason = "Retired venue" };

        var first = DeleteVenue(client, VenueId, JsonContent.Create(reason));
        var second = DeleteVenue(client, VenueId, JsonContent.Create(reason));

        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound },
            new[] { firstResponse.StatusCode, secondResponse.StatusCode }.Order());
    }

    private static async Task<HttpResponseMessage> DeleteVenue(HttpClient client, int id, HttpContent? body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/Venue/Delete/{id}") { Content = body };
        return await client.SendAsync(request);
    }

    private static VenueServiceFactory CreateFactory(int? upcomingEvents = 0, IDbTransaction? transaction = null,
        IUpcomingEventsChecker? checker = null)
    {
        var venues = new ConcurrentDictionary<int, Venue> { [VenueId] = new Venue { id = VenueId, name = "Concert Hall" } };
        var repository = new Mock<IVenueRepository>(MockBehavior.Strict);
        repository.Setup(repo => repo.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => venues.GetValueOrDefault(id)!);
        repository.Setup(repo => repo.DeleteAsync(It.IsAny<int>())).ReturnsAsync((int id) => venues.TryRemove(id, out _));
        return new VenueServiceFactory(repository.Object, checker ?? new FakeUpcomingEventsChecker(upcomingEvents), transaction);
    }

    private sealed class FakeUpcomingEventsChecker(int? count) : IUpcomingEventsChecker
    {
        public Task<int?> CountByVenueAsync(int venueId, CancellationToken cancellationToken) =>
            Task.FromResult(venueId == VenueId ? count : 0);
    }

    private sealed class ConcurrentDeleteChecker : IUpcomingEventsChecker
    {
        private readonly TaskCompletionSource<int?> _bothChecked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public Task<int?> CountByVenueAsync(int venueId, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 2)
                _bothChecked.SetResult(0);
            return _bothChecked.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
    }
}
