namespace SocialMedia.Application.DTOs.Meta;

public class PageEventsReportDto
{
    public string PageId { get; set; } = string.Empty;
    public string PageName { get; set; } = string.Empty;
    public string TimeFilter { get; set; } = "upcoming";
    public string Permission { get; set; } = "pages_events";
    public IReadOnlyList<PageEventDto> Events { get; set; } = Array.Empty<PageEventDto>();
}

public class PageEventDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public string? Timezone { get; set; }
    public bool IsCanceled { get; set; }
    public bool? IsOnline { get; set; }
    public string? PlaceName { get; set; }
    public string? CoverUrl { get; set; }
    public string? TicketUri { get; set; }
    public int? AttendingCount { get; set; }
    public int? InterestedCount { get; set; }
}
