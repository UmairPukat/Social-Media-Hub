using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocialMedia.Application.DTOs.Inbox;
using SocialMedia.Application.DTOs.Meta;
using SocialMedia.Application.Interfaces;
using SocialMedia.Application.Meta;
using SocialMedia.Application.Settings;
using SocialMedia.Domain.Enums;
using SocialMedia.Domain.Modules.Common.Entities;

namespace SocialMedia.Infrastructure.Meta;

/// <summary>
/// Facebook Graph API. OAuth auth URLs are built on the frontend.
/// </summary>
public class FacebookService : IFacebookService
{
    private readonly MetaGraphClient _graph;
    private readonly FacebookSettings _settings;
    private readonly IProcessDataStoreFactory _processData;
    private IProcessDataStore? _store;
    private string _menuType = string.Empty;
    private readonly IInboxRealtimeNotifier _inboxRealtime;
    private readonly IMetaLeadsService _leads;
    private readonly ILogger<FacebookService> _logger;

    public FacebookService(
        MetaGraphClient graph,
        IOptions<MetaSettings> options,
        IProcessDataStoreFactory processData,
        IInboxRealtimeNotifier inboxRealtime,
        IMetaLeadsService leads,
        ILogger<FacebookService> logger)
    {
        _graph = graph;
        _settings = options.Value.Facebook;
        _processData = processData;
        _inboxRealtime = inboxRealtime;
        _leads = leads;
        _logger = logger;
    }

