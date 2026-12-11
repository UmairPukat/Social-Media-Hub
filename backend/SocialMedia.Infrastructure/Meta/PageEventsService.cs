using System.Text.Json;
using Microsoft.Extensions.Options;
using SocialMedia.Application.Catalog;
using SocialMedia.Application.DTOs.Common;
using SocialMedia.Application.DTOs.Meta;
using SocialMedia.Application.Interfaces;
using SocialMedia.Application.Meta;
using SocialMedia.Application.Settings;
using SocialMedia.Domain.Enums;
using SocialMedia.Domain.Modules.Common.Entities;

namespace SocialMedia.Infrastructure.Meta;

public class PageEventsService : IPageEventsService
{
    private const string FullFields =
        "id,name,description,start_time,end_time,place,cover,is_canceled,is_online,timezone,ticket_uri,attending_count,interested_count";

    private const string CoreFields =
        "id,name,description,start_time,end_time,place,cover,is_canceled,timezone,ticket_uri";

    private readonly MetaGraphClient _graph;
    private readonly IProcessDataStoreFactory _processData;
    private readonly IFacebookService _facebook;
    private readonly MetaSettings _settings;

    public PageEventsService(
        MetaGraphClient graph,
        IProcessDataStoreFactory processData,
        IFacebookService facebook,
        IOptions<MetaSettings> settings)
    {
        _graph = graph;
        _processData = processData;
        _facebook = facebook;
        _settings = settings.Value;
    }

    public async Task<ApiResponse<PageEventsReportDto>> GetAsync(
        Guid userId,
        string menuType,
        string? timeFilter,
        CancellationToken cancellationToken = default)
    {
        if (!MenuTypes.IsKnown(menuType))
            return ApiResponse<PageEventsReportDto>.Fail("Unknown process menu.");

        var filter = string.Equals(timeFilter, "past", StringComparison.OrdinalIgnoreCase) ? "past" : "upcoming";
        var menu = MenuTypes.Normalize(menuType);
        var store = _processData.ForMenu(menu);
        var facebook = await LoadAccountAsync(store, userId, cancellationToken);
        if (facebook is null)
            return ApiResponse<PageEventsReportDto>.Fail("Connect a Facebook Page in this module to retrieve page events.");

        try
        {
            var (pageId, pageToken) = await MetaPagePublishHelper.ResolveFacebookPublishCredentialsAsync(
                _facebook, facebook.Account, facebook.Profile, facebook.Auth, cancellationToken);
            var version = string.IsNullOrWhiteSpace(_settings.Facebook.GraphApiVersion)
                ? "v21.0"
                : _settings.Facebook.GraphApiVersion.Trim();

            JsonDocument document;
            try
            {
                document = await LoadEventsAsync(version, pageId, pageToken, filter, FullFields, cancellationToken);
            }
            catch (InvalidOperationException ex) when (IsUnknownField(ex))
            {
                document = await LoadEventsAsync(version, pageId, pageToken, filter, CoreFields, cancellationToken);
            }

            using (document)
            {
                var events = ParseEvents(document);
                var report = new PageEventsReportDto
                {
                    PageId = pageId,
                    PageName = facebook.Profile.Name ?? "Facebook Page",
                    TimeFilter = filter,
                    Permission = "page_events",
                    Events = events
                };
                return ApiResponse<PageEventsReportDto>.Ok(report, "Page events loaded.");
            }
        }
        catch (Exception ex)
        {
            return ApiResponse<PageEventsReportDto>.Fail(Explain(ex));
        }
    }

    private Task<JsonDocument> LoadEventsAsync(
        string version,
        string pageId,
        string pageToken,
        string timeFilter,
        string fields,
        CancellationToken cancellationToken)
        => _graph.GetAsync(
            version,
            $"{pageId}/events",
            pageToken,
            cancellationToken,
            ("fields", fields),
            ("time_filter", timeFilter),
            ("limit", "50"));

