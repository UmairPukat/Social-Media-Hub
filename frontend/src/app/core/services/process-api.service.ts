import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ApiResponse,
  ConnectionDetails,
  DashboardSummary,
  ReadInsightsReport,
  PageEventsReport,
  FacebookInboxUserProfile,
  InboxItem,
  MetaPage,
  PlatformCard,
  PublicPage,
  PublishPostResponse,
  SocialAccount,
  SocialPost,
  YouTubePostStatistics,
  YouTubeSyncResult
} from '../models/api.models';
import { PROCESS_MODULES, PROCESS_MODULE_LIST, ProcessMenuType } from '../config/process.config';

@Injectable({ providedIn: 'root' })
export class ProcessApiService {
  private readonly root = environment.apiUrl;

  constructor(private http: HttpClient) {}

  private base(menuType: ProcessMenuType): string {
    const module = PROCESS_MODULE_LIST.find(m => m.id === menuType)!;
    return `${this.root}/${module.apiBase}`;
  }

  getPlatforms(menuType: ProcessMenuType): Observable<ApiResponse<PlatformCard[]>> {
    return this.http.get<ApiResponse<PlatformCard[]>>(`${this.base(menuType)}/platforms`);
  }

  getAccounts(menuType: ProcessMenuType): Observable<ApiResponse<SocialAccount[]>> {
    return this.http.get<ApiResponse<SocialAccount[]>>(`${this.base(menuType)}/accounts`);
  }

  beginOAuth(menuType: ProcessMenuType, platformCode: string): Observable<ApiResponse<{ authUrl: string; redirectUri: string }>> {
    return this.http.post<ApiResponse<{ authUrl: string; redirectUri: string }>>(
      `${this.base(menuType)}/oauth/begin`,
      { platformCode, menuType }
    );
  }

  getMetaPages(menuType: ProcessMenuType, platformCode: string): Observable<ApiResponse<MetaPage[]>> {
    return this.http.get<ApiResponse<MetaPage[]>>(
      `${this.base(menuType)}/pages?platformCode=${encodeURIComponent(platformCode)}`
    );
  }

  selectMetaPage(menuType: ProcessMenuType, platformCode: string, pageId: string): Observable<ApiResponse<SocialAccount>> {
    return this.http.post<ApiResponse<SocialAccount>>(`${this.base(menuType)}/pages/select`, {
      platformCode,
      pageId,
      menuType
    });
  }

  getConnectionDetails(menuType: ProcessMenuType, platformCode: string): Observable<ApiResponse<ConnectionDetails>> {
    return this.http.get<ApiResponse<ConnectionDetails>>(
      `${this.base(menuType)}/connection-details?platformCode=${encodeURIComponent(platformCode)}`
    );
  }

  disconnect(menuType: ProcessMenuType, platformCode: string): Observable<ApiResponse<object>> {
    return this.http.post<ApiResponse<object>>(
      `${this.base(menuType)}/disconnect?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  getConfig(menuType: ProcessMenuType, platformCode: string, revealSecret = false): Observable<ApiResponse<unknown>> {
    const q = revealSecret ? '&revealSecret=true' : '';
    return this.http.get<ApiResponse<unknown>>(
      `${this.base(menuType)}/config?platformCode=${encodeURIComponent(platformCode)}${q}`
    );
  }

  saveConfig(menuType: ProcessMenuType, body: Record<string, unknown>): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.base(menuType)}/config`, { ...body, menuType });
  }

  deleteConfig(menuType: ProcessMenuType, platformCode: string): Observable<ApiResponse<object>> {
    return this.http.delete<ApiResponse<object>>(
      `${this.base(menuType)}/config?platformCode=${encodeURIComponent(platformCode)}`
    );
  }

  getPosts(menuType: ProcessMenuType, platformId?: string): Observable<ApiResponse<SocialPost[]>> {
    const q = platformId ? `?platformId=${platformId}` : '';
    return this.http.get<ApiResponse<SocialPost[]>>(`${this.base(menuType)}/posts${q}`);
  }

  createPost(menuType: ProcessMenuType, formData: FormData): Observable<ApiResponse<PublishPostResponse>> {
    return this.http.post<ApiResponse<PublishPostResponse>>(`${this.base(menuType)}/posts`, formData);
  }

  deletePost(menuType: ProcessMenuType, id: string): Observable<ApiResponse<object>> {
    return this.http.delete<ApiResponse<object>>(`${this.base(menuType)}/posts/${id}`);
  }

  getInbox(menuType: ProcessMenuType, platformCode?: string, itemKind?: string): Observable<ApiResponse<InboxItem[]>> {
    const params = new URLSearchParams();
    if (platformCode) params.set('platformCode', platformCode);
    if (itemKind) params.set('itemKind', itemKind);
    const q = params.toString() ? `?${params}` : '';
    return this.http.get<ApiResponse<InboxItem[]>>(`${this.base(menuType)}/inbox${q}`);
  }

  getInboxMedia(menuType: ProcessMenuType, postId: string): Observable<Blob> {
    return this.http.get(`${this.base(menuType)}/inbox/media`, {
      params: { postId },
      responseType: 'blob'
    });
  }

