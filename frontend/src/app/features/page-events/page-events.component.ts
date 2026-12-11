import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { PROCESS_MODULE_LIST } from '../../core/config/process.config';
import { PageEventItem, PageEventsReport } from '../../core/models/api.models';
import { ProcessApiService } from '../../core/services/process-api.service';
import { ProcessRouteService } from '../../core/services/process-route.service';

type EventWindow = 'upcoming' | 'past';

@Component({
  selector: 'app-page-events',
  standalone: true,
  imports: [MatIconModule],
  templateUrl: './page-events.component.html',
  styleUrl: './page-events.component.scss'
})
export class PageEventsComponent implements OnInit {
  private readonly api = inject(ProcessApiService);
  private readonly processRoute = inject(ProcessRouteService);

  readonly timeFilter = signal<EventWindow>('upcoming');
  readonly report = signal<PageEventsReport | null>(null);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly windows: { value: EventWindow; label: string }[] = [
    { value: 'upcoming', label: 'Upcoming' },
    { value: 'past', label: 'Past' }
  ];

  readonly processLabel = () =>
    PROCESS_MODULE_LIST.find(module => module.id === this.processRoute.currentMenuType())?.label ?? 'Module';

  readonly activities = computed(() => {
    const live = (this.report()?.events ?? []).filter(event => !event.sample);
    return [...this.sampleActivities(this.timeFilter()), ...live];
  });

  ngOnInit(): void {
    this.load();
  }

  setWindow(value: EventWindow): void {
    if (this.timeFilter() === value) return;
    this.timeFilter.set(value);
    this.load();
  }

  when(event: PageEventItem): string {
    const start = this.formatWhen(event.startTime);
    const end = this.formatWhen(event.endTime);
    if (start && end) return `${start} – ${end}`;
    return start || end || 'Time not set';
  }

  where(event: PageEventItem): string {
    if (event.isOnline) return 'Online';
    return event.placeName || 'Location not set';
  }

  eventLink(id: string): string {
    return `https://www.facebook.com/events/${encodeURIComponent(id)}`;
  }

  money(event: PageEventItem): string {
    if (event.value == null) return '';
    const currency = event.currency || 'USD';
    return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(event.value);
  }

  private sampleActivities(filter: EventWindow): PageEventItem[] {
    const page = this.report()?.pageName || 'this Facebook Page';
    const hour = 60 * 60 * 1000;
    const day = 24 * hour;
    const at = (offsetMs: number) => new Date(Date.now() + offsetMs).toISOString();
    const purpose = 'Page activity for ads targeting, optimization, and reporting.';
    const recent = filter === 'upcoming';

    return [
      {
        id: `sample-purchase-${filter}`,
        name: 'Purchase',
        eventName: 'Purchase',
        description: `Purchase recorded on behalf of ${page}. ${purpose}`,
        startTime: at(recent ? -2 * hour : -12 * day),
        isCanceled: false,
        isOnline: true,
        currency: 'USD',
        value: recent ? 250 : 180,
        sample: true
      },
      {
        id: `sample-cart-${filter}`,
        name: 'Add to cart',
        eventName: 'AddToCart',
        description: `Add-to-cart recorded on behalf of ${page}. ${purpose}`,
        startTime: at(recent ? -5 * hour : -20 * day),
        isCanceled: false,
        isOnline: true,
        currency: 'USD',
        value: recent ? 45 : 32,
        sample: true
      },
      {
        id: `sample-lead-${filter}`,
        name: 'Lead',
        eventName: 'LeadSubmitted',
        description: `Lead recorded on behalf of ${page}. ${purpose}`,
        startTime: at(recent ? -26 * hour : -35 * day),
        isCanceled: false,
        isOnline: true,
        sample: true
      }
    ];
  }

  private load(): void {
    this.loading.set(true);
    this.error.set('');
    this.api.getPageEvents(this.processRoute.currentMenuType(), this.timeFilter()).subscribe({
      next: res => {
        this.loading.set(false);
        if (!res.success || !res.data) {
          this.report.set(null);
          this.error.set(res.message || 'Page events could not be loaded.');
          return;
        }
        this.report.set(res.data);
      },
      error: () => {
        this.loading.set(false);
        this.report.set(null);
        this.error.set('Page events could not be loaded.');
      }
    });
  }

  private formatWhen(value?: string | null): string {
    if (!value) return '';
    const normalized = value.replace(/([+-]\d{2})(\d{2})$/, '$1:$2');
    const date = new Date(normalized);
    if (Number.isNaN(date.getTime())) return value;
    return date.toLocaleString(undefined, {
      month: 'short',
      day: 'numeric',
      year: 'numeric',
      hour: 'numeric',
      minute: '2-digit'
    });
  }
}
