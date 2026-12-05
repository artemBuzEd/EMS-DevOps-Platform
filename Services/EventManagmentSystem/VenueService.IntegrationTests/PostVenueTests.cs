using System.Net;
using System.Net.Http.Json;
using EMS.DAL.ADO.NET.Entities;
using EMS.DAL.ADO.NET.Repositories.Contracts;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace VenueService.IntegrationTests;

public class PostVenueTests
{
    private const string PostPath = "/api/Venue/PostVenue";
    private const string ListPath = "/api/Venue/GetAllVenues";

    [Theory]
    [InlineData("name", " \t ")]
    [InlineData("address", " \t ")]
    [InlineData("city", " \t ")]
    [InlineData("country", " \t ")]
    [InlineData("name", null)]
    [InlineData("address", null)]
    [InlineData("city", null)]
    [InlineData("country", null)]
    public async Task BlankTextIsRejectedWithoutSaving(string field, string? value)
    {
        var body = ValidVenue();
        body[field] = value;

        await AssertRejectedWithoutSaving(body, field);
    }

    [Theory]
    [InlineData("name", 150)]
    [InlineData("address", 200)]
    [InlineData("city", 50)]
    [InlineData("country", 50)]
    public async Task TextOverTheColumnLimitIsRejectedWithoutSaving(string field, int maxLength)
    {
        var body = ValidVenue();
        body[field] = new string('x', maxLength + 1);

        await AssertRejectedWithoutSaving(body, field);
    }

    [Theory]
    [InlineData("latitude", -90.00001)]
    [InlineData("latitude", 90.00001)]
    [InlineData("longitude", -180.00001)]
    [InlineData("longitude", 180.00001)]
    [InlineData("capacity", 0)]
    [InlineData("capacity", -1)]
    [InlineData("name", "Hall\0Annex")]
    public async Task ValuesOutsideTheVenueRulesAreRejectedWithoutSaving(string field, object value)
    {
        var body = ValidVenue();
        body[field] = value;

        await AssertRejectedWithoutSaving(body, field);
    }

    [Theory]
    [InlineData("latitude")]
    [InlineData("longitude")]
    public async Task MissingCoordinatesAreSavedAsNull(string field)
    {
        var body = ValidVenue();
        body.Remove(field);
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await client.PostAsJsonAsync(PostPath, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await client.GetFromJsonAsync<Venue>(response.Headers.Location!);
        Assert.Null(field == "latitude" ? saved!.latitude : saved!.longitude);
    }

    [Theory]
    [InlineData("capacity", 3.5)]
    [InlineData("capacity", 2147483648L)]
    [InlineData("capacity", "")]
    [InlineData("latitude", "north")]
    [InlineData("longitude", "east")]
    [InlineData("nAmE", 42)]
    public async Task JsonTypeErrorsUseTheFieldName(string field, object value)
    {
        var body = ValidVenue();
        body.Remove(field.ToLowerInvariant());
        body[field] = value;

        await AssertRejectedWithoutSaving(body, field.ToLowerInvariant());
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("user", HttpStatusCode.Forbidden)]
    public async Task CreateRequiresAnOrganizerOrAdmin(string? role, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole(role);

        using var response = await client.PostAsJsonAsync(PostPath, ValidVenue());

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<Venue[]>(ListPath))!);
    }

    [Theory]
    [InlineData("organizer", -90, -180, null)]
    [InlineData("admin", 90, 180, 1)]
    [InlineData("admin", 0, 0, int.MaxValue)]
    public async Task OrganizerAndAdminCanCreateVenuesAtTheLimits(string role, int latitude, int longitude, int? capacity)
    {
        var name = string.Concat(Enumerable.Repeat("🎭", 150));
        var address = new string('a', 200);
        var city = new string('c', 50);
        var country = new string('x', 50);
        var body = new
        {
            name = $"  {name} ",
            address = $" {address}\t",
            city = $" {city} ",
            country = $" {country} ",
            latitude,
            longitude,
            capacity
        };
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole(role);

        using var response = await client.PostAsJsonAsync(PostPath, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<Venue>())!;
        Assert.True(created.id > 0);
        Assert.Equal(name, created.name);
        Assert.Equal(address, created.address);
        Assert.Equal(city, created.city);
        Assert.Equal(country, created.country);
        Assert.Equal(latitude, created.latitude);
        Assert.Equal(longitude, created.longitude);
        Assert.Equal(capacity, created.capacity);
        var saved = await client.GetFromJsonAsync<Venue>(response.Headers.Location!);
        Assert.Equal(created.id, saved!.id);
        Assert.Equal(name, saved.name);
        Assert.Equal(created.id, Assert.Single((await client.GetFromJsonAsync<Venue[]>(ListPath))!).id);
    }

    [Fact]
    public async Task OmittedCapacityIsSavedAsNull()
    {
        var body = ValidVenue();
        body.Remove("capacity");
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await client.PostAsJsonAsync(PostPath, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await client.GetFromJsonAsync<Venue>(response.Headers.Location!);
        Assert.Null(saved!.capacity);
    }

    private static async Task AssertRejectedWithoutSaving(Dictionary<string, object?> body, string field)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        using var response = await client.PostAsJsonAsync(PostPath, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(400, problem!.Status);
        var error = Assert.Single(problem.Errors);
        Assert.Equal(field, error.Key);
        Assert.NotEmpty(error.Value);
        Assert.All(error.Value, message => Assert.False(string.IsNullOrWhiteSpace(message)));
        Assert.Empty((await client.GetFromJsonAsync<Venue[]>(ListPath))!);
    }

    private static Dictionary<string, object?> ValidVenue() => new()
    {
        ["name"] = "Concert Hall",
        ["address"] = "42 Market Street",
        ["city"] = "Kyiv",
        ["country"] = "Ukraine",
        ["latitude"] = 50.4452m,
        ["longitude"] = 30.46965m,
        ["capacity"] = 500
    };

    private static VenueServiceFactory CreateFactory()
    {
        var venues = new Dictionary<int, Venue>();
        var repository = new Mock<IVenueRepository>(MockBehavior.Strict);
        repository.Setup(repo => repo.AddAsync(It.IsAny<Venue>())).ReturnsAsync((Venue venue) =>
        {
            venue.id = venues.Count + 1;
            venues.Add(venue.id, venue);
            return venue.id;
        });
        repository.Setup(repo => repo.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => venues.GetValueOrDefault(id)!);
        repository.Setup(repo => repo.GetAllAsync()).ReturnsAsync(() => venues.Values.ToArray());
        return new VenueServiceFactory(repository.Object);
    }
}