    private static List<PageEventDto> ParseEvents(JsonDocument document)
    {
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return new List<PageEventDto>();

        var events = new List<PageEventDto>();
        foreach (var item in data.EnumerateArray())
        {
            var id = ReadString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            events.Add(new PageEventDto
            {
                Id = id,
                Name = ReadString(item, "name") ?? "Untitled event",
                Description = ReadString(item, "description"),
                StartTime = ReadString(item, "start_time"),
                EndTime = ReadString(item, "end_time"),
                Timezone = ReadString(item, "timezone"),
                IsCanceled = ReadBool(item, "is_canceled") == true,
                IsOnline = ReadBool(item, "is_online"),
                PlaceName = ReadPlace(item),
                CoverUrl = ReadCover(item),
                TicketUri = ReadString(item, "ticket_uri"),
                AttendingCount = ReadInt(item, "attending_count"),
                InterestedCount = ReadInt(item, "interested_count")
            });
        }

        return events;
    }

    private async Task<ConnectedAccount?> LoadAccountAsync(
        IProcessDataStore store,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var platform = await store.GetPlatformByCodeAsync("facebook", cancellationToken);
        if (platform is null)
            return null;

        var account = await store.GetSocialAccountByUserAndPlatformAsync(userId, platform.Id, cancellationToken);
        if (account is null || account.Status != SocialAccountStatus.Connected)
            return null;

        var auth = ProcessEntityNav.Auth(account) ?? await store.GetSocialAuthByAccountIdAsync(account.Id, cancellationToken);
        var profile = ProcessEntityNav.Profiles(account).FirstOrDefault(item => item.ProfileType == ProfileType.FacebookPage)
            ?? ProcessEntityNav.Profiles(account).FirstOrDefault();
        if (auth is null || profile is null)
            return null;

        return new ConnectedAccount(account, auth, profile);
    }

    private static string? ReadPlace(JsonElement item)
    {
        if (!item.TryGetProperty("place", out var place) || place.ValueKind != JsonValueKind.Object)
            return null;

        var name = ReadString(place, "name");
        if (!string.IsNullOrWhiteSpace(name))
            return name;

        if (place.TryGetProperty("location", out var location) && location.ValueKind == JsonValueKind.Object)
            return FirstNonEmpty(ReadString(location, "city"), ReadString(location, "country"), ReadString(location, "street"));

        return null;
    }

    private static string? ReadCover(JsonElement item)
    {
        if (!item.TryGetProperty("cover", out var cover) || cover.ValueKind != JsonValueKind.Object)
            return null;
        return ReadString(cover, "source");
    }

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static bool? ReadBool(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static int? ReadInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Number)
            return null;
        return value.TryGetInt32(out var number) ? number : null;
    }

    private static bool IsUnknownField(InvalidOperationException ex)
        => ex.Message.Contains("nonexisting field", StringComparison.OrdinalIgnoreCase)
           || ex.Message.Contains("(#100)", StringComparison.Ordinal);

    private static string Explain(Exception ex)
    {
        var graph = ExtractGraphMessage(ex.Message);
        if (graph.Contains("page_events", StringComparison.OrdinalIgnoreCase)
            || graph.Contains("pages_events", StringComparison.OrdinalIgnoreCase)
            || graph.Contains("(#200)", StringComparison.Ordinal)
            || graph.Contains("permission", StringComparison.OrdinalIgnoreCase))
        {
            return "Facebook refused page events. Reconnect Facebook in this module so page_events is granted, then select the page again.";
        }

        return string.IsNullOrWhiteSpace(graph)
            ? "Page events could not be loaded."
            : graph.Length <= 300 ? graph : graph[..297] + "...";
    }

    private static string ExtractGraphMessage(string message)
    {
        var start = message.IndexOf('{');
        if (start < 0)
            return message;
        try
        {
            using var doc = JsonDocument.Parse(message[start..]);
            if (doc.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("message", out var text))
            {
                return text.GetString() ?? message;
            }
        }
        catch (JsonException)
        {
            return message;
        }

        return message;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private sealed record ConnectedAccount(
        SocialAccountEntityBase Account,
        SocialAuthEntityBase Auth,
        SocialProfileEntityBase Profile);
}
