namespace Application.DTOs;

public record AdminEventDto(
    string Id,
    string Title,
    string CategoryName,
    string OrganizerId,
    DateTime StartDate,
    DateTime EndDate,
    string FullLocation,
    DateTime CreatedAt
    );
