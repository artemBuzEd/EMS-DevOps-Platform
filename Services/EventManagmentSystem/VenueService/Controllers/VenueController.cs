using System.Security.Claims;
using EMS.DAL.ADO.NET.Entities;
using EMS.DAL.ADO.NET.Repositories.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using RegistrationService.DTOs;
using RegistrationService.Services;
using VenueService.DTOs;

namespace VenueService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VenueController : ControllerBase
{
    private readonly IUOW _uow;
    private ILogger<VenueController> _logger;

    public VenueController(IUOW uow, ILogger<VenueController> logger)
    {
        _uow = uow;
        _logger = logger;
    }
    [Authorize(Roles = "admin")]
    [HttpGet("admin/overview-counts")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetOverviewCounts(CancellationToken cancellationToken)
    {
        try
        {
            var totalVenues = await _uow.VenueRepository.CountAsync(cancellationToken);
            _uow.Commit();
            _logger.LogInformation("Returned venue overview counts.");
            return Ok(new VenueOverviewCounts(totalVenues));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve venue overview counts.");
            return StatusCode(500);
        }
    }

    [AllowAnonymous]
    [HttpGet("GetAllVenues")]
    public async Task<ActionResult<IEnumerable<Venue>>> GetAllVenues()
    {
        try
        {
            var result = await _uow.VenueRepository.GetAllAsync();
            _uow.Commit();
            _logger.LogInformation("Returned all venues.");
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex.Message + "Transaction FAILED! Something went wrong in GetAllVenues()");
            return StatusCode(500);
        }
    }
    
    
    [AllowAnonymous]
    [HttpGet("GetVenuesById/{id:int}", Name = "GetVenuesById")]
    public async Task<ActionResult<Venue>> GetVenuesByIdAsync(int id)
    {
        try
        {
            var result = await _uow.VenueRepository.GetByIdAsync(id);
            _uow.Commit();
            if (result == null)
            {
                _logger.LogInformation($"Returned null venue. Venue not found with id {id}");
                return NotFound();
            }
            _logger.LogInformation($"Returned Venue with id {id}");
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex.Message + "Venue Transaction FAILED! in GetVenuesByIdAsync(id)");
            return StatusCode(500);
        }
    }
    
    [Authorize(Roles = "organizer,admin")]
    [HttpPost("PostVenue")]
    public async Task<ActionResult> PostVenueAsync([FromBody] CreateVenueRequest? request)
    {
        if (request is null)
            return ValidationProblem(detail: "A venue is required.");

        var venue = new Venue
        {
            name = ValidateAndTrimVenueText(request.Name, nameof(Venue.name), 150),
            address = ValidateAndTrimVenueText(request.Address, nameof(Venue.address), 200),
            city = ValidateAndTrimVenueText(request.City, nameof(Venue.city), 50),
            country = ValidateAndTrimVenueText(request.Country, nameof(Venue.country), 50),
            latitude = request.Latitude,
            longitude = request.Longitude,
            capacity = request.Capacity
        };

        if (request.Latitude is < -90 or > 90)
            ModelState.AddModelError(nameof(Venue.latitude), "Enter a latitude between -90 and 90.");
        if (request.Longitude is < -180 or > 180)
            ModelState.AddModelError(nameof(Venue.longitude), "Enter a longitude between -180 and 180.");
        if (request.Capacity is <= 0)
            ModelState.AddModelError(nameof(Venue.capacity), "Enter a whole number from 1 to 2,147,483,647.");

        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        try
        {
            var createdId = await _uow.VenueRepository.AddAsync(venue);
            var createdVenue = await _uow.VenueRepository.GetByIdAsync(createdId);
            _uow.Commit();
            _logger.LogInformation("Created venue {VenueId} by {ActorId}.", createdId, User.FindFirstValue(ClaimTypes.NameIdentifier));
            return CreatedAtRoute("GetVenuesById", new { id = createdId }, createdVenue);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create venue.");
            return StatusCode(500);
        }
    }

    private string ValidateAndTrimVenueText(string? value, string field, int maxLength)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
            ModelState.AddModelError(field, "This field is required.");
        else if (text.EnumerateRunes().Count() > maxLength)
            ModelState.AddModelError(field, $"Use at most {maxLength} characters.");
        else if (text.Contains('\0'))
            ModelState.AddModelError(field, "Remove the null character.");

        return text;
    }

    [AllowAnonymous]
    [HttpGet("GetVenueByCity/{city}/")]
    public async Task<ActionResult<IEnumerable<Venue>>> GetVenueByCityAsync(string city)
    {
        try
        {
            var result = await _uow.VenueRepository.GetByCityAsync(city);
            _uow.Commit();
            if (result == null)
            {
                _logger.LogInformation($"Returned null venues. Venue not found with city {city}");
                return NotFound();
            }
            else
            {
                _logger.LogInformation($"Returned Venue with city {city}");
                return Ok(result);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"FAILED GET GetVenueByCityAsync(): {ex.Message}");
            return StatusCode(500);
        }
    }
    
    [Authorize(Roles = "admin")]
    [HttpDelete("Delete/{id}")]
    public async Task<ActionResult> DeleteAsync(int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DeleteVenueRequest? request,
        [FromServices] IUpcomingEventsChecker upcomingEventsChecker, CancellationToken cancellationToken)
    {
        var reason = request?.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
            return BadRequest(new { message = "A reason is required to delete a venue." });
        if (reason.Length > 500)
            return BadRequest(new { message = "The reason must be 500 characters or fewer." });

        try
        {
            if (await _uow.VenueRepository.GetByIdAsync(id) is null)
                return NotFound();

            var upcomingEvents = await upcomingEventsChecker.CountByVenueAsync(id, cancellationToken);
            if (upcomingEvents is null or < 0)
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "Couldn’t check whether upcoming events use this venue. Try again.");
            if (upcomingEvents > 0)
                return Conflict(new { upcomingEvents });

            cancellationToken.ThrowIfCancellationRequested();
            if (!await _uow.VenueRepository.DeleteAsync(id))
                return NotFound();

            _uow.Commit();
            _logger.LogInformation("Admin action {Action} by {AdminSubject} for venue {VenueId} with reason {Reason}.",
                "DeleteVenue", User.FindFirstValue(ClaimTypes.NameIdentifier), id, reason);
            return NoContent();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete venue {VenueId}.", id);
            return StatusCode(500);
        }
    }
}
