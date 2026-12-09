using Backend.Enumerations;

namespace Backend.DTOs.Locations;

/// <summary>
/// Data transfer object representing a voting location.
/// </summary>
public class LocationDto
{
    /// <summary>
    /// The unique identifier for the location.
    /// </summary>
    public Guid LocationGuid { get; set; }

    /// <summary>
    /// The unique identifier of the election this location belongs to.
    /// </summary>
    public Guid ElectionGuid { get; set; }

    /// <summary>
    /// The name of the location.
    /// </summary>
    public string Name { get; set; } = null!;

    /// <summary>
    /// Contact information for the location.
    /// </summary>
    public string? ContactInfo { get; set; }

    /// <summary>
    /// Longitude coordinate of the location.
    /// </summary>
    public string? Longitude { get; set; }

    /// <summary>
    /// Latitude coordinate of the location.
    /// </summary>
    public string? Latitude { get; set; }

    /// <summary>
    /// The current tally status at this location.
    /// </summary>
    public LocationTallyStatus? LocationTallyStatus { get; set; }

    /// <summary>
    /// The sort order for displaying locations.
    /// </summary>
    public int? SortOrder { get; set; }

    /// <summary>
    /// Ballots entered at this location. Every ballot whose LocationGuid is
    /// this location, including non-Ok statuses — the same count Election
    /// Monitor uses. Filled in when the location is read. The stored
    /// Location.BallotsCollected column is not updated on ballot create/delete.
    /// </summary>
    public int? BallotsCollected { get; set; }

    /// <summary>
    /// The type of location: Manual, Online, or Imported.
    /// </summary>
    public LocationType? LocationType { get; set; }
}



