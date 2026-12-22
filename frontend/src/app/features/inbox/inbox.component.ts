import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subscription } from 'rxjs';
import { ProcessApiService } from '../../core/services/process-api.service';
import { ProcessRouteService } from '../../core/services/process-route.service';
import { InboxRealtimeService } from '../../core/services/inbox-realtime.service';
import { ProcessMenuType } from '../../core/config/process.config';
import {
  ApiResponse,
  FacebookInboxUserProfile,
  InboxItem,
  InboxPostMeta,
  PLATFORM_COLORS
} from '../../core/models/api.models';
import { environment } from '../../../environments/environment';

export interface MessageConversation {
  key: string;
  authorName: string;
  authorId?: string;
  platformCode: string;
  lastContent: string;
  lastAt: string;
  unreadCount: number;
  items: InboxItem[];
  menuType?: string;
  pageId?: string;
  accountId?: string;
  phone?: string;
}

export interface CommentPostThread {
  key: string;
  platformCode: string;
  post: InboxPostMeta;
  comments: InboxItem[];
  lastAt: string;
  unreadCount: number;
  menuType?: string;
  pageId?: string;
  accountId?: string;
}

/** One rendered chat bubble, grouped the way Messenger and Instagram stack consecutive messages. */
export interface ChatBubble {
  id: string;
  content: string;
  at: string;
  outgoing: boolean;
  authorName: string;
  /** Day heading shown above this bubble when the date changes. */
  dateLabel: string | null;
  isGroupStart: boolean;
  isGroupEnd: boolean;
  replyToAuthor?: string;
  replyToContent?: string;
  /** Delivery hint under the newest outgoing bubble. */
  status: string | null;
}

/** A top-level comment with its replies, mirroring the Facebook / Instagram layout. */
export interface CommentNode {
  comment: InboxItem;
  replies: InboxItem[];
  repliesExpanded: boolean;
}

@Component({
  selector: 'app-inbox',
  standalone: true,
  imports: [DatePipe, DecimalPipe, FormsModule, MatButtonModule, MatIconModule, MatTooltipModule],
  templateUrl: './inbox.component.html',
  styleUrl: './inbox.component.scss'
})
export class InboxComponent implements OnInit, OnDestroy {
  private readonly processApi = inject(ProcessApiService);
  private readonly processRoute = inject(ProcessRouteService);
  private readonly realtime = inject(InboxRealtimeService);
  private realtimeSub?: Subscription;
  private whatsappHiTimer: ReturnType<typeof setTimeout> | null = null;

  private static readonly DEMO_WA_CONVERSATION_ID = 'demo-wa-static';
  private static readonly DEMO_WA_HI_ID = 'demo-wa-hi';
  private static readonly DEMO_WA_NAME = 'Umair Khan';
  private static readonly DEMO_WA_PHONE = '+923462359301';
  private static readonly DEMO_WA_PEER_ID = '923462359301';

  readonly items = signal<InboxItem[]>([]);
  readonly platformCode = signal<string | null>(null);
  readonly mode = signal<'messages' | 'comments'>('messages');
  readonly selectedKey = signal<string | null>(null);
  readonly listQuery = signal('');
  readonly replyText = signal('');
  readonly replyTargetCommentId = signal<string | null>(null);
  readonly replyTargetAuthor = signal<string | null>(null);
  readonly expandedReplies = signal<Record<string, boolean>>({});
  readonly replyTargetMessageId = signal<string | null>(null);
  readonly profileOpen = signal(false);
  readonly profileLoading = signal(false);
  readonly profileError = signal('');
  readonly profile = signal<FacebookInboxUserProfile | null>(null);
  /** Set when the profile image URL fails to load, so the popup falls back to initials. */
  readonly profilePhotoFailed = signal(false);
  readonly profileIdCopied = signal(false);
  readonly banner = signal('');
  readonly sending = signal(false);
  readonly colors = PLATFORM_COLORS;

  readonly platformFilters = [
    { code: null as string | null, label: 'All', icon: 'apps' },
    { code: 'facebook', label: 'Facebook', icon: 'facebook' },
    { code: 'instagram', label: 'Instagram', icon: 'photo_camera' },
    { code: 'youtube', label: 'YouTube', icon: 'smart_display' },
    { code: 'whatsapp', label: 'WhatsApp', icon: 'chat' }
  ];

