export interface ApiResponse<T> {
  success: boolean;
  message: string;
  data: T;
}

/** Which UI menu owns platform catalog rows and connected accounts. */
export const MENU_TYPES = {
  integration: 'integration',
  appConnection: 'app_connection',
  developerApp: 'developer_app',
  socialMediaAccount: 'social_media_account',
  accountConnection: 'account_connection',
  accountManagement: 'account_management',
  accountHub: 'account_hub'
} as const;

export type MenuType = (typeof MENU_TYPES)[keyof typeof MENU_TYPES];

export interface AppConnectionConfig {
  id: string;
  platformId: string;
  platformCode: string;
  menuType: string;
  label?: string;
  clientId: string;
  clientSecret?: string;
  hasClientSecret: boolean;
  redirectUri?: string;
  webhookUrl?: string;
  authUrl?: string;
  baseUrl?: string;
  scopes?: string;
  graphApiVersion: string;
  webhookVerifyToken?: string;
  phoneNumberId?: string;
  wabaId?: string;
  createdAt: string;
  updatedAt?: string;
}

export interface SaveAppConnectionConfigRequest {
  platformCode: string;
  menuType?: MenuType;
  label?: string;
  clientId: string;
  clientSecret?: string;
  redirectUri?: string;
  webhookUrl?: string;
  authUrl?: string;
  baseUrl?: string;
  scopes?: string;
  graphApiVersion?: string;
  webhookVerifyToken?: string;
  phoneNumberId?: string;
  wabaId?: string;
}

export interface AuthResponse {
  token: string;
  email: string;
  fullName: string;
  role?: string;
  expiresAt: string;
}

export interface UserListItem {
  id: string;
  email: string;
  fullName: string;
  role: string;
  isActive: boolean;
  createdAt: string;
}

