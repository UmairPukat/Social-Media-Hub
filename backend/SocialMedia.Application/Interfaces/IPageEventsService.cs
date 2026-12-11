using SocialMedia.Application.DTOs.Common;
using SocialMedia.Application.DTOs.Meta;

namespace SocialMedia.Application.Interfaces;

public interface IPageEventsService
{
    /// <summary>
    /// Reads events for the Facebook Page connected in this module.
    /// Graph: GET /{page-id}/events with a Page access token. Permission: pages_events.
    /// </summary>
    Task<ApiResponse<PageEventsReportDto>> GetAsync(
        Guid userId,
        string menuType,
        string? timeFilter,
        CancellationToken cancellationToken = default);
}