  readonly showCommentsMode = computed(() => this.platformCode() !== 'whatsapp');

  readonly showMessagesMode = computed(() => this.platformCode() !== 'youtube');

  readonly supportsCommentReplies = computed(() => {
    const code = this.selectedCommentThread()?.platformCode ?? this.platformCode();
    return code !== 'whatsapp';
  });

  readonly filteredItems = computed(() => {
    const code = this.platformCode();
    const kind = this.mode() === 'comments' ? 'comment' : 'message';
    return this.items().filter(i =>
      i.itemKind === kind &&
      this.matchesPlatform(i.platformCode, code) &&
      !(kind === 'message' && i.platformCode === 'youtube')
    );
  });

  readonly messageConversations = computed(() => {
    const customerNames = new Map<string, string>();
    for (const item of this.filteredItems()) {
      if (item.itemKind !== 'message' || item.isOutgoing || !item.conversationId) continue;
      customerNames.set(
        this.messageConversationKey(item),
        item.authorName || item.authorId || 'Customer'
      );
    }

    const grouped = new Map<string, MessageConversation>();
    for (const item of this.filteredItems()) {
      if (item.itemKind !== 'message') continue;
      const key = this.messageConversationKey(item);
      const existing = grouped.get(key);
      if (!existing) {
        grouped.set(key, {
          key,
          authorName: item.isOutgoing
            ? (customerNames.get(key) || item.authorId || 'Instagram user')
            : (item.authorName || 'Customer'),
          authorId: item.isOutgoing ? undefined : item.authorId,
          platformCode: item.platformCode,
          lastContent: item.content,
          lastAt: item.receivedAt,
          unreadCount: item.isRead || item.isOutgoing ? 0 : 1,
          items: [item],
          menuType: item.menuType,
          pageId: item.pageId,
          accountId: item.accountId,
          phone: item.conversationId === InboxComponent.DEMO_WA_CONVERSATION_ID
            ? InboxComponent.DEMO_WA_PHONE
            : undefined
        });
      } else {
        existing.items.push(item);
        if (!item.isOutgoing && item.authorName) {
          existing.authorName = item.authorName;
          existing.authorId = item.authorId;
        }
        if (item.conversationId === InboxComponent.DEMO_WA_CONVERSATION_ID) {
          existing.phone = InboxComponent.DEMO_WA_PHONE;
        }
        if (!item.isRead && !item.isOutgoing) existing.unreadCount += 1;
        if (new Date(item.receivedAt) > new Date(existing.lastAt)) {
          existing.lastContent = item.content;
          existing.lastAt = item.receivedAt;
        }
        if (item.menuType) existing.menuType = item.menuType;
        if (item.pageId) existing.pageId = item.pageId;
        if (item.accountId) existing.accountId = item.accountId;
      }
    }

    const q = this.listQuery().trim().toLowerCase();
    return [...grouped.values()]
      .filter(c =>
        !q ||
        c.authorName.toLowerCase().includes(q) ||
        (c.phone ?? '').toLowerCase().includes(q) ||
        c.lastContent.toLowerCase().includes(q)
      )
      .sort((a, b) => +new Date(b.lastAt) - +new Date(a.lastAt));
  });

  readonly commentThreads = computed(() => {
    const grouped = new Map<string, CommentPostThread>();
    for (const item of this.filteredItems()) {
      if (item.itemKind !== 'comment' || !item.post) continue;
      const key = `post:${item.platformCode}:${item.post.postId}`;
      const existing = grouped.get(key);
      if (!existing) {
        grouped.set(key, {
          key,
          platformCode: item.platformCode,
          post: item.post,
          comments: [item],
          lastAt: item.receivedAt,
          unreadCount: item.isRead ? 0 : 1,
          menuType: item.menuType,
          pageId: item.pageId,
          accountId: item.accountId
        });
      } else {
        existing.comments.push(item);
        if (!item.isRead) existing.unreadCount += 1;
        if (new Date(item.receivedAt) > new Date(existing.lastAt)) {
          existing.lastAt = item.receivedAt;
        }
        if (item.menuType) existing.menuType = item.menuType;
        if (item.pageId) existing.pageId = item.pageId;
        if (item.accountId) existing.accountId = item.accountId;
      }
    }

    const q = this.listQuery().trim().toLowerCase();
    return [...grouped.values()]
      .filter(t =>
        !q ||
        t.post.pageName.toLowerCase().includes(q) ||
        t.post.postText.toLowerCase().includes(q) ||
        t.comments.some(c => c.content.toLowerCase().includes(q) || c.authorName.toLowerCase().includes(q))
      )
      .sort((a, b) => +new Date(b.lastAt) - +new Date(a.lastAt));
  });

