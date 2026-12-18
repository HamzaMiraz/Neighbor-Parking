import { LiveAnnouncer } from '@angular/cdk/a11y';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { Api, ApiError } from '../../core/api';
import { CommunityDetail, ParkingMap, RealtimeEvent, isAdminRole } from '../../core/models';
import { Realtime } from '../../core/realtime';
import { Toasts } from '../../core/ui';

/**
 * State for one open community, provided by the community shell.
 *
 * The HTTP snapshot is authoritative. Realtime events are applied as patches only when their
 * map version is exactly the next one; any gap (missed events, reconnect) triggers a refetch.
 */
@Injectable()
export class CommunityStore {
  private readonly api = inject(Api);
  private readonly realtime = inject(Realtime);
  private readonly toasts = inject(Toasts);
  private readonly router = inject(Router);
  private readonly announcer = inject(LiveAnnouncer);

  readonly id = signal<string | null>(null);
  readonly detail = signal<CommunityDetail | null>(null);
  readonly map = signal<ParkingMap | null>(null);
  readonly loading = signal(true);
  readonly error = signal<ApiError | null>(null);
  /** Increments when memberships change, so member/request lists can reload. */
  readonly membershipVersion = signal(0);
  /** Highest layout version announced by realtime events. */
  private readonly eventLayoutVersion = signal(0);
  /** Latest published layout version known to this tab (from the snapshot or from realtime events). */
  readonly latestLayoutVersion = computed(() => Math.max(this.eventLayoutVersion(), this.detail()?.layoutVersion ?? 0));

  readonly role = computed(() => this.detail()?.role ?? null);
  readonly isAdmin = computed(() => isAdminRole(this.role()));
  readonly isOwner = computed(() => this.role() === 'OWNER');
  readonly counts = computed(() => {
    const cells = this.map()?.cells ?? [];
    let available = 0, occupied = 0;
    for (const c of cells) {
      if (c.type !== 'PARKING') continue;
      if (c.status === 'OCCUPIED') occupied++; else available++;
    }
    return { available, occupied, total: available + occupied };
  });

  private subs = new Subscription();
  private refreshing: Promise<void> | null = null;

  async open(communityId: string): Promise<void> {
    if (this.id() === communityId) return;
    this.close();
    this.id.set(communityId);
    this.loading.set(true);
    this.error.set(null);
    this.detail.set(null);
    this.map.set(null);

    this.subs = new Subscription();
    this.subs.add(this.realtime.events.subscribe(e => this.onEvent(e)));
    this.subs.add(this.realtime.resynced.subscribe(id => id === communityId && void this.refresh()));

    try {
      const [detail, map] = await Promise.all([this.api.community(communityId), this.api.map(communityId)]);
      if (this.id() !== communityId) return;
      this.detail.set(detail.community);
      this.map.set(map);
      // Subscribe after the snapshot; any change in between shows up as a version gap and triggers a refetch.
      const serverVersion = await this.realtime.subscribe(communityId).catch(() => null);
      if (serverVersion !== null && serverVersion > map.mapVersion) void this.refresh();
    } catch (e) {
      this.error.set(ApiError.from(e));
    } finally {
      this.loading.set(false);
    }
  }

  close(): void {
    if (this.refreshTimer) clearTimeout(this.refreshTimer);
    const id = this.id();
    this.subs.unsubscribe();
    if (id) void this.realtime.unsubscribe(id);
    this.id.set(null);
  }

  /** Refetches detail and map (coalesced). */
  refresh(): Promise<void> {
    const id = this.id();
    if (!id) return Promise.resolve();
    this.refreshing ??= (async () => {
      try {
        const [detail, map] = await Promise.all([this.api.community(id), this.api.map(id)]);
        if (this.id() !== id) return;
        this.detail.set(detail.community);
        this.map.set(map);
      } catch (e) {
        const err = ApiError.from(e);
        if (err.status === 404 || err.status === 403) this.accessLost('You no longer have access to this community.');
      } finally {
        this.refreshing = null;
      }
    })();
    return this.refreshing;
  }