  getFacebookUserProfile(
    menuType: ProcessMenuType,
    options: { facebookUserId?: string; itemId?: string; itemKind?: 'comment' | 'message' }
  ): Observable<ApiResponse<FacebookInboxUserProfile>> {
    const params = new URLSearchParams();
    if (options.facebookUserId) params.set('facebookUserId', options.facebookUserId);
    if (options.itemId) params.set('itemId', options.itemId);
    if (options.itemKind) params.set('itemKind', options.itemKind);
    const q = params.toString() ? `?${params}` : '';
    return this.http.get<ApiResponse<FacebookInboxUserProfile>>(
      `${this.base(menuType)}/inbox/facebook-user-profile${q}`
    );
  }

  replyComment(
    menuType: ProcessMenuType,
    id: string,
    message: string,
    routing?: { pageId?: string; accountId?: string }
  ): Observable<ApiResponse<object>> {
    return this.http.post<ApiResponse<object>>(`${this.base(menuType)}/inbox/comments/${id}/reply`, {
      message,
      menuType,
      pageId: routing?.pageId,
      accountId: routing?.accountId
    });
  }

  replyMessage(
    menuType: ProcessMenuType,
    id: string,
    message: string,
    replyToMessageId?: string,
    routing?: { pageId?: string; accountId?: string }
  ): Observable<ApiResponse<object>> {
    return this.http.post<ApiResponse<object>>(`${this.base(menuType)}/inbox/messages/${id}/reply`, {
      message,
      replyToMessageId: replyToMessageId ?? null,
      menuType,
      pageId: routing?.pageId,
      accountId: routing?.accountId
    });
  }

  markRead(menuType: ProcessMenuType, id: string): Observable<ApiResponse<object>> {
    return this.http.post<ApiResponse<object>>(`${this.base(menuType)}/inbox/conversations/${id}/read`, {});
  }

  getDashboardSummary(menuType: ProcessMenuType): Observable<ApiResponse<DashboardSummary>> {
    return this.http.get<ApiResponse<DashboardSummary>>(`${this.base(menuType)}/analytics/summary`);
  }

  getReadInsights(menuType: ProcessMenuType, days: number, platform?: string): Observable<ApiResponse<ReadInsightsReport>> {
    const params = new URLSearchParams({ days: String(days) });
    if (platform) params.set('platform', platform);
    return this.http.get<ApiResponse<ReadInsightsReport>>(`${this.base(menuType)}/read-insights?${params}`);
  }

  getPageEvents(menuType: ProcessMenuType, timeFilter: 'upcoming' | 'past'): Observable<ApiResponse<PageEventsReport>> {
    return this.http.get<ApiResponse<PageEventsReport>>(
      `${this.base(menuType)}/page-events?timeFilter=${timeFilter}`
    );
  }

  syncYouTubePosts(menuType: ProcessMenuType, platformCode = 'youtube'): Observable<ApiResponse<YouTubeSyncResult>> {
    return this.http.post<ApiResponse<YouTubeSyncResult>>(
      `${this.base(menuType)}/sync/youtube/posts?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  syncYouTubeComments(menuType: ProcessMenuType, platformCode = 'youtube'): Observable<ApiResponse<YouTubeSyncResult>> {
    return this.http.post<ApiResponse<YouTubeSyncResult>>(
      `${this.base(menuType)}/sync/youtube/comments?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  syncYouTubeStatistics(menuType: ProcessMenuType, platformCode = 'youtube'): Observable<ApiResponse<YouTubeSyncResult>> {
    return this.http.post<ApiResponse<YouTubeSyncResult>>(
      `${this.base(menuType)}/sync/youtube/statistics?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  syncTikTokPosts(menuType: ProcessMenuType, platformCode = 'tiktok'): Observable<ApiResponse<YouTubeSyncResult>> {
    return this.http.post<ApiResponse<YouTubeSyncResult>>(
      `${this.base(menuType)}/sync/tiktok/posts?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  syncTikTokStatistics(menuType: ProcessMenuType, platformCode = 'tiktok'): Observable<ApiResponse<YouTubeSyncResult>> {
    return this.http.post<ApiResponse<YouTubeSyncResult>>(
      `${this.base(menuType)}/sync/tiktok/statistics?platformCode=${encodeURIComponent(platformCode)}`,
      {}
    );
  }

  searchPublicPages(menuType: ProcessMenuType, query: string): Observable<ApiResponse<PublicPage[]>> {
    const params = new URLSearchParams();
    params.set('q', query);
    return this.http.get<ApiResponse<PublicPage[]>>(`${this.base(menuType)}/public-pages/search?${params}`);
  }

  getPostStatistics(
    menuType: ProcessMenuType,
    postId: string,
    refresh = false
  ): Observable<ApiResponse<YouTubePostStatistics>> {
    const q = refresh ? '?refresh=true' : '';
    return this.http.get<ApiResponse<YouTubePostStatistics>>(
      `${this.base(menuType)}/posts/${postId}/statistics${q}`
    );
  }
}