  readonly selectedMessage = computed(() => {
    const key = this.selectedKey();
    if (!key?.startsWith('msg:')) return null;
    return this.messageConversations().find(c => c.key === key) ?? null;
  });

  readonly selectedCommentThread = computed(() => {
    const key = this.selectedKey();
    if (!key?.startsWith('post:')) return null;
    return this.commentThreads().find(t => t.key === key) ?? null;
  });

  /**
   * Groups replies under the top-level comment they answer. Facebook and Instagram both allow
   * a single level of nesting, so a reply to a reply is shown against the same root comment.
   */
  readonly commentTree = computed((): CommentNode[] => {
    const thread = this.selectedCommentThread();
    if (!thread) return [];

    const byId = new Map(thread.comments.map(c => [c.id, c]));
    const oldestFirst = [...thread.comments]
      .sort((a, b) => +new Date(a.receivedAt) - +new Date(b.receivedAt));

    const rootIdOf = (item: InboxItem): string => {
      let current = item;
      let guard = 0;
      while (current.parentId && byId.has(current.parentId) && guard++ < 20) {
        current = byId.get(current.parentId)!;
      }
      return current.id;
    };

    const nodes = new Map<string, CommentNode>();
    for (const comment of oldestFirst) {
      const isReply = !!comment.parentId && byId.has(comment.parentId);
      if (!isReply) {
        nodes.set(comment.id, { comment, replies: [], repliesExpanded: false });
      }
    }

    for (const comment of oldestFirst) {
      if (!comment.parentId || !byId.has(comment.parentId)) continue;
      const node = nodes.get(rootIdOf(comment));
      if (node) {
        node.replies.push(comment);
      } else {
        nodes.set(comment.id, { comment, replies: [], repliesExpanded: false });
      }
    }

    const expanded = this.expandedReplies();
    return [...nodes.values()].map(node => ({
      ...node,
      repliesExpanded: expanded[node.comment.id] ?? node.replies.length <= 2
    }));
  });

  readonly commentCount = computed(() =>
    this.commentTree().reduce((total, node) => total + 1 + node.replies.length, 0)
  );

  readonly messageThread = computed((): ChatBubble[] => {
    const conv = this.selectedMessage();
    if (!conv) return [];

    const ordered = [...conv.items]
      .sort((a, b) => +new Date(a.receivedAt) - +new Date(b.receivedAt));
    const lastOutgoingId = [...ordered].reverse().find(i => i.isOutgoing)?.id ?? null;

    // Messenger starts a new bubble group when the sender changes or after a five minute gap.
    const groupWindowMs = 5 * 60 * 1000;
    const sameGroup = (a: InboxItem | undefined, b: InboxItem): boolean =>
      !!a &&
      !!a.isOutgoing === !!b.isOutgoing &&
      Math.abs(+new Date(b.receivedAt) - +new Date(a.receivedAt)) <= groupWindowMs;

    return ordered.map((item, index) => {
      const previous = ordered[index - 1];
      const next = ordered[index + 1];
      const dayChanged = !previous || !this.isSameDay(previous.receivedAt, item.receivedAt);

      return {
        id: item.id,
        content: item.content,
        at: item.receivedAt,
        outgoing: !!item.isOutgoing,
        authorName: item.isOutgoing ? 'You' : item.authorName || conv.authorName,
        dateLabel: dayChanged ? this.dayLabel(item.receivedAt) : null,
        isGroupStart: dayChanged || !sameGroup(previous, item),
        isGroupEnd: !next || !this.isSameDay(item.receivedAt, next.receivedAt) || !sameGroup(item, next),
        replyToAuthor: item.replyToAuthor,
        replyToContent: item.replyToContent,
        status: item.id === lastOutgoingId ? 'Sent' : null
      };
    });
  });

  readonly replyTargetMessage = computed(() => {
    const id = this.replyTargetMessageId();
    if (!id) return null;
    return this.selectedMessage()?.items.find(i => i.id === id) ?? null;
  });