  private refreshTimer: ReturnType<typeof setTimeout> | null = null;
  /** Debounced refresh, so a burst of events causes a single refetch. */
  private scheduleRefresh(): void {
    if (this.refreshTimer) clearTimeout(this.refreshTimer);
    this.refreshTimer = setTimeout(() => {
      this.refreshTimer = null;
      void this.refresh();
    }, 400);
  }

  async refreshDetail(): Promise<void> {
    const id = this.id();
    if (!id) return;
    try {
      const { community } = await this.api.community(id);
      if (this.id() === id) this.detail.set(community);
    } catch {
      /* handled by refresh paths */
    }
  }

  private onEvent(evt: RealtimeEvent): void {
    const id = this.id();
    if (!id || evt.communityId !== id) return;
    const map = this.map();

    switch (evt.type) {
      case 'SLOT_OCCUPIED':
      case 'SLOT_RELEASED': {
        if (!map || evt.mapVersion === undefined) return void this.refresh();
        if (evt.mapVersion <= map.mapVersion) return; // already reflected in our snapshot
        if (evt.mapVersion !== map.mapVersion + 1) return void this.refresh(); // gap: missed events
        const occupied = evt.type === 'SLOT_OCCUPIED';
        const o = evt.data?.occupant;
        let label = '';
        const cells = map.cells.map(c => {
          if (c.slotId !== evt.slotId) return c;
          label = c.label ?? '';
          return {
            ...c,
            status: occupied ? ('OCCUPIED' as const) : ('AVAILABLE' as const),
            occupant: occupied && o ? { ...o, isMe: o.userId === map.viewerUserId } : undefined,
          };
        });
        let viewerActiveSlotId = map.viewerActiveSlotId;
        if (occupied && o?.userId === map.viewerUserId) viewerActiveSlotId = evt.slotId;
        if (!occupied && map.viewerActiveSlotId === evt.slotId) viewerActiveSlotId = undefined;
        this.map.set({ ...map, cells, mapVersion: evt.mapVersion, viewerActiveSlotId });
        const d = this.detail();
        if (d) this.detail.set({ ...d, availableSpots: d.availableSpots + (occupied ? -1 : 1), mapVersion: evt.mapVersion });
        if (label) void this.announcer.announce(`Spot ${label} is now ${occupied ? 'occupied' : 'available'}.`, 'polite');
        // Events carry only public occupant fields; admins also see contact details, so fetch them shortly after.
        if (occupied && this.isAdmin()) this.scheduleRefresh();
        return;
      }
      case 'LAYOUT_UPDATED':
        if (typeof evt.data?.layoutVersion === 'number') {
          const v = evt.data.layoutVersion;
          this.eventLayoutVersion.update(cur => Math.max(cur, v));
        }
        if (map && evt.mapVersion !== undefined && evt.mapVersion <= map.mapVersion) return;
        void this.refresh();
        return;
      case 'MEMBERSHIP_UPDATED':
        this.membershipVersion.update(v => v + 1);
        void this.refreshDetail();
        if (evt.data?.kind === 'ROLE_CHANGED' || evt.data?.kind === 'OWNERSHIP_TRANSFERRED') void this.refresh();
        return;
      case 'COMMUNITY_UPDATED':
        if (evt.data?.status === 'ARCHIVED') return this.accessLost('This community was archived by its owner.');
        void this.refreshDetail();
        return;
      case 'ACCESS_REVOKED':
        return this.accessLost(
          evt.data?.reason === 'LEFT' ? 'You left the community.' : 'Your access to this community has ended.',
        );
    }
  }

  private accessLost(message: string): void {
    if (!this.id()) return;
    this.close();
    this.toasts.show(message, 'info', 6000);
    void this.router.navigateByUrl('/');
  }
}