    public async Task<OAuthTokenResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken cancellationToken = default)
    {
        using var shortLived = await _graph.GetAsync(
            _settings.GraphApiVersion, "oauth/access_token", string.Empty, cancellationToken,
            ("client_id", _settings.AppId),
            ("client_secret", _settings.AppSecret),
            ("redirect_uri", redirectUri),
            ("code", code));

        var shortToken = shortLived.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Meta did not return an access token.");

        // Upgrade to a long-lived user token when possible.
        try
        {
            using var longLived = await _graph.GetAsync(
                _settings.GraphApiVersion, "oauth/access_token", string.Empty, cancellationToken,
                ("grant_type", "fb_exchange_token"),
                ("client_id", _settings.AppId),
                ("client_secret", _settings.AppSecret),
                ("fb_exchange_token", shortToken));

            return ParseToken(longLived.RootElement);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Long-lived token exchange failed; using short-lived token.");
            return ParseToken(shortLived.RootElement);
        }
    }

    public async Task<(string Id, string Name)> GetMeAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        using var doc = await _graph.GetAsync(
            _settings.GraphApiVersion, "me", accessToken, cancellationToken,
            ("fields", "id,name"));

        var id = doc.RootElement.GetProperty("id").GetString() ?? string.Empty;
        var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "Facebook User" : "Facebook User";
        return (id, name);
    }

    private static OAuthTokenResult ParseToken(JsonElement root)
    {
        var token = root.GetProperty("access_token").GetString() ?? string.Empty;
        DateTime? expires = null;
        if (root.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out var seconds))
            expires = DateTime.UtcNow.AddSeconds(seconds);

        return new OAuthTokenResult
        {
            AccessToken = token,
            ExpiresAt = expires,
            TokenType = root.TryGetProperty("token_type", out var tt) ? tt.GetString() : null
        };
    }

    public async Task<IReadOnlyList<SocialProfileDraft>> DiscoverProfilesAsync(string userAccessToken, CancellationToken cancellationToken = default)
    {
        using var pagesDoc = await _graph.GetAsync(
            _settings.GraphApiVersion, "me/accounts", userAccessToken, cancellationToken,
            ("fields", "id,name,access_token,picture"));

        var list = new List<SocialProfileDraft>();
        if (!pagesDoc.RootElement.TryGetProperty("data", out var data))
            return list;

        foreach (var page in data.EnumerateArray())
        {
            list.Add(new SocialProfileDraft
            {
                ExternalProfileId = page.GetProperty("id").GetString() ?? string.Empty,
                Name = page.TryGetProperty("name", out var n) ? n.GetString() ?? "Facebook Page" : "Facebook Page",
                ProfileType = "FacebookPage",
                PageAccessToken = page.TryGetProperty("access_token", out var t) ? t.GetString() : null
            });
        }

        return list;
    }

    public Task<IReadOnlyList<MetaPageInfo>> ListPagesAsync(
        string userAccessToken,
        CancellationToken cancellationToken = default,
        string? graphApiVersion = null,
        string? appAccessToken = null)
    {
        var version = FirstNonEmpty(graphApiVersion, _settings.GraphApiVersion, "v21.0");
        return _graph.ListPagesAsync(version, userAccessToken, cancellationToken, appAccessToken);
    }

    /// <summary>Subscribe the selected page to feed and messaging webhook fields.</summary>
    public Task SubscribePageWebhooksAsync(string pageId, string pageAccessToken, CancellationToken cancellationToken = default)
        => _graph.SubscribePageAsync(
            _settings.GraphApiVersion, pageId, pageAccessToken, MetaGraphClient.PageSubscribedFields, cancellationToken);

    public Task UnsubscribePageWebhooksAsync(string pageId, string pageAccessToken, CancellationToken cancellationToken = default)
        => _graph.UnsubscribePageAsync(_settings.GraphApiVersion, pageId, pageAccessToken, cancellationToken);

    public Task<IReadOnlyList<string>> GetSubscribedFieldsAsync(string pageId, string pageAccessToken, CancellationToken cancellationToken = default)
        => _graph.GetPageSubscribedFieldsAsync(_settings.GraphApiVersion, pageId, pageAccessToken, cancellationToken);

    public async Task<PostDto> CreatePostAsync(
        MetaCallContext context,
        string content,
        string? mediaUrl,
        Stream? mediaStream = null,
        string? mediaFileName = null,
        string? mediaContentType = null,
        CancellationToken cancellationToken = default)
    {
        if (mediaStream is not null)
        {
            var isVideo = IsVideoMedia(mediaContentType, mediaFileName);
            var path = isVideo ? $"{context.ProfileExternalId}/videos" : $"{context.ProfileExternalId}/photos";
            using var multipart = new MultipartFormDataContent();
            var streamContent = new StreamContent(mediaStream);
            if (!string.IsNullOrWhiteSpace(mediaContentType))
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(mediaContentType);
            multipart.Add(streamContent, "source", mediaFileName ?? (isVideo ? "video.mp4" : "photo.jpg"));

            if (isVideo)
            {
                if (!string.IsNullOrWhiteSpace(content))
                    multipart.Add(new StringContent(content), "description");
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(content))
                    multipart.Add(new StringContent(content), "message");
                multipart.Add(new StringContent("true"), "published");
            }

            using var doc = await _graph.PostMultipartAsync(
                _settings.GraphApiVersion, path, context.AccessToken, multipart, cancellationToken);
            return new PostDto
            {
                Id = doc.RootElement.GetProperty("id").GetString() ?? string.Empty,
                Message = content,
                CreatedTime = DateTime.UtcNow
            };
        }

        var fields = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(content))
            fields["message"] = content;

        if (!string.IsNullOrWhiteSpace(mediaUrl))
        {
            if (IsVideoMedia(null, mediaUrl))
            {
                fields["file_url"] = mediaUrl;
                if (!string.IsNullOrWhiteSpace(content))
                    fields["description"] = content;
                using var videoDoc = await _graph.PostAsync(
                    _settings.GraphApiVersion, $"{context.ProfileExternalId}/videos", context.AccessToken, fields, cancellationToken);
                return new PostDto
                {
                    Id = videoDoc.RootElement.GetProperty("id").GetString() ?? string.Empty,
                    Message = content,
                    CreatedTime = DateTime.UtcNow
                };
            }

            fields["url"] = mediaUrl;
            using var photoDoc = await _graph.PostAsync(
                _settings.GraphApiVersion, $"{context.ProfileExternalId}/photos", context.AccessToken, fields, cancellationToken);
            return new PostDto
            {
                Id = photoDoc.RootElement.GetProperty("id").GetString() ?? string.Empty,
                Message = content,
                CreatedTime = DateTime.UtcNow
            };
        }

        if (fields.Count == 0)
            throw new InvalidOperationException("Facebook posts require text or media.");

        using var docFeed = await _graph.PostAsync(
            _settings.GraphApiVersion, $"{context.ProfileExternalId}/feed", context.AccessToken, fields, cancellationToken);
        return new PostDto
        {
            Id = docFeed.RootElement.GetProperty("id").GetString() ?? string.Empty,
            Message = content,
            CreatedTime = DateTime.UtcNow
        };
    }

    public async Task<string> UploadUnpublishedPhotoUrlAsync(
        string pageId,
        string pageAccessToken,
        Stream mediaStream,
        string mediaFileName,
        string? mediaContentType,
        CancellationToken cancellationToken = default)
    {
        using var multipart = new MultipartFormDataContent();
        var streamContent = new StreamContent(mediaStream);
        if (!string.IsNullOrWhiteSpace(mediaContentType))
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(mediaContentType);
        multipart.Add(streamContent, "source", mediaFileName);
        multipart.Add(new StringContent("false"), "published");

        using var uploadDoc = await _graph.PostMultipartAsync(
            _settings.GraphApiVersion, $"{pageId}/photos", pageAccessToken, multipart, cancellationToken);
        var photoId = uploadDoc.RootElement.GetProperty("id").GetString()
            ?? throw new InvalidOperationException("Facebook did not return a photo id.");

        using var photoDoc = await _graph.GetAsync(
            _settings.GraphApiVersion, photoId, pageAccessToken, cancellationToken, ("fields", "images"));
        if (!photoDoc.RootElement.TryGetProperty("images", out var images))
            throw new InvalidOperationException("Facebook did not return photo images.");

        foreach (var image in images.EnumerateArray())
        {
            if (image.TryGetProperty("source", out var source))
            {
                var url = source.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                    return url;
            }
        }

        throw new InvalidOperationException("Facebook did not return a public photo URL.");
    }

    private static bool IsVideoMedia(string? contentType, string? nameOrUrl)
    {
        if (!string.IsNullOrWhiteSpace(contentType) && contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            return true;

        var value = (nameOrUrl ?? string.Empty).ToLowerInvariant();
        return value.EndsWith(".mp4") || value.EndsWith(".mov") || value.EndsWith(".webm") || value.EndsWith(".mkv");
    }

    public async Task<IReadOnlyList<PostDto>> GetPostsAsync(MetaCallContext context, CancellationToken cancellationToken = default)
    {
        using var doc = await _graph.GetAsync(_settings.GraphApiVersion, $"{context.ProfileExternalId}/feed", context.AccessToken, cancellationToken,
            ("fields", "id,message,permalink_url,created_time"), ("limit", "25"));
        return ParsePosts(doc);
    }

    public async Task<RemotePostSnapshot?> GetPostSnapshotAsync(string pageAccessToken, string postId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pageAccessToken) || string.IsNullOrWhiteSpace(postId))
            return null;

        using var doc = await _graph.GetAsync(_settings.GraphApiVersion, postId, pageAccessToken, cancellationToken,
            ("fields", "id,message,story,permalink_url,created_time,full_picture,attachments{media_type,media{image{src},source},subattachments{data{media{image{src},source}}}},shares,likes.summary(true),comments.summary(true)"));

        var root = doc.RootElement;
        var attachment = ReadFacebookAttachment(root);
        return new RemotePostSnapshot
        {
            ExternalId = root.TryGetProperty("id", out var id) ? id.GetString() ?? postId : postId,
            Text = FirstNonEmpty(
                root.TryGetProperty("message", out var message) ? message.GetString() : null,
                root.TryGetProperty("story", out var story) ? story.GetString() : null),
            Permalink = root.TryGetProperty("permalink_url", out var permalink) ? permalink.GetString() : null,
            MediaUrl = FirstNonEmpty(
                root.TryGetProperty("full_picture", out var picture) ? picture.GetString() : null,
                attachment.ImageUrl,
                attachment.SourceUrl),
            ThumbnailUrl = attachment.ImageUrl,
            IsVideo = attachment.IsVideo,
            LikeCount = ReadSummaryCount(root, "likes"),
            CommentCount = ReadSummaryCount(root, "comments"),
            ShareCount = root.TryGetProperty("shares", out var shares) &&
                         shares.TryGetProperty("count", out var shareCount) &&
                         shareCount.TryGetInt32(out var shareValue)
                ? shareValue
                : 0,
            CreatedTime = root.TryGetProperty("created_time", out var created) &&
                          DateTime.TryParse(created.GetString(), out var createdAt)
                ? createdAt.ToUniversalTime()
                : null
        };
    }

    private static (string? ImageUrl, string? SourceUrl, bool IsVideo) ReadFacebookAttachment(JsonElement root)
    {
        if (!root.TryGetProperty("attachments", out var attachments)
            || !attachments.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Array)
            return (null, null, false);

        foreach (var item in data.EnumerateArray())
        {
            var parsed = ReadFacebookMediaNode(item);
            if (parsed.ImageUrl is not null || parsed.SourceUrl is not null)
                return parsed;

            if (!item.TryGetProperty("subattachments", out var sub)
                || !sub.TryGetProperty("data", out var subData)
                || subData.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var child in subData.EnumerateArray())
            {
                parsed = ReadFacebookMediaNode(child);
                if (parsed.ImageUrl is not null || parsed.SourceUrl is not null)
                    return parsed;
            }
        }

        return (null, null, false);
    }

    private static (string? ImageUrl, string? SourceUrl, bool IsVideo) ReadFacebookMediaNode(JsonElement item)
    {
        var type = item.TryGetProperty("media_type", out var mediaType) ? mediaType.GetString() : null;
        var isVideo = string.Equals(type, "video", StringComparison.OrdinalIgnoreCase);
        if (!item.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Object)
            return (null, null, isVideo);

        var imageUrl = media.TryGetProperty("image", out var image)
                       && image.TryGetProperty("src", out var src)
            ? src.GetString()
            : null;
        var sourceUrl = media.TryGetProperty("source", out var source) ? source.GetString() : null;
        return (imageUrl, sourceUrl, isVideo);
    }

    private static int ReadSummaryCount(JsonElement root, string edge)
        => root.TryGetProperty(edge, out var element) &&
           element.TryGetProperty("summary", out var summary) &&
           summary.TryGetProperty("total_count", out var total) &&
           total.TryGetInt32(out var count)
            ? count
            : 0;

    public async Task<RemoteCommentSnapshot?> GetCommentSnapshotAsync(string accessToken, string commentId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(commentId))
            return null;

        using var doc = await _graph.GetAsync(_settings.GraphApiVersion, commentId, accessToken, cancellationToken,
            ("fields", "id,message,from,created_time,parent,post,like_count,comment_count"));

        var root = doc.RootElement;
        string? authorId = null;
        string? authorName = null;
        if (root.TryGetProperty("from", out var from))
        {
            authorId = from.TryGetProperty("id", out var fromId) ? fromId.ToString() : null;
            authorName = from.TryGetProperty("name", out var fromName) ? fromName.GetString() : null;
        }

        return new RemoteCommentSnapshot
        {
            ExternalId = root.TryGetProperty("id", out var id) ? id.GetString() ?? commentId : commentId,
            Message = root.TryGetProperty("message", out var message) ? message.GetString() : null,
            PostExternalId = root.TryGetProperty("post", out var post) && post.TryGetProperty("id", out var postId)
                ? postId.ToString()
                : null,
            ParentExternalId = root.TryGetProperty("parent", out var parent) && parent.TryGetProperty("id", out var parentId)
                ? parentId.ToString()
                : null,
            AuthorId = authorId,
            AuthorName = authorName,
            LikeCount = root.TryGetProperty("like_count", out var likes) && likes.TryGetInt32(out var likeCount) ? likeCount : 0,
            CreatedTime = root.TryGetProperty("created_time", out var created) &&
                          DateTime.TryParse(created.GetString(), out var createdAt)
                ? createdAt.ToUniversalTime()
                : null
        };
    }

    public async Task<IReadOnlyList<CommentDto>> GetCommentsAsync(MetaCallContext context, string postId, CancellationToken cancellationToken = default)
    {
        using var doc = await _graph.GetAsync(_settings.GraphApiVersion, $"{postId}/comments", context.AccessToken, cancellationToken,
            ("fields", "id,message,from,created_time,is_hidden"), ("limit", "50"));
        return ParseComments(doc);
    }

    public async Task<string?> ReplyCommentAsync(MetaCallContext context, string commentId, string message, CancellationToken cancellationToken = default)
    {
        var targets = await ResolveCommentReplyIdsAsync(context, commentId, cancellationToken);
        Exception? lastError = null;
        for (var index = 0; index < targets.Count; index++)
        {
            try
            {
                using var doc = await _graph.PostAsync(
                    _settings.GraphApiVersion,
                    $"{targets[index]}/comments",
                    context.AccessToken,
                    new Dictionary<string, string> { ["message"] = message },
                    cancellationToken);
                return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
            }
            catch (InvalidOperationException ex) when (index < targets.Count - 1 && IsRetryableCommentReply(ex))
            {
                lastError = ex;
            }
        }

        if (lastError is not null)
            throw lastError;

        throw new InvalidOperationException("Facebook did not accept the comment reply.");
    }

    public async Task<string?> GetPostPictureUrlAsync(string pageAccessToken, string postId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pageAccessToken) || string.IsNullOrWhiteSpace(postId))
            return null;

        using var doc = await _graph.GetAsync(
            _settings.GraphApiVersion,
            $"{postId}/picture",
            pageAccessToken,
            cancellationToken,
            ("redirect", "false"),
            ("type", "full"));

        if (!doc.RootElement.TryGetProperty("data", out var data))
            return null;

        return data.TryGetProperty("url", out var url) ? url.GetString() : null;
    }

    public async Task<FacebookInboxUserProfileDto> GetUserProfileForBusinessAsync(
        string pageAccessToken,
        string facebookUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pageAccessToken))
            throw new InvalidOperationException("No Facebook page access token is available. Reconnect Facebook and select the page again.");
        if (string.IsNullOrWhiteSpace(facebookUserId))
            throw new InvalidOperationException("Facebook user id is required.");

        var psid = facebookUserId.Trim();

        // Core profile: exactly GET /{psid}?fields=id,name,first_name,last_name,profile_pic.
        // profile_pic is the 1024px image; picture is only ~50px, so it is a fallback.
        FacebookInboxUserProfileDto profile;
        using (var document = await _graph.GetAsync(
                   _settings.GraphApiVersion,
                   psid,
                   pageAccessToken,
                   cancellationToken,
                   ("fields", "id,name,first_name,last_name,profile_pic")))
        {
            var root = document.RootElement;
            var profilePic = ReadString(root, "profile_pic");
            profile = new FacebookInboxUserProfileDto
            {
                Id = ReadString(root, "id") ?? psid,
                Name = ReadString(root, "name"),
                FirstName = ReadString(root, "first_name"),
                LastName = ReadString(root, "last_name"),
                ProfilePic = profilePic,
                PictureUrl = profilePic
            };
        }

        // Optional extras: a failure here (permissions, field not available) must not hide the profile.
        var extraFields = string.IsNullOrWhiteSpace(profile.ProfilePic)
            ? "picture.type(large),ids_for_business"
            : "ids_for_business";
        try
        {
            using var extras = await _graph.GetAsync(
                _settings.GraphApiVersion,
                psid,
                pageAccessToken,
                cancellationToken,
                ("fields", extraFields));
            profile.IdsForBusiness = ReadIdsForBusiness(extras.RootElement);
            if (string.IsNullOrWhiteSpace(profile.PictureUrl))
                profile.PictureUrl = ReadPictureUrl(extras.RootElement);
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogInformation(ex, "Optional Facebook profile fields ({Fields}) unavailable for {Psid}", extraFields, psid);
        }

        return profile;
    }

    public async Task<FacebookInboxUserProfileDto> GetCommentAuthorProfileAsync(
        string pageAccessToken,
        string commentExternalId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pageAccessToken))
            throw new InvalidOperationException("No Facebook page access token is available. Reconnect Facebook and select the page again.");
        if (string.IsNullOrWhiteSpace(commentExternalId))
            throw new InvalidOperationException("Facebook comment id is required.");

        JsonDocument document;
        try
        {
            document = await _graph.GetAsync(
                _settings.GraphApiVersion,
                commentExternalId.Trim(),
                pageAccessToken,
                cancellationToken,
                ("fields", "from{id,name,picture}"));
        }
        catch (InvalidOperationException)
        {
            // Some commenters do not expose picture through the comment edge; id and name still come back.
            document = await _graph.GetAsync(
                _settings.GraphApiVersion,
                commentExternalId.Trim(),
                pageAccessToken,
                cancellationToken,
                ("fields", "from"));
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("from", out var from) || from.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Facebook did not return the comment author.");

            var picture = ReadPictureUrl(from);
            return new FacebookInboxUserProfileDto
            {
                Id = ReadString(from, "id") ?? string.Empty,
                Name = ReadString(from, "name"),
                PictureUrl = picture,
                ProfilePic = picture
            };
        }
    }

    private static string? ReadPictureUrl(JsonElement root)
    {
        if (!root.TryGetProperty("picture", out var picture))
            return null;
        if (picture.ValueKind == JsonValueKind.String)
            return picture.GetString();
        if (picture.ValueKind == JsonValueKind.Object
            && picture.TryGetProperty("data", out var data)
            && data.TryGetProperty("url", out var url))
        {
            return url.GetString();
        }

        return null;
    }

    private static IReadOnlyList<FacebookBusinessAppIdDto> ReadIdsForBusiness(JsonElement root)
    {
        if (!root.TryGetProperty("ids_for_business", out var edge))
            return Array.Empty<FacebookBusinessAppIdDto>();

        var list = edge.ValueKind == JsonValueKind.Object && edge.TryGetProperty("data", out var data)
            ? data
            : edge;
        if (list.ValueKind != JsonValueKind.Array)
            return Array.Empty<FacebookBusinessAppIdDto>();

        var items = new List<FacebookBusinessAppIdDto>();
        foreach (var item in list.EnumerateArray())
        {
            var id = ReadString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            string? appId = null;
            string? appName = null;
            if (item.TryGetProperty("app", out var app) && app.ValueKind == JsonValueKind.Object)
            {
                appId = ReadString(app, "id");
                appName = ReadString(app, "name");
            }

            items.Add(new FacebookBusinessAppIdDto
            {
                Id = id,
                AppId = appId,
                AppName = appName
            });
        }

        return items;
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

    private async Task<List<string>> ResolveCommentReplyIdsAsync(
        MetaCallContext context,
        string commentId,
        CancellationToken cancellationToken)
    {
        var targets = new List<string>();
        void Add(string? value)
        {
            var id = value?.Trim();
            if (!string.IsNullOrWhiteSpace(id) && !targets.Contains(id, StringComparer.Ordinal))
                targets.Add(id);
        }

        Add(commentId);
        var pageId = FirstNonEmpty(context.PageExternalId, context.ProfileExternalId);
        if (!string.IsNullOrWhiteSpace(pageId))
        {
            var shortId = commentId.Contains('_', StringComparison.Ordinal)
                ? commentId[(commentId.LastIndexOf('_') + 1)..]
                : commentId;
            if (!string.IsNullOrWhiteSpace(shortId))
                Add($"{pageId}_{shortId}");
        }

        var canonical = new List<string>();
        foreach (var candidate in targets.ToList())
        {
            try
            {
                using var doc = await _graph.GetAsync(
                    _settings.GraphApiVersion,
                    candidate,
                    context.AccessToken,
                    cancellationToken,
                    ("fields", "id"));
                if (doc.RootElement.TryGetProperty("id", out var idElement))
                    AddUnique(canonical, idElement.GetString());
            }
            catch
            {
                // A webhook comment id is often only the second half. The next shape may resolve.
            }
        }

        var ordered = new List<string>();
        foreach (var id in canonical)
            AddUnique(ordered, id);
        foreach (var id in targets)
            AddUnique(ordered, id);
        return ordered;
    }

    private static void AddUnique(List<string> ids, string? value)
    {
        var id = value?.Trim();
        if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id, StringComparer.Ordinal))
            ids.Add(id);
    }

    private static bool IsRetryableCommentReply(Exception ex)
    {
        var text = ex.Message ?? string.Empty;
        return text.Contains("(#200)", StringComparison.OrdinalIgnoreCase)
            || text.Contains("(#100)", StringComparison.OrdinalIgnoreCase)
            || text.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Permissions error", StringComparison.OrdinalIgnoreCase);
    }

    public async Task HideCommentAsync(MetaCallContext context, string commentId, bool hide, CancellationToken cancellationToken = default)
    {
        using var _ = await _graph.PostAsync(_settings.GraphApiVersion, commentId, context.AccessToken,
            new Dictionary<string, string> { ["is_hidden"] = hide ? "true" : "false" }, cancellationToken);
    }

    public Task DeleteCommentAsync(MetaCallContext context, string commentId, CancellationToken cancellationToken = default)
        => _graph.DeleteAsync(_settings.GraphApiVersion, commentId, context.AccessToken, cancellationToken);

    public async Task<string?> SendMessageAsync(MetaCallContext context, string recipientId, string message, string? replyToMid = null, CancellationToken cancellationToken = default)
    {
        var pageId = !string.IsNullOrWhiteSpace(context.PageExternalId)
            ? context.PageExternalId
            : context.ProfileExternalId;
        object payload = string.IsNullOrWhiteSpace(replyToMid)
            ? new { recipient = new { id = recipientId }, messaging_type = "RESPONSE", message = new { text = message } }
            : new
            {
                recipient = new { id = recipientId },
                messaging_type = "RESPONSE",
                message = new { text = message },
                reply_to = new { mid = replyToMid }
            };
        using var doc = await _graph.PostJsonAsync(_settings.GraphApiVersion, $"{pageId}/messages", context.AccessToken, payload, cancellationToken);
        return TryReadMessageId(doc.RootElement);
    }

    public Task DeleteMessageAsync(MetaCallContext context, string messageId, CancellationToken cancellationToken = default)
        => _graph.DeleteAsync(_settings.GraphApiVersion, messageId, context.AccessToken, cancellationToken);

    /// <summary>
    /// Page webhooks: <c>changes[field=feed]</c> carries posts, comments, and reactions;
    /// <c>messaging[]</c> carries Messenger threads. Rows are persisted, then pushed to the
    /// connected Angular client over SignalR.
    /// </summary>
    public async Task<WebhookProcessResult> ProcessWebhookPayloadAsync(
        WebhookEventEntityBase webhookEvent,
        string menuType,
        CancellationToken cancellationToken = default)
    {
        _store = _processData.ForMenu(menuType);
        _menuType = menuType;
        var result = new WebhookProcessResult();
        try
        {
            using var doc = JsonDocument.Parse(webhookEvent.PayloadJson);
            if (!doc.RootElement.TryGetProperty("entry", out _))
            {
                result.Skip("Payload has no 'entry' array — not a Meta page webhook delivery.");
                return result;
            }

            foreach (var entry in MetaWebhookPayloadNormalizer.EnumerateEntries(doc.RootElement))
            {
                var pageId = entry.TryGetProperty("id", out var idElement) ? idElement.ToString() : null;

                var profile = await MetaWebhookEntryHelper.ResolveProfileForEntryAsync(
                    _store, entry, result, cancellationToken);
                if (profile is null)
                    continue;

                var account = await _store.GetSocialAccountByIdAsync(profile.SocialAccountId, cancellationToken);
                if (account is null)
                {
                    result.Skip($"Page '{pageId ?? profile.ExternalProfileId}' has no owning account.");
                    continue;
                }

                if (!WebhookProfileGuard.CanProcess(profile, account, _menuType, result))
                    continue;

                var platform = await _store.GetPlatformByIdAsync(account.PlatformId, cancellationToken);
                if (InstagramConnectionResolver.IsInstagramPlatform(platform?.Code)
                    || profile.ProfileType is ProfileType.InstagramLogin or ProfileType.InstagramBusiness)
                {
                    result.Skip("Instagram deliveries use the Instagram or Instagram Login card token.");
                    continue;
                }

                await ProcessChangesAsync(profile, account, entry, result, cancellationToken);

                foreach (var messaging in MetaWebhookEntryHelper.EnumerateMessageArrays(entry))
                    await ProcessMessagesAsync(profile, account, messaging, result, cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Facebook webhook processing failed for {Id}", webhookEvent.Id);
            throw;
        }
        finally
        {
            _store = null;
            _menuType = string.Empty;
        }
    }

    private async Task ProcessChangesAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        JsonElement entry,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        foreach (var change in MetaWebhookPayloadNormalizer.EnumerateChanges(entry))
        {
            var field = change.TryGetProperty("field", out var fieldElement) ? fieldElement.GetString() : null;
            if (!change.TryGetProperty("value", out var value))
            {
                result.Skip($"Change '{field}' has no value object.");
                continue;
            }

            if (string.Equals(field, "leadgen", StringComparison.OrdinalIgnoreCase))
            {
                await ProcessLeadgenAsync(account, entry, value, result, cancellationToken);
                continue;
            }

            // Messaging can also arrive as a change with field=messages instead of entry.messaging.
            if (field is "messages" or "messaging_postbacks")
            {
                await ProcessMessageAsync(profile, account, value, result, cancellationToken);
                continue;
            }

            if (field != "feed")
            {
                result.Skip($"Field '{field}' is not handled.");
                continue;
            }

            var item = value.TryGetProperty("item", out var itemElement) ? itemElement.GetString() : null;
            var verb = value.TryGetProperty("verb", out var verbElement) ? verbElement.GetString() : "add";

            switch (item)
            {
                case "comment":
                    await ProcessCommentAsync(profile, account, entry, value, verb, result, cancellationToken);
                    break;
                case "reaction":
                    await ProcessReactionAsync(profile, value, verb, result, cancellationToken);
                    break;
                case "status" or "photo" or "video" or "share" or "link" or "post":
                    await UpsertPostAsync(profile, account, value, result, cancellationToken);
                    break;
                default:
                    result.Skip($"Feed item '{item}' is not handled.");
                    break;
            }
        }
    }

    private async Task ProcessLeadgenAsync(
        SocialAccountEntityBase account,
        JsonElement entry,
        JsonElement value,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        var leadId = value.TryGetProperty("leadgen_id", out var leadElement) ? leadElement.ToString() : null;
        var pageId = value.TryGetProperty("page_id", out var pageElement) ? pageElement.ToString() : null;
        if (string.IsNullOrWhiteSpace(pageId) && entry.TryGetProperty("id", out var entryId))
            pageId = entryId.ToString();

        if (string.IsNullOrWhiteSpace(leadId) || string.IsNullOrWhiteSpace(pageId))
        {
            result.Skip("Leadgen change is missing leadgen_id or page_id.");
            return;
        }

        var stored = await _leads.IngestWebhookLeadAsync(account.UserId, _menuType, pageId, leadId, cancellationToken);
        if (!stored)
        {
            result.Skip($"Lead '{leadId}' was ignored because page '{pageId}' is not authorized in this module.");
            return;
        }

        result.Handled++;
    }

    private async Task ProcessCommentAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        JsonElement entry,
        JsonElement value,
        string? verb,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        // Match the working Meta flow: only store adds/edits; remove is handled separately.
        if (verb is "remove")
        {
            var removeId = value.TryGetProperty("comment_id", out var removeIdElement) ? removeIdElement.ToString() : null;
            if (string.IsNullOrWhiteSpace(removeId))
            {
                result.Skip("Comment remove has no comment_id.");
                return;
            }

            var removed = await _store!.GetCommentByExternalIdAsync(removeId, cancellationToken);
            if (removed is null)
            {
                result.Skip($"Comment '{removeId}' was removed but is not stored.");
                return;
            }

            removed.IsDeleted = true;
            removed.UpdatedAt = DateTime.UtcNow;
            _store!.UpdateComment(removed);
            await _store!.SaveChangesAsync(cancellationToken);
            result.Handled++;
            return;
        }

        if (verb is not (null or "add" or "edited"))
        {
            result.Skip($"Comment verb '{verb}' is ignored.");
            return;
        }

        var commentId = FirstNonEmpty(
            value.TryGetProperty("comment_id", out var commentIdElement) ? commentIdElement.ToString() : null,
            value.TryGetProperty("id", out var idElement) ? idElement.ToString() : null);
        if (string.IsNullOrWhiteSpace(commentId))
        {
            result.Skip("Comment change has no comment_id.");
            return;
        }

        var pageToken = await ResolvePageTokenAsync(account, cancellationToken);
        RemoteCommentSnapshot? enriched = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(pageToken))
                enriched = await GetCommentSnapshotAsync(pageToken!, commentId!, cancellationToken);
        }
        catch (Exception ex)
        {
            result.Skip($"Graph comment enrich failed for '{commentId}': {ex.Message}");
        }

        var message = FirstNonEmpty(
            enriched?.Message,
            value.TryGetProperty("message", out var messageElement) ? messageElement.GetString() : null) ?? string.Empty;

        var existing = await _store!.GetCommentByExternalIdAsync(commentId, cancellationToken);
        if (existing is not null)
        {
            if (existing.Message == message && verb != "edited")
            {
                result.Skip($"Comment '{commentId}' already stored.");
                return;
            }

            existing.Message = message;
            if (enriched?.LikeCount > 0) existing.LikeCount = enriched.LikeCount;
            existing.IsHidden = enriched?.IsHidden ?? existing.IsHidden;
            existing.UpdatedAt = DateTime.UtcNow;
            _store!.UpdateComment(existing);
            await _store!.SaveChangesAsync(cancellationToken);
            result.Handled++;
            return;
        }

        var postExternalId = FirstNonEmpty(
            enriched?.PostExternalId,
            value.TryGetProperty("post_id", out var postIdElement) ? postIdElement.ToString() : null,
            MetaWebhookPayloadNormalizer.ReadMediaId(value));
        if (string.IsNullOrWhiteSpace(postExternalId))
        {
            result.Skip($"Comment '{commentId}' has no post_id.");
            return;
        }

        var receivedAt = enriched?.CreatedTime
            ?? UnixSeconds(value, "created_time")
            ?? UnixSeconds(entry, "time")
            ?? DateTime.UtcNow;
        var post = await ResolvePostAsync(profile, account, postExternalId!, receivedAt, cancellationToken: cancellationToken);

        var authorId = FirstNonEmpty(
            enriched?.AuthorId,
            value.TryGetProperty("from", out var from) && from.TryGetProperty("id", out var fromId) ? fromId.ToString() : null) ?? string.Empty;
        var authorName = FirstNonEmpty(
            enriched?.AuthorName,
            value.TryGetProperty("from", out var fromNameObj) && fromNameObj.TryGetProperty("name", out var fromName)
                ? fromName.GetString()
                : null) ?? "Facebook user";

        if (MetaMessagingHelper.ProfileOwnsSenderId(profile, authorId))
        {
            result.Skip($"Comment '{commentId}' is from the connected page — not stored.");
            return;
        }

        // parent_id equals post_id for a top-level comment; only a real reply has a parent comment.
        CommentEntityBase? parentComment = null;
        var parentExternalId = FirstNonEmpty(
            enriched?.ParentExternalId,
            value.TryGetProperty("parent_id", out var parentIdElement) ? parentIdElement.ToString() : null);
        if (!string.IsNullOrWhiteSpace(parentExternalId) && parentExternalId != postExternalId)
            parentComment = await _store!.GetCommentByExternalIdAsync(parentExternalId!, cancellationToken);

        var comment = _store!.NewComment();
        comment.PostId = post.Id;
        comment.ParentCommentId = parentComment?.Id;
        comment.ExternalCommentId = commentId!;
        comment.AuthorId = authorId;
        comment.AuthorName = authorName;
        comment.Message = message;
        comment.LikeCount = enriched?.LikeCount ?? 0;
        comment.IsHidden = enriched?.IsHidden ?? false;
        comment.PlatformCreatedAt = receivedAt;
        await _store!.AddCommentAsync(comment, cancellationToken);

        post.CommentCount += 1;
        post.UpdatedAt = DateTime.UtcNow;
        _store!.UpdatePost(post);

        await _store!.SaveChangesAsync(cancellationToken);
        result.Handled++;

        var inboxItem = new InboxItemDto
        {
            Id = comment.Id,
            ItemKind = "comment",
            PlatformCode = "facebook",
            ExternalId = comment.ExternalCommentId,
            AuthorName = comment.AuthorName,
            AuthorId = comment.AuthorId,
            Content = comment.Message,
            IsHidden = comment.IsHidden,
            IsRead = false,
            IsOutgoing = !string.IsNullOrWhiteSpace(authorId) && authorId == profile.ExternalProfileId,
            ReceivedAt = receivedAt,
            CommentLikes = comment.LikeCount,
            ReplyCount = 0,
            ParentId = comment.ParentCommentId,
            Post = new InboxPostMetaDto
            {
                PostId = post.ExternalPostId ?? post.Id.ToString(),
                PageName = profile.Name ?? profile.Username ?? "Facebook",
                PostText = FirstNonEmpty(post.Text, post.Caption),
                PostImageUrl = ProcessEntityNav.FirstMediaUrl(post),
                PostVideoUrl = ProcessEntityNav.FirstVideoUrl(post),
                LikesCount = post.LikeCount,
                CommentsCount = post.CommentCount,
                SharesCount = post.ShareCount,
                ViewsCount = post.ViewCount,
                PostedAt = post.PublishedAt ?? post.CreatedAt
            }
        };
        InboxRoutingHelper.Apply(inboxItem, profile, account, _menuType);
        await _inboxRealtime.NotifyInboxItemAsync(account.UserId, inboxItem, cancellationToken);
    }

    private async Task ProcessReactionAsync(
        SocialProfileEntityBase profile,
        JsonElement value,
        string? verb,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        var postExternalId = value.TryGetProperty("post_id", out var postIdElement) ? postIdElement.ToString() : null;
        if (string.IsNullOrWhiteSpace(postExternalId))
        {
            result.Skip("Reaction change has no post_id.");
            return;
        }

        var post = await _store!.GetPostByExternalIdAsync(profile.Id, postExternalId!, cancellationToken);
        if (post is null)
        {
            result.Skip($"Reaction ignored — post '{postExternalId}' is not stored.");
            return;
        }

        post.LikeCount = verb == "remove" ? Math.Max(0, post.LikeCount - 1) : post.LikeCount + 1;
        post.UpdatedAt = DateTime.UtcNow;
        _store!.UpdatePost(post);
        await _store!.SaveChangesAsync(cancellationToken);
        result.Handled++;
    }

    private async Task UpsertPostAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        JsonElement value,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        var postExternalId = value.TryGetProperty("post_id", out var postIdElement) ? postIdElement.ToString() : null;
        if (string.IsNullOrWhiteSpace(postExternalId))
        {
            result.Skip("Feed post change has no post_id.");
            return;
        }

        var message = value.TryGetProperty("message", out var messageElement) ? messageElement.GetString() : null;
        var publishedAt = UnixSeconds(value, "created_time") ?? DateTime.UtcNow;

        var post = await ResolvePostAsync(profile, account, postExternalId!, publishedAt, message, cancellationToken: cancellationToken);

        // The payload is authoritative for feed updates, since edits arrive as a new change.
        if (!string.IsNullOrWhiteSpace(message) && post.Text != message)
        {
            post.Text = message;
            post.Caption = message;
        }

        post.Type = ResolvePostType(value);
        post.Status = ContentPostStatus.Published;
        post.PublishedAt ??= publishedAt;
        post.UpdatedAt = DateTime.UtcNow;
        _store!.UpdatePost(post);

        await _store!.SaveChangesAsync(cancellationToken);
        result.Handled++;
    }

    /// <summary>
    /// Comments can arrive before the post is stored, so the post is read from Graph and saved
    /// first. Placeholder ids from the webhook test tool keep a readable stub instead.
    /// </summary>
    private async Task<PostEntityBase> ResolvePostAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        string postExternalId,
        DateTime publishedAt,
        string? knownText = null,
        CancellationToken cancellationToken = default)
    {
        var pageToken = await ResolvePageTokenAsync(account, cancellationToken);

        return await MetaPostStore.ResolveAsync(
            _store!,
            profile,
            account.PlatformId,
            postExternalId,
            publishedAt,
            ct => GetPostSnapshotAsync(pageToken ?? string.Empty, postExternalId, ct),
            string.IsNullOrWhiteSpace(knownText) ? "Facebook post" : knownText!,
            requireMedia: true,
            cancellationToken: cancellationToken);
    }

    private async Task<string?> ResolvePageTokenAsync(SocialAccountEntityBase account, CancellationToken cancellationToken)
    {
        var auth = ProcessEntityNav.Auth(account)
            ?? await _store!.GetSocialAuthByAccountIdAsync(account.Id, cancellationToken);
        return string.IsNullOrWhiteSpace(auth?.AccessToken) ? null : auth!.AccessToken;
    }

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private async Task ProcessMessagesAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        JsonElement messaging,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        foreach (var item in messaging.EnumerateArray())
            await ProcessMessageAsync(profile, account, item, result, cancellationToken);
    }

    /// <summary>
    /// Handles one messaging item. Accepts both delivery shapes: an element of
    /// <c>entry.messaging[]</c> and the <c>changes[field=messages].value</c> object.
    /// </summary>
    private async Task ProcessMessageAsync(
        SocialProfileEntityBase profile,
        SocialAccountEntityBase account,
        JsonElement item,
        WebhookProcessResult result,
        CancellationToken cancellationToken)
    {
        if (!item.TryGetProperty("message", out var message))
        {
            result.Skip("Messaging item has no message object.");
            return;
        }

        var senderId = item.TryGetProperty("sender", out var sender) && sender.TryGetProperty("id", out var senderValue)
            ? senderValue.ToString()
            : string.Empty;
        var receiverId = item.TryGetProperty("recipient", out var recipient) && recipient.TryGetProperty("id", out var recipientValue)
            ? recipientValue.ToString()
            : string.Empty;

        var messageId = MetaMessagingHelper.ReadMessageId(message)
                        ?? MetaWebhookPayloadNormalizer.ResolveMessageId(item, message, senderId, receiverId);
        if (string.IsNullOrWhiteSpace(messageId))
        {
            result.Skip("Message has no mid.");
            return;
        }
        if (await _store!.GetMessageByExternalIdAsync(messageId, cancellationToken) is not null)
        {
            result.Skip($"Message '{messageId}' already stored.");
            return;
        }

        var cardProfiles = await _store!.GetProfilesByAccountAsync(account.Id, cancellationToken);
        if (cardProfiles.Count == 0)
            cardProfiles = [profile];
        var storedOutbound = MetaWebhookEchoHelper.IsEcho(item, message);
        var outbound = MetaConversationSide.IsOutgoing(
            account,
            cardProfiles,
            senderId,
            receiverId,
            storedOutbound);
        var customerId = MetaConversationSide.ResolveCustomerId(
            account,
            cardProfiles,
            senderId,
            receiverId,
            outbound);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            result.Skip($"Message '{messageId}' has no sender/recipient id.");
            return;
        }

        var conversationKey = $"{profile.ExternalProfileId}:{customerId}";
        var conversation = await _store!.GetConversationByExternalIdAsync(
            profile.Id, conversationKey, cancellationToken);
        var isNewConversation = conversation is null;
        if (conversation is null)
        {
            conversation = _store!.NewConversation();
            conversation.SocialProfileId = profile.Id;
            conversation.ExternalConversationId = conversationKey;
            conversation.CustomerId = customerId;
            conversation.CustomerName = customerId;
            conversation.Status = ConversationStatus.Open;
            await _store!.AddConversationAsync(conversation, cancellationToken);
        }

        var receivedAt = ReadTimestamp(item) ?? DateTime.UtcNow;
        var body = message.TryGetProperty("text", out var text)
            ? text.GetString()
            : message.TryGetProperty("attachments", out _) ? "[Facebook attachment]" : string.Empty;

        var replyToMid = ReadReplyToMid(message);
        var quoted = string.IsNullOrWhiteSpace(replyToMid)
            ? null
            : await _store!.GetMessageByExternalIdAsync(replyToMid!, cancellationToken);

        var row = _store!.NewMessage();
        row.ConversationId = conversation.Id;
        row.ExternalMessageId = messageId!;
        row.SenderId = senderId;
        row.ReceiverId = receiverId;
        row.Direction = outbound ? MessageDirection.Outbound : MessageDirection.Inbound;
        row.MessageType = MessageContentType.Text;
        row.Body = body;
        row.Status = outbound ? MessageDeliveryStatus.Sent : MessageDeliveryStatus.Delivered;
        row.PlatformCreatedAt = receivedAt;
        row.ReplyToMessageId = quoted?.Id;
        row.ReplyToExternalId = replyToMid;
        await _store!.AddMessageAsync(row, cancellationToken);

        conversation.LastMessageAt = receivedAt;
        conversation.UpdatedAt = DateTime.UtcNow;
        if (!outbound) conversation.UnreadCount += 1;
        if (!isNewConversation) _store!.UpdateConversation(conversation);

        await _store!.SaveChangesAsync(cancellationToken);
        result.Handled++;

        var inboxItem = new InboxItemDto
        {
            Id = row.Id,
            ItemKind = "message",
            PlatformCode = "facebook",
            ExternalId = row.ExternalMessageId,
            AuthorName = outbound ? "You" : conversation.CustomerName ?? senderId,
            AuthorId = customerId,
            Content = body ?? string.Empty,
            IsHidden = false,
            IsRead = outbound,
            IsOutgoing = outbound,
            ConversationId = conversation.Id,
            ReceivedAt = receivedAt,
            ReplyToId = quoted?.Id,
            ReplyToAuthor = quoted is null
                ? null
                : quoted.Direction == MessageDirection.Outbound ? "You" : conversation.CustomerName ?? quoted.SenderId,
            ReplyToContent = quoted?.Body
        };
        InboxRoutingHelper.Apply(inboxItem, profile, account, _menuType);

        await _inboxRealtime.NotifyInboxItemAsync(account.UserId, inboxItem, cancellationToken);
    }

    /// <summary>Messenger and Instagram both mark a quoted reply with <c>message.reply_to.mid</c>.</summary>
    private static string? ReadReplyToMid(JsonElement message)
        => message.TryGetProperty("reply_to", out var replyTo) &&
           replyTo.ValueKind == JsonValueKind.Object &&
           replyTo.TryGetProperty("mid", out var mid)
            ? mid.ToString()
            : null;

    private static ContentPostType ResolvePostType(JsonElement value) =>
        value.TryGetProperty("item", out var item) ? item.GetString() switch
        {
            "photo" => ContentPostType.Image,
            "video" => ContentPostType.Video,
            _ => ContentPostType.Text
        } : ContentPostType.Text;

    private static DateTime? UnixSeconds(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.TryGetInt64(out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
            : null;

    private static DateTime? UnixMilliseconds(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.TryGetInt64(out var milliseconds)
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime
            : null;

    /// <summary>
    /// Reads a messaging timestamp. Meta sends it as a number or a string, and in seconds or
    /// milliseconds depending on the product, so both are normalised here.
    /// </summary>
    private static DateTime? ReadTimestamp(JsonElement element)
    {
        if (!element.TryGetProperty("timestamp", out var value))
            return null;

        long raw;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!value.TryGetInt64(out raw)) return null;
        }
        else if (value.ValueKind != JsonValueKind.String || !long.TryParse(value.GetString(), out raw))
        {
            return null;
        }

        if (raw <= 0) return null;

        return raw > 100_000_000_000L
            ? DateTimeOffset.FromUnixTimeMilliseconds(raw).UtcDateTime
            : DateTimeOffset.FromUnixTimeSeconds(raw).UtcDateTime;
    }

    private static List<PostDto> ParsePosts(JsonDocument doc)
    {
        var results = new List<PostDto>();
        if (!doc.RootElement.TryGetProperty("data", out var data)) return results;
        foreach (var item in data.EnumerateArray())
        {
            results.Add(new PostDto
            {
                Id = item.GetProperty("id").GetString() ?? string.Empty,
                Message = item.TryGetProperty("message", out var m) ? m.GetString() : null,
                Permalink = item.TryGetProperty("permalink_url", out var p) ? p.GetString() : null,
                CreatedTime = item.TryGetProperty("created_time", out var c) && DateTime.TryParse(c.GetString(), out var dt) ? dt : null
            });
        }
        return results;
    }

    private static List<CommentDto> ParseComments(JsonDocument doc)
    {
        var results = new List<CommentDto>();
        if (!doc.RootElement.TryGetProperty("data", out var data)) return results;
        foreach (var item in data.EnumerateArray())
        {
            results.Add(new CommentDto
            {
                Id = item.GetProperty("id").GetString() ?? string.Empty,
                Message = item.TryGetProperty("message", out var m) ? m.GetString() ?? string.Empty : string.Empty,
                FromId = item.TryGetProperty("from", out var from) && from.TryGetProperty("id", out var id) ? id.GetString() : null,
                FromName = item.TryGetProperty("from", out var from2) && from2.TryGetProperty("name", out var name) ? name.GetString() : null,
                CreatedTime = item.TryGetProperty("created_time", out var c) && DateTime.TryParse(c.GetString(), out var dt) ? dt : null,
                IsHidden = item.TryGetProperty("is_hidden", out var h) && h.GetBoolean()
            });
        }
        return results;
    }

    private static string? TryReadMessageId(JsonElement root)
    {
        if (root.TryGetProperty("message_id", out var messageId))
            return messageId.GetString();
        if (root.TryGetProperty("id", out var id))
            return id.GetString();
        return null;
    }
}