  ngOnInit(): void {
    this.reload();
    this.realtimeSub = this.realtime.item$.subscribe((item) => this.upsertItem(item));
    void this.realtime.start().catch(() => {
      this.banner.set('Live updates unavailable. Refresh Inbox to pull new webhook items.');
    });
  }

  ngOnDestroy(): void {
    this.clearWhatsAppHiDemo();
    this.realtimeSub?.unsubscribe();
    void this.realtime.stop();
  }

  /** WhatsApp static demo in every module: incoming Hi after 10s, replies stay local. */
  private isWhatsAppDemo(): boolean {
    return this.platformCode() === 'whatsapp' && this.mode() === 'messages';
  }

  private clearWhatsAppHiDemo(): void {
    if (this.whatsappHiTimer) {
      clearTimeout(this.whatsappHiTimer);
      this.whatsappHiTimer = null;
    }
  }

  private scheduleWhatsAppHiDemo(): void {
    this.clearWhatsAppHiDemo();
    if (!this.isWhatsAppDemo()) return;

    this.whatsappHiTimer = setTimeout(() => {
      this.whatsappHiTimer = null;
      if (!this.isWhatsAppDemo()) return;

      this.upsertItem({
        id: InboxComponent.DEMO_WA_HI_ID,
        itemKind: 'message',
        platformCode: 'whatsapp',
        externalId: InboxComponent.DEMO_WA_HI_ID,
        authorName: InboxComponent.DEMO_WA_NAME,
        authorId: InboxComponent.DEMO_WA_PEER_ID,
        content: 'Hi',
        isHidden: false,
        isRead: false,
        isOutgoing: false,
        conversationId: InboxComponent.DEMO_WA_CONVERSATION_ID,
        receivedAt: new Date().toISOString(),
        menuType: this.processRoute.currentMenuType()
      });
      this.selectedKey.set(`msg:whatsapp:${InboxComponent.DEMO_WA_CONVERSATION_ID}`);
    }, 10_000);
  }

  private normalizeInboxItem(item: InboxItem): InboxItem {
    return {
      ...item,
      id: String(item.id),
      itemKind: (item.itemKind || '').toLowerCase(),
      platformCode: (item.platformCode || '').toLowerCase(),
      conversationId: item.conversationId ? String(item.conversationId) : undefined,
      receivedAt: item.receivedAt || new Date().toISOString()
    };
  }

  /** Group messages by conversation id so outbound replies stay in the same sidebar thread. */
  private messageConversationKey(item: InboxItem): string {
    if (item.conversationId) {
      return `msg:${item.platformCode}:${item.conversationId}`;
    }

    const peerId = item.isOutgoing ? undefined : (item.authorId || item.authorName);
    return peerId
      ? `msg:${item.platformCode}:peer:${peerId}`
      : `msg:${item.platformCode}:orphan:${item.id}`;
  }

  private upsertItem(item: InboxItem): void {
    const currentMenu = this.processRoute.currentMenuType();
    if (item.menuType && item.menuType !== currentMenu) return;

    const normalized = this.normalizeInboxItem(item);
    this.items.update((list) => {
      const existing = list.findIndex((row) =>
        row.id === normalized.id ||
        (!!normalized.externalId && row.externalId === normalized.externalId)
      );
      if (existing >= 0) {
        const next = [...list];
        next[existing] = { ...next[existing], ...normalized };
        return next;
      }
      return [normalized, ...list];
    });

    if (normalized.itemKind === 'message' && this.mode() === 'comments' && this.showMessagesMode()) {
      this.mode.set('messages');
      this.selectedKey.set(null);
    }

    if (!this.selectedKey()) {
      this.autoSelectFirst();
    }
  }

  private matchesPlatform(itemCode: string | undefined, filter: string | null): boolean {
    if (!filter) return true;
    if (itemCode === filter) return true;
    return filter === 'instagram' && itemCode === 'instagram_login';
  }

  setPlatform(code: string | null): void {
    this.platformCode.set(code);
    if (code === 'whatsapp' || code === 'instagram') this.mode.set('messages');
    if (code === 'youtube') this.mode.set('comments');
    this.selectedKey.set(null);
    if (code === 'whatsapp') {
      this.scheduleWhatsAppHiDemo();
    } else {
      this.clearWhatsAppHiDemo();
    }
    queueMicrotask(() => this.autoSelectFirst());
  }

