import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { displayValue } from '../core/format';
import { FieldError, FieldMeta, MetadataService, PageMeta } from '../core/metadata';
import { NOTIFICATIONS_PAGE_SIZE, NOTIFICATION_LABELS, NotificationItem, NotificationPage, NotificationsService } from '../core/notifications';

const DATETIME: FieldMeta = { field: 'createdAt', label: { key: '', text: '' }, type: 'datetime' };

/**
 * The My notifications page (template `notifications`, design D13): the caller's notifications from the page's data
 * endpoint with `page` and `size=25`, newest first, as cards below `md` and a table from `md`. Message text is shown
 * by interpolation only. A row is marked read only after the server answers.
 */
@Component({
  selector: 'karu-my-notifications',
  imports: [RouterLink],
  template: `
    @let p = page();
    <section data-testid="notifications-page" class="min-w-0">
      <div class="flex flex-wrap items-center gap-2">
        <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>
        @if (result(); as r) {
          @if (r.unread > 0) {
            <button type="button" data-testid="notification-mark-all" class="ml-auto rounded border border-line px-3 py-1 text-sm hover:bg-primary-50 disabled:opacity-40" [disabled]="busy()" (click)="markAll()">{{ labels.markAll.text }}</button>
          }
        }
      </div>

      @if (errors().length) {
        <ul role="alert" data-testid="notifications-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
          @for (e of errors(); track $index) {
            <li>{{ e.message }}</li>
          }
        </ul>
      }

      @if (result(); as r) {
        @if (!r.items.length) {
          <p data-testid="notifications-empty" class="mt-4 rounded-card border border-line bg-surface p-4 text-muted">{{ labels.empty.text }}</p>
        } @else {
          <!-- md and up: a table -->
          <div class="mt-4 hidden overflow-x-auto rounded-card border border-line bg-surface md:block">
            <table class="w-full text-left text-sm" data-testid="notifications-grid">
              <thead>
                <tr>
                  <th class="border-b border-line px-3 py-2 font-semibold text-muted">Notification</th>
                  <th class="border-b border-line px-3 py-2 font-semibold text-muted">Time</th>
                  <th class="border-b border-line px-3 py-2"><span class="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                @for (item of r.items; track item.id) {
                  <tr data-testid="notification-row" [attr.data-notification]="item.id" [attr.data-unread]="!item.readAt" class="hover:bg-primary-50">
                    <td class="border-b border-line px-3 py-2 break-words" data-col="message">
                      @if (!item.readAt) {
                        <span data-testid="notification-unread" title="Unread" aria-label="Unread" class="mr-2 inline-block size-2 rounded-full bg-primary-600"></span>
                      }
                      @if (recordUrl(item); as url) {
                        <a [routerLink]="url" data-testid="notification-link" class="text-link underline hover:text-primary-700" (click)="opened(item)"><span data-testid="notification-text">{{ item.message.text }}</span></a>
                      } @else {
                        <span data-testid="notification-text">{{ item.message.text }}</span>
                      }
                    </td>
                    <td class="border-b border-line px-3 py-2 whitespace-nowrap" data-col="createdAt">{{ time(item) }}</td>
                    <td class="border-b border-line px-3 py-2 text-right">
                      @if (!item.readAt) {
                        <button type="button" data-testid="notification-mark-read" class="rounded border border-line px-3 py-1 hover:bg-primary-50 disabled:opacity-40" [disabled]="busy()" (click)="markRead(item)">{{ labels.markRead.text }}</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <!-- below md: the same items as cards -->
          <ul class="mt-4 flex flex-col gap-2 md:hidden" data-testid="notification-cards">
            @for (item of r.items; track item.id) {
              <li data-testid="notification-card" [attr.data-notification]="item.id" [attr.data-unread]="!item.readAt" class="min-w-0 rounded-card border border-line bg-surface p-3">
                <div class="break-words" data-col="message">
                  @if (!item.readAt) {
                    <span data-testid="notification-unread" title="Unread" aria-label="Unread" class="mr-2 inline-block size-2 rounded-full bg-primary-600"></span>
                  }
                  @if (recordUrl(item); as url) {
                    <a [routerLink]="url" data-testid="notification-link" class="font-semibold text-link underline hover:text-primary-700" (click)="opened(item)"><span data-testid="notification-text">{{ item.message.text }}</span></a>
                  } @else {
                    <span data-testid="notification-text" class="font-semibold">{{ item.message.text }}</span>
                  }
                </div>
                <div class="mt-1 text-sm text-muted" data-col="createdAt">{{ time(item) }}</div>
                @if (!item.readAt) {
                  <button type="button" data-testid="notification-mark-read" class="mt-2 rounded border border-line px-3 py-1 text-sm hover:bg-primary-50 disabled:opacity-40" [disabled]="busy()" (click)="markRead(item)">{{ labels.markRead.text }}</button>
                }
              </li>
            }
          </ul>
        }

        <div class="mt-3 flex flex-wrap items-center justify-between gap-2 text-sm" data-testid="notifications-pager">
          <span data-testid="notifications-pager-status">{{ rangeText() }}</span>
          <span class="flex items-center gap-2">
            <button type="button" data-testid="notifications-prev" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() <= 1 || loading()" (click)="load(pageNo() - 1)">Previous</button>
            <button type="button" data-testid="notifications-next" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() * pageSize >= r.total || loading()" (click)="load(pageNo() + 1)">Next</button>
          </span>
        </div>
      }

      @if (loading()) {
        <p class="mt-2 text-sm text-muted">Loading…</p>
      }
    </section>
  `,
})
export class MyNotificationsTemplate implements OnInit {
  private service = inject(NotificationsService);
  private md = inject(MetadataService);

