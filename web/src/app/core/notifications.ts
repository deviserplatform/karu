import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Label, NotificationsMeta } from './metadata';

/**
 * Renderer-owned labels of the notification UI (ADR-0018): keyed `karu.notifications.*`, shown by their `text`.
 */
export const NOTIFICATION_LABELS = {
  bell: { key: 'karu.notifications.bell', text: 'Notifications' },
  empty: { key: 'karu.notifications.empty', text: 'No notifications yet.' },
  markRead: { key: 'karu.notifications.markRead', text: 'Mark as read' },
  markAll: { key: 'karu.notifications.markAll', text: 'Mark all as read' },
} satisfies Record<string, Label>;

export const NOTIFICATIONS_PAGE_SIZE = 25;
/** The bell's polling period while the page is visible. */
export const NOTIFICATIONS_POLL_MS = 30_000;

/** Link of a notification to a record (design D11); `detailPage` is null when the caller may not open it. */
export interface NotificationRecord {
  entity: string;
  id: number | string;
  detailPage: string | null;
}

/** One item of GET /api/notifications. Times are UTC ISO-8601 strings; `readAt` is null while unread. */
export interface NotificationItem {
  id: number;
  definition: string;
  message: Label;
  createdAt: string;
  readAt: string | null;
  record: NotificationRecord | null;
}

export interface NotificationPage {
  items: NotificationItem[];
  total: number;
  unread: number;
  page: number;
  size: number;
}

/** 200 body of POST /api/notifications/{id}/read. */
export interface ReadResult {
  id: number;
  readAt: string;
}

/** The count shown on the bell: `99+` above 99. */
export function countText(n: number): string {
  return n > 99 ? '99+' : String(n);
}

/**
 * The notification endpoints and the bell's unread count (design D13). `start` is called only with a signed-in user
 * and a `notifications` metadata block, so without them no request is made. A 401 from the unread endpoint hides the
 * bell; the sign-in reloads the app, which starts it again.
 */
@Injectable({ providedIn: 'root' })
export class NotificationsService {
  private http = inject(HttpClient);
  private router = inject(Router);

  readonly unread = signal(0);
  /** False after a 401 from the unread endpoint. */
  readonly available = signal(true);
  private config: NotificationsMeta | null = null;
  private started = false;
  /** Set by a 401; it lasts until the next sign-in, which reloads the app. */
  private denied = false;

  start(config: NotificationsMeta): void {
    this.config = config;
    if (!this.started) {
      this.started = true;
      this.router.events.subscribe((e) => {
        if (e instanceof NavigationEnd) void this.refresh();
      });
      window.addEventListener('focus', () => void this.refresh());
      setInterval(() => {
        if (document.visibilityState === 'visible') void this.refresh();
      }, NOTIFICATIONS_POLL_MS);
    }
    void this.refresh();
  }

  async refresh(): Promise<void> {
    const cfg = this.config;
    if (!cfg || this.denied) return;
    try {
      const r = await firstValueFrom(this.http.get<{ count: number }>(cfg.unreadEndpoint));
      if (!this.denied) this.unread.set(r.count);
    } catch (e) {
      if ((e as HttpErrorResponse).status === 401) {
        this.denied = true;
        this.available.set(false);
      }
    }
  }

  /** One page of the caller's notifications from the page's `dataEndpoint`. */
  list(endpoint: string, page: number, size: number): Promise<NotificationPage> {
    return firstValueFrom(this.http.get<NotificationPage>(endpoint, { params: new HttpParams().set('page', page).set('size', size) }));
  }

  /** Marks one notification read, then refreshes the bell. Rejects with the HttpErrorResponse on failure. */
  async markRead(id: number): Promise<ReadResult> {
    try {
      return await firstValueFrom(this.http.post<ReadResult>(`/api/notifications/${encodeURIComponent(String(id))}/read`, {}));
    } finally {
      void this.refresh();
    }
  }

  /** Marks every notification read, then refreshes the bell. */
  async markAll(): Promise<{ marked: number }> {
    const cfg = this.config;
    if (!cfg) return { marked: 0 };
    try {
      return await firstValueFrom(this.http.post<{ marked: number }>(cfg.readAllEndpoint, {}));
    } finally {
      void this.refresh();
    }
  }
}