  setMode(mode: 'messages' | 'comments'): void {
    if (mode === 'comments' && !this.showCommentsMode()) return;
    if (mode === 'messages' && !this.showMessagesMode()) return;
    this.mode.set(mode);
    this.selectedKey.set(null);
    queueMicrotask(() => this.autoSelectFirst());
  }

  reload(): void {
    this.processApi.getInbox(this.processRoute.currentMenuType()).subscribe({
      next: (res: ApiResponse<InboxItem[]>) => {
        const items = (res.data || []).map((item) => this.normalizeInboxItem(item));
        this.items.set(items);
        this.banner.set('');
        if (this.mode() === 'comments'
          && items.some(item => item.itemKind === 'message')
          && !items.some(item => item.itemKind === 'comment')
          && this.showMessagesMode()) {
          this.mode.set('messages');
        }
        this.autoSelectFirst();
        this.hydrateCommentMedia(items);
        if (this.isWhatsAppDemo()) this.scheduleWhatsAppHiDemo();
      },
      error: () => {
        this.items.set([]);
        this.banner.set('Inbox API is unavailable. Live Instagram data could not be loaded.');
        this.autoSelectFirst();
        if (this.isWhatsAppDemo()) this.scheduleWhatsAppHiDemo();
      }
    });
  }

  private hydrateCommentMedia(items: InboxItem[]): void {
    const seen = new Set<string>();
    for (const item of items) {
      const facebook = this.matchesPlatform(item.platformCode, 'facebook');
      const instagram = this.matchesPlatform(item.platformCode, 'instagram');
      if (item.itemKind !== 'comment' || (!facebook && !instagram) || !item.post?.postId) {
        continue;
      }
      if (this.isLocalInboxImage(item.post.postImageUrl)) {
        continue;
      }
      if (!facebook && this.isDisplayableInboxImage(item.post.postImageUrl)) {
        continue;
      }

      const menu = (item.menuType || this.processRoute.currentMenuType()) as ProcessMenuType;
      const key = `${menu}:${item.post.postId}`;
      if (seen.has(key)) continue;
      seen.add(key);
      this.loadInboxPostImage(menu, item.post.postId);
    }
  }

  hydratePostMedia(thread: CommentPostThread): void {
    if (!thread.post?.postId) return;
    const menu = (thread.menuType ?? this.processRoute.currentMenuType()) as ProcessMenuType;
    this.loadInboxPostImage(menu, thread.post.postId);
  }

  private loadInboxPostImage(menu: ProcessMenuType, postId: string): void {
    this.processApi.getInboxMedia(menu, postId).subscribe({
      next: blob => {
        if (!blob?.size || blob.type.includes('json')) return;
        const url = URL.createObjectURL(blob);
        this.items.update(list => list.map(entry => {
          if (entry.post?.postId !== postId) return entry;
          return { ...entry, post: { ...entry.post, postImageUrl: url } };
        }));
      },
      error: () => undefined
    });
  }

  private isLocalInboxImage(url?: string | null): boolean {
    if (!url) return false;
    return url.startsWith('blob:') || url.startsWith('/publish-cache/') || url.includes('/publish-cache/');
  }

  private isDisplayableInboxImage(url?: string | null): boolean {
    if (!url) return false;
    if (url.startsWith('blob:') || url.startsWith('/publish-cache/') || url.includes('/publish-cache/')) {
      return true;
    }
    return !/cdninstagram\.com|instagram\.f|\/t51\./i.test(url);
  }

  private autoSelectFirst(): void {
    if (this.selectedKey()) return;
    if (this.mode() === 'comments') {
      const first = this.commentThreads()[0];
      if (first) this.selectedKey.set(first.key);
    } else {
      const first = this.messageConversations()[0];
      if (first) this.selectedKey.set(first.key);
    }
  }

  selectMessage(conv: MessageConversation): void {
    this.selectedKey.set(conv.key);
    this.replyText.set('');
    this.replyTargetMessageId.set(null);
    const conversationId = conv.items.find((item) => item.conversationId)?.conversationId;
    if (conversationId === InboxComponent.DEMO_WA_CONVERSATION_ID) {
      this.items.update((items) =>
        items.map((item) => item.conversationId === conversationId ? { ...item, isRead: true } : item)
      );
      return;
    }
    if (conversationId && conv.unreadCount > 0) {
      this.processApi.markRead(this.processRoute.currentMenuType(), conversationId).subscribe({
        next: () => this.items.update((items) =>
          items.map((item) => item.conversationId === conversationId ? { ...item, isRead: true } : item)
        )
      });
    }
  }