export interface AdminResetPasswordRequest {
  newPassword: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface SignupRequest {
  email: string;
  password: string;
  fullName: string;
  accessToken: string;
}

export interface PlatformCard {
  platformId: string;
  code: string;
  displayName: string;
  description: string;
  icon?: string;
  category: string;
  categoryLabel: string;
  sortOrder: number;
  canConnect: boolean;
  isConnected: boolean;
  accountName?: string;
  connectedAt?: string;
  supportsComments: boolean;
  supportsMessages: boolean;
  supportsPosts: boolean;
  menuType?: string;
  hasAppConfig?: boolean;
  appConfigId?: string;
}

export interface SocialProfile {
  id: string;
  externalProfileId: string;
  profileType: string;
  name: string;
  username?: string;
}

export interface SocialAccount {
  id: string;
  platformId: string;
  platformCode: string;
  platformName: string;
  externalAccountId: string;
  displayName: string;
  username?: string;
  status: number;
  connectedAt?: string;
  lastSyncAt?: string;
  profiles: SocialProfile[];
  /** True right after Meta login, while no page has been picked yet. */
  requiresPageSelection?: boolean;
  menuType?: string;
}

/** Connected page details shown in the account information popup. */
export interface ConnectionDetails {
  platformCode: string;
  platformName: string;
  accountName: string;
  status: number;
  connectedAt?: string;
  lastSyncAt?: string;
  pageId?: string;
  pageName?: string;
  pageImage?: string;
  instagramId?: string;
  instagramUsername?: string;
  /** Token stored on this card only — Facebook, Instagram, and Instagram Login are separate. */
  accessToken?: string;
  graphHost?: string;
  tokenKind?: string;
  tokenValid?: boolean;
  tokenError?: string;
  tokenHint?: string;
  webhookSubscribed: boolean;
  subscribedFields: string[];
  webhookError?: string;
  whatsAppWabaId?: string;
  profiles: SocialProfile[];
  menuType?: string;
}

/** A Facebook Page offered in the page picker after Meta login. */
export interface MetaPage {
  pageId: string;
  pageName: string;
  pageImage?: string;
  instagramId?: string;
  instagramUsername?: string;
  isEligible: boolean;
  ineligibleReason?: string;
  isSelected: boolean;
}


export interface SocialPost {
  id: string;
  socialProfileId: string;
  platformId: string;
  platformCode?: string;
  profileName?: string;
  profileUsername?: string;
  externalPostId?: string;
  text?: string;
  caption?: string;
  status: number;
  likeCount: number;
  commentCount: number;
  shareCount: number;
  viewCount: number;
  publishedAt?: string;
  errorMessage?: string;
  createdAt: string;
}

export interface PublishPostResponse {
  success: boolean;
  post: SocialPost;
  errorMessage?: string;
}

export interface InboxPostMeta {
  postId: string;
  pageName: string;
  postText: string;
  postImageUrl?: string;
  postVideoUrl?: string;
  likesCount: number;
  commentsCount: number;
  sharesCount: number;
  viewsCount?: number;
  postedAt: string;
}

export interface FacebookBusinessAppId {
  id: string;
  appId?: string | null;
  appName?: string | null;
}

export interface FacebookInboxUserProfile {
  id: string;
  name?: string | null;
  firstName?: string | null;
  lastName?: string | null;
  profilePic?: string | null;
  pictureUrl?: string | null;
  idsForBusiness: FacebookBusinessAppId[];
  feature?: string;
  pageId?: string | null;
  pageName?: string | null;
  /** True when only the comment author (id, name, picture) could be read. */
  isLimited?: boolean;
  notice?: string | null;
}

export interface InboxItem {
  id: string;
  itemKind: string;
  platformCode: string;
  externalId: string;
  authorName: string;
  authorId?: string;
  content: string;
  isHidden: boolean;
  isRead: boolean;
  isOutgoing?: boolean;
  conversationId?: string;
  receivedAt: string;
  /** Parent post context for Facebook / Instagram comments. */
  post?: InboxPostMeta;
  /** Likes on this comment. */
  commentLikes?: number;
  replyCount?: number;
  /** Set on a comment reply so the Inbox can nest it under its parent. */
  parentId?: string;
  /** Quoted message this one replies to. */
  replyToId?: string;
  replyToAuthor?: string;
  replyToContent?: string;
  menuType?: string;
  pageId?: string;
  accountId?: string;
}

export interface DashboardSummary {
  connectedAccountsCount: number;
  totalPostsCount: number;
  publishedPostsCount: number;
  failedPostsCount: number;
  scheduledPostsCount: number;
  unreadInboxCount: number;
  totalCommentsCount: number;
  totalMessagesCount: number;
}

export interface ReadInsightPoint {
  date: string;
  pageViews?: number | null;
  reach?: number | null;
  impressions?: number | null;
  engagement?: number | null;
  followers?: number | null;
}

export interface ReadInsightPost {
  id: string;
  message: string;
  createdTime?: string | null;
  pictureUrl?: string | null;
  impressions?: number | null;
  reach?: number | null;
  reactions: number;
  comments: number;
  shares: number;
  engagement: number;
}

export interface ReadInsightsReport {
  platform: string;
  accountName: string;
  accountId: string;
  days: number;
  availablePlatforms: string[];
  pageViewsSupported: boolean;
  pageViews?: number | null;
  reachSupported: boolean;
  reach?: number | null;
  impressionsSupported: boolean;
  impressions?: number | null;
  engagementSupported: boolean;
  engagement?: number | null;
  followersSupported: boolean;
  followers?: number | null;
  followerGrowth?: number | null;
  trend: ReadInsightPoint[];
  posts: ReadInsightPost[];
  notes: string[];
}

export interface PageEventItem {
  id: string;
  name: string;
  description?: string | null;
  startTime?: string | null;
  endTime?: string | null;
  timezone?: string | null;
  isCanceled: boolean;
  isOnline?: boolean | null;
  placeName?: string | null;
  coverUrl?: string | null;
  ticketUri?: string | null;
  attendingCount?: number | null;
  interestedCount?: number | null;
  eventName?: string | null;
  currency?: string | null;
  value?: number | null;
  sample?: boolean;
}

export interface PageEventsReport {
  pageId: string;
  pageName: string;
  timeFilter: string;
  permission: string;
  events: PageEventItem[];
}

export const PLATFORM_COLORS: Record<string, string> = {
  facebook: '#1877F2',
  instagram: '#E4405F',
  whatsapp: '#25D366',
  tiktok: '#010101',
  youtube: '#FF0000',
  linkedin: '#0A66C2',
  twitter: '#0F1419',
  x: '#0F1419'
};

export interface YouTubeSyncResult {
  platformCode: string;
  menuType: string;
  fetched: number;
  stored: number;
  updated: number;
  skipped: number;
  message?: string;
}

export type PlatformSyncResult = YouTubeSyncResult;

export interface PublicPage {
  id?: string;
  name: string;
  category?: string;
  about?: string;
  fanCount?: number;
  followersCount?: number;
  link?: string;
}

export interface YouTubePostStatistics {
  postId: string;
  externalPostId?: string;
  title: string;
  description?: string;
  thumbnailUrl?: string;
  permalink?: string;
  viewCount: number;
  likeCount: number;
  commentCount: number;
  shareCount: number;
  publishedAt?: string;
  refreshedAt?: string;
}
