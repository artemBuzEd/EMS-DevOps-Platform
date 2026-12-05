namespace RegistrationService.DTOs;

public sealed record CreateVenueRequest(
    string? Name,
    string? Address,
    string? City,
    string? Country,
    decimal? Latitude,
    decimal? Longitude,
    int? Capacity);
