using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialMedia.Api.Controllers.Common;
using SocialMedia.Application.Catalog;
using SocialMedia.Application.Interfaces;

namespace SocialMedia.Api.Controllers.AccountConnections;

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class ConnectionController : ProcessConnectionControllerBase
{
    public ConnectionController(
        IIntegrationService integrationService,
        IProcessAppConfigService configService,
        IPublicPagesService publicPages)
        : base(integrationService, configService, publicPages) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class PostsController : ProcessPostsControllerBase
{
    public PostsController(IPostService postService, IYouTubeSyncService youTubeSync, ITikTokSyncService tikTokSync)
        : base(postService, youTubeSync, tikTokSync) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class YouTubeSyncController : ProcessYouTubeSyncControllerBase
{
    public YouTubeSyncController(IYouTubeSyncService youTubeSync) : base(youTubeSync) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class TikTokSyncController : ProcessTikTokSyncControllerBase
{
    public TikTokSyncController(ITikTokSyncService tikTokSync) : base(tikTokSync) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class InboxController : ProcessInboxControllerBase
{
    public InboxController(IInboxService inboxService) : base(inboxService) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[AllowAnonymous]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class WebhooksController : ProcessWebhooksControllerBase
{
    public WebhooksController(IWebhookService webhookService, ILoggerFactory loggerFactory)
        : base(webhookService, loggerFactory) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
    protected override string WebhookRoute => ProcessModules.AccountConnections.WebhookRoute;
}

[AllowAnonymous]
[Route(ProcessModules.AccountConnections.ApiRoute + "/whatsapp")]
[ApiController]
public class WhatsAppWebhooksController : ProcessWebhooksControllerBase
{
    public WhatsAppWebhooksController(IWebhookService webhookService, ILoggerFactory loggerFactory)
        : base(webhookService, loggerFactory) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
    protected override string WebhookRoute => ProcessModules.AccountConnections.WhatsAppWebhookRoute;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class AnalyticsController : ProcessAnalyticsControllerBase
{
    public AnalyticsController(IDashboardService dashboardService, IReadInsightsService readInsights) : base(dashboardService, readInsights) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class PageEventsController : ProcessPageEventsControllerBase
{
    public PageEventsController(IPageEventsService pageEvents) : base(pageEvents) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}

[Authorize]
[Route(ProcessModules.AccountConnections.ApiRoute)]
[ApiController]
public class MetaAdsController : ProcessMetaAdsControllerBase
{
    public MetaAdsController(
        IMetaAdsService adsService,
        IMetaInsightsService insightsService,
        IMetaCatalogService catalogService,
        IMetaApiCallTracker apiCallTracker)
        : base(adsService, insightsService, catalogService, apiCallTracker) { }

    protected override string MenuType => ProcessModules.AccountConnections.MenuType;
}