  readonly page = input.required<PageMeta>();
  protected readonly pageSize = NOTIFICATIONS_PAGE_SIZE;
  protected readonly labels = NOTIFICATION_LABELS;

  protected result = signal<NotificationPage | null>(null);
  protected pageNo = signal(1);
  protected loading = signal(false);
  protected busy = signal(false);
  protected errors = signal<FieldError[]>([]);
  /** Only the newest load may set the result. */
  private sequence = 0;

  protected rangeText = computed(() => {
    const t = this.result()?.total ?? 0;
    if (!t) return 'No notifications';
    const from = (this.pageNo() - 1) * NOTIFICATIONS_PAGE_SIZE + 1;
    return `Notifications ${from}–${Math.min(t, from + NOTIFICATIONS_PAGE_SIZE - 1)} of ${t}`;
  });

  ngOnInit() {
    void this.load(1);
  }

  async load(n: number): Promise<void> {
    const seq = ++this.sequence;
    this.pageNo.set(n);
    this.loading.set(true);
    try {
      const r = await this.service.list(this.page().dataEndpoint, n, NOTIFICATIONS_PAGE_SIZE);
      if (seq !== this.sequence) return;
      this.result.set(r);
      this.errors.set([]);
    } catch (e) {
      if (seq !== this.sequence) return;
      this.errors.set(this.toErrors(e));
    } finally {
      if (seq === this.sequence) this.loading.set(false);
    }
  }

  protected time(i: NotificationItem): string {
    return displayValue(DATETIME, i.createdAt);
  }

  /** The detail page route with the record id, when the item names a detail page that metadata has. */
  protected recordUrl(i: NotificationItem): string | null {
    const name = i.record?.detailPage;
    const target = name ? this.md.page(name) : undefined;
    return target && i.record ? '/' + target.route.replace(':id', encodeURIComponent(String(i.record.id))) : null;
  }

  /** The row's link was activated: the navigation proceeds, and the item is marked read. */
  protected opened(i: NotificationItem): void {
    if (!i.readAt) void this.markRead(i);
  }

  /** Marks one row read; the row changes only after the server answers, a failure shows its message. */
  protected async markRead(i: NotificationItem): Promise<void> {
    this.errors.set([]);
    try {
      const r = await this.service.markRead(i.id);
      this.result.update((cur) =>
        cur ? { ...cur, unread: Math.max(0, cur.unread - 1), items: cur.items.map((x) => (x.id === i.id ? { ...x, readAt: r.readAt } : x)) } : cur,
      );
    } catch (e) {
      this.errors.set(this.toErrors(e));
    }
  }

  protected async markAll(): Promise<void> {
    this.errors.set([]);
    this.busy.set(true);
    try {
      await this.service.markAll();
      const now = new Date().toISOString();
      this.result.update((cur) => (cur ? { ...cur, unread: 0, items: cur.items.map((x) => (x.readAt ? x : { ...x, readAt: now })) } : cur));
    } catch (e) {
      this.errors.set(this.toErrors(e));
    } finally {
      this.busy.set(false);
    }
  }

  private toErrors(e: unknown): FieldError[] {
    const err = e as HttpErrorResponse;
    return err.error?.errors ?? [{ field: null, code: 'error', message: err.message }];
  }
}