  selectCommentThread(thread: CommentPostThread): void {
    this.selectedKey.set(thread.key);
    this.replyText.set('');
    this.replyTargetCommentId.set(null);
    this.replyTargetAuthor.set(null);
    this.expandedReplies.set({});
  }

  canOpenFacebookProfile(
    item: Pick<InboxItem, 'id' | 'platformCode' | 'isOutgoing' | 'authorId'> | MessageConversation | null | undefined
  ): boolean {
    if (!item || !this.matchesPlatform(item.platformCode, 'facebook')) return false;
    if ('items' in item) {
      // The backend can resolve the sender from any inbound message id, even without authorId.
      return !!item.authorId || item.items.some(row => !row.isOutgoing && (!!row.authorId || this.isStoredId(row.id)));
    }
    return !item.isOutgoing && (!!item.authorId || this.isStoredId(item.id));
  }

  /** Only server rows (GUIDs) can be looked up by id; local/demo rows cannot. */
  private isStoredId(id: string | undefined): boolean {
    return !!id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id);
  }

  openFacebookProfile(
    event: Event,
    options: { facebookUserId?: string | null; itemId?: string; itemKind: 'comment' | 'message' }
  ): void {
    event.stopPropagation();
    event.preventDefault();
    const facebookUserId = options.facebookUserId?.trim();
    if (!facebookUserId && !options.itemId) return;

    this.profileOpen.set(true);
    this.profileLoading.set(true);
    this.profileError.set('');
    this.profile.set(null);
    this.profilePhotoFailed.set(false);
    this.profileIdCopied.set(false);

    this.processApi.getFacebookUserProfile(this.processRoute.currentMenuType(), {
      facebookUserId: facebookUserId || undefined,
      itemId: options.itemId,
      itemKind: options.itemKind
    }).subscribe({
      next: res => {
        this.profileLoading.set(false);
        if (!res.success || !res.data) {
          this.profileError.set(res.message || 'Facebook profile could not be loaded.');
          return;
        }
        this.profile.set(res.data);
      },
      error: () => {
        this.profileLoading.set(false);
        this.profileError.set('Facebook profile could not be loaded.');
      }
    });
  }

  openFacebookMessageProfile(event: Event, conv: MessageConversation): void {
    if (!this.canOpenFacebookProfile(conv)) return;
    const inbound = [...conv.items].reverse().find(item => !item.isOutgoing && item.authorId)
      ?? [...conv.items].reverse().find(item => !item.isOutgoing && this.isStoredId(item.id));
    this.openFacebookProfile(event, {
      facebookUserId: conv.authorId || inbound?.authorId,
      itemId: this.isStoredId(inbound?.id) ? inbound?.id : undefined,
      itemKind: 'message'
    });
  }

  openFacebookCommentProfile(event: Event, comment: InboxItem): void {
    if (!this.canOpenFacebookProfile(comment)) return;
    this.openFacebookProfile(event, {
      facebookUserId: comment.authorId,
      itemId: this.isStoredId(comment.id) ? comment.id : undefined,
      itemKind: 'comment'
    });
  }

  closeFacebookProfile(): void {
    this.profileOpen.set(false);
    this.profileLoading.set(false);
    this.profileError.set('');
    this.profile.set(null);
  }

  /** profile_pic is the 1024px image; picture is only ~50px, so prefer profile_pic. */
  profilePicture(profile: FacebookInboxUserProfile | null): string | null {
    if (!profile || this.profilePhotoFailed()) return null;
    return profile.profilePic || profile.pictureUrl || null;
  }

  onProfilePhotoError(): void {
    this.profilePhotoFailed.set(true);
  }

  copyProfileId(id: string): void {
    if (!id || !navigator.clipboard) return;
    void navigator.clipboard.writeText(id).then(() => {
      this.profileIdCopied.set(true);
      setTimeout(() => this.profileIdCopied.set(false), 1500);
    });
  }

  profileDisplayName(profile: FacebookInboxUserProfile): string {
    if (profile.name?.trim()) return profile.name.trim();
    const parts = [profile.firstName, profile.lastName].filter(part => !!part?.trim());
    return parts.length ? parts.join(' ') : 'Facebook user';
  }

  beginCommentReply(comment: InboxItem): void {
    this.replyTargetCommentId.set(comment.id);
    this.replyTargetAuthor.set(comment.isOutgoing ? 'You' : comment.authorName || 'comment');
    this.replyText.set('');

    // Keep the thread the reply lands in open while composing.
    const rootId = this.rootCommentId(comment);
    this.expandedReplies.update(map => ({ ...map, [rootId]: true }));

    queueMicrotask(() => {
      const el = document.querySelector<HTMLTextAreaElement>('.composer.light textarea');
      el?.focus();
    });
  }

  clearCommentReplyTarget(): void {
    this.replyTargetCommentId.set(null);
    this.replyTargetAuthor.set(null);
  }

  beginMessageReply(bubble: ChatBubble): void {
    this.replyTargetMessageId.set(bubble.id);
    queueMicrotask(() => {
      const el = document.querySelector<HTMLTextAreaElement>('.composer.chat textarea');
      el?.focus();
    });
  }

  clearMessageReplyTarget(): void {
    this.replyTargetMessageId.set(null);
  }

  private isSameDay(a: string, b: string): boolean {
    const first = new Date(a);
    const second = new Date(b);
    return first.getFullYear() === second.getFullYear()
      && first.getMonth() === second.getMonth()
      && first.getDate() === second.getDate();
  }

  private dayLabel(at: string): string {
    const date = new Date(at);
    const today = new Date();
    const yesterday = new Date(today);
    yesterday.setDate(today.getDate() - 1);

    if (this.isSameDay(at, today.toISOString())) return 'Today';
    if (this.isSameDay(at, yesterday.toISOString())) return 'Yesterday';
    return date.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
  }

  toggleReplies(node: CommentNode): void {
    const id = node.comment.id;
    const current = node.repliesExpanded;
    this.expandedReplies.update(map => ({ ...map, [id]: !current }));
  }

  private rootCommentId(comment: InboxItem): string {
    const thread = this.selectedCommentThread();
    if (!thread) return comment.id;
    const byId = new Map(thread.comments.map(c => [c.id, c]));
    let current = comment;
    let guard = 0;
    while (current.parentId && byId.has(current.parentId) && guard++ < 20) {
      current = byId.get(current.parentId)!;
    }
    return current.id;
  }

  initials(name: string): string {
    const parts = (name || '?').trim().split(/\s+/).slice(0, 2);
    return parts.map(p => p[0]?.toUpperCase() || '').join('') || '?';
  }

  color(code: string): string {
    return this.colors[code?.toLowerCase()] || '#64748B';
  }

  mediaSrc(url?: string | null): string {
    if (!url) return '';
    if (url.startsWith('/publish-cache/')) {
      return `${environment.apiUrl.replace(/\/api\/?$/, '')}${url}`;
    }
    return url;
  }

  platformIcon(code: string): string {
    switch (code?.toLowerCase()) {
      case 'facebook': return 'facebook';
      case 'instagram': return 'photo_camera';
      case 'youtube': return 'smart_display';
      case 'whatsapp': return 'chat';
      default: return 'public';
    }
  }

  formatCount(n: number): string {
    if (n >= 1000) return `${(n / 1000).toFixed(n >= 10000 ? 0 : 1)}K`;
    return String(n);
  }

  onComposerKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') {
      event.preventDefault();
      this.sendReply();
    }
  }

  sendReply(): void {
    const text = this.replyText().trim();
    if (!text || this.sending()) return;

    if (this.mode() === 'messages') {
      const conv = this.selectedMessage();
      if (!conv) return;

      if (this.isWhatsAppDemo()) {
        const quoted = this.replyTargetMessage();
        const conversationId = conv.items.find((item) => item.conversationId)?.conversationId
          ?? InboxComponent.DEMO_WA_CONVERSATION_ID;
        const replyId = `demo-wa-out-${Date.now()}`;
        this.upsertItem({
          id: replyId,
          itemKind: 'message',
          platformCode: 'whatsapp',
          externalId: replyId,
          authorName: 'You',
          authorId: InboxComponent.DEMO_WA_PEER_ID,
          content: text,
          isHidden: false,
          isRead: true,
          isOutgoing: true,
          conversationId,
          receivedAt: new Date().toISOString(),
          replyToId: quoted?.id,
          replyToAuthor: quoted ? (quoted.isOutgoing ? 'You' : quoted.authorName) : undefined,
          replyToContent: quoted?.content,
          menuType: this.processRoute.currentMenuType()
        });
        this.replyText.set('');
        this.clearMessageReplyTarget();
        this.banner.set('');
        return;
      }

      const latest = [...conv.items].sort((a, b) => +new Date(b.receivedAt) - +new Date(a.receivedAt))[0];
      if (!latest) return;
      const quoted = this.replyTargetMessage();
      this.sending.set(true);
      const conversationId = conv.items.find((item) => item.conversationId)?.conversationId;
      this.processApi.replyMessage(
        this.processRoute.currentMenuType(),
        latest.id,
        text,
        quoted?.id,
        {
          pageId: conv.pageId ?? latest.pageId,
          accountId: conv.accountId ?? latest.accountId
        }
      ).subscribe({
        next: (res) => {
          if (res.success) {
            const messageId = (res.data as { messageId?: string } | null)?.messageId;
            if (messageId && conversationId) {
              this.upsertItem({
                id: String(messageId),
                itemKind: 'message',
                platformCode: conv.platformCode,
                externalId: `pending:${messageId}`,
                authorName: 'You',
                authorId: conv.authorId ?? latest.authorId,
                content: text,
                isHidden: false,
                isRead: true,
                isOutgoing: true,
                conversationId: String(conversationId),
                receivedAt: new Date().toISOString(),
                replyToId: quoted?.id,
                replyToAuthor: quoted ? (quoted.isOutgoing ? 'You' : quoted.authorName) : undefined,
                replyToContent: quoted?.content,
                menuType: conv.menuType ?? latest.menuType,
                pageId: conv.pageId ?? latest.pageId,
                accountId: conv.accountId ?? latest.accountId
              });
            }
            this.replyText.set('');
            this.clearMessageReplyTarget();
            this.banner.set('');
          } else {
            this.banner.set(res.message || 'Reply failed');
          }
          this.sending.set(false);
        },
        error: (err: { error?: { message?: string } }) => {
          this.banner.set(err?.error?.message || 'Reply failed');
          this.sending.set(false);
        }
      });
      return;
    }

    const thread = this.selectedCommentThread();
    if (!thread) return;

    const targetId = this.replyTargetCommentId();
    const target = targetId
      ? thread.comments.find(c => c.id === targetId)
      : [...thread.comments]
          .filter(c => !c.isOutgoing)
          .sort((a, b) => +new Date(b.receivedAt) - +new Date(a.receivedAt))[0]
        ?? [...thread.comments].sort((a, b) => +new Date(b.receivedAt) - +new Date(a.receivedAt))[0];

    if (!target) {
      this.banner.set('No comment available to reply to.');
      return;
    }

    const rootId = this.rootCommentId(target);
    const menuType = (thread.menuType ?? target.menuType ?? this.processRoute.currentMenuType()) as ProcessMenuType;
    this.sending.set(true);
    this.processApi.replyComment(
      menuType,
      target.id,
      text,
      {
        pageId: thread.pageId ?? target.pageId,
        accountId: thread.accountId ?? target.accountId
      }
    ).subscribe({
      next: (res) => {
        if (res.success) {
          const replyId = (res.data as { replyId?: string } | null)?.replyId;
          const item: InboxItem = {
            id: replyId || `local-${Date.now()}`,
            itemKind: 'comment',
            platformCode: thread.platformCode,
            externalId: replyId || `local_${Date.now()}`,
            authorName: 'You',
            content: text,
            isHidden: false,
            isRead: true,
            isOutgoing: true,
            receivedAt: new Date().toISOString(),
            commentLikes: 0,
            replyCount: 0,
            parentId: rootId,
            post: thread.post,
            menuType: thread.menuType ?? target.menuType,
            pageId: thread.pageId ?? target.pageId,
            accountId: thread.accountId ?? target.accountId
          };
          this.upsertItem(item);
          this.expandedReplies.update(map => ({ ...map, [rootId]: true }));
          this.replyText.set('');
          this.clearCommentReplyTarget();
          this.banner.set('');
        } else {
          this.banner.set(res.message || 'Reply failed');
        }
        this.sending.set(false);
      },
      error: (err: { error?: { message?: string } }) => {
        this.banner.set(err?.error?.message || 'Reply failed');
        this.sending.set(false);
      }
    });
  }
}
