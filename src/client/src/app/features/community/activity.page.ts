import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, ApiError } from '../../core/api';
import { AuditEntry, Occupancy, Paged } from '../../core/models';
import { Clock, formatDateTime, formatDuration, formatRelative } from '../../core/ui';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';

type View = 'parking' | 'audit';

const ACTION_FILTERS: { value: string; label: string }[] = [
  { value: '', label: 'All activity' },
  { value: 'CHECK_IN', label: 'Check-ins' },
  { value: 'CHECK_OUT', label: 'Check-outs' },
  { value: 'FORCE_CHECK_IN', label: 'Admin check-ins' },
  { value: 'FORCE_CHECK_OUT', label: 'Admin check-outs' },
  { value: 'JOIN_APPROVED', label: 'Approvals' },
  { value: 'JOIN_REJECTED', label: 'Declined requests' },
  { value: 'MEMBER_REMOVED', label: 'Removals' },
  { value: 'MEMBER_BANNED', label: 'Bans' },
  { value: 'ROLE_CHANGED', label: 'Role changes' },
  { value: 'LAYOUT_UPDATED', label: 'Layout changes' },
];

@Component({
  selector: 'np-activity-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    <div class="toolbar">
      @if (store.isAdmin()) {
        <div class="segmented" role="tablist" aria-label="Activity view">
          <button type="button" role="tab" [class.active]="view() === 'parking'" [attr.aria-selected]="view() === 'parking'" (click)="setView('parking')">Parking history</button>
          <button type="button" role="tab" [class.active]="view() === 'audit'" [attr.aria-selected]="view() === 'audit'" (click)="setView('audit')">Audit log</button>
        </div>
        @if (view() === 'audit') {
          <select class="select filter" aria-label="Filter activity" [ngModel]="action()" (ngModelChange)="action.set($event); page.set(1)">
            @for (f of filters; track f.value) { <option [value]="f.value">{{ f.label }}</option> }
          </select>
        }
      } @else {
        <p class="muted intro">Your parking history in this community. Only you and the administrators can see it.</p>
      }
      <span class="spacer"></span>
      <button class="btn ghost sm" type="button" (click)="load()"><np-icon name="refresh" [size]="15" /> Refresh</button>
    </div>

    @if (loading()) {
      <div class="loading-block"><span class="spinner"></span></div>
    } @else if (error()) {
      <div class="banner error"><np-icon name="alert" /><p>{{ error() }}</p></div>
    } @else if (view() === 'parking') {
      @if (history(); as h) {
        @if (h.items.length) {
          <div class="card card-flush table-wrap">
            <table class="table">
              <thead>
                <tr><th>Spot</th>@if (store.isAdmin()) { <th>Driver</th> }<th>Checked in</th><th>Checked out</th><th>Duration</th></tr>
              </thead>
              <tbody>
                @for (o of h.items; track o.id) {
                  <tr>
                    <td><span class="spot">{{ o.slotName }}</span></td>
                    @if (store.isAdmin()) {
                      <td><strong>{{ o.fullName }}</strong><small>{{ o.vehicleName }}@if (o.licensePlate) { · <span class="mono">{{ o.licensePlate }}</span> }</small></td>
                    }
                    <td>{{ dt(o.checkedInAt) }}@if (o.checkInType === 'ADMIN_FORCE') { <small>by {{ o.checkedInByName ?? 'an admin' }}</small> }</td>
                    <td>
                      @if (o.checkedOutAt) {
                        {{ dt(o.checkedOutAt) }}
                        @if (o.checkoutType && o.checkoutType !== 'SELF') { <small>{{ checkoutLabel(o) }}</small> }
                      } @else {
                        <span class="badge bad">Parked now</span>
                      }
                    </td>
                    <td class="nowrap">{{ duration(o) }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <div class="pager">
            <button class="btn outline sm" type="button" [disabled]="page() <= 1" (click)="page.set(page() - 1)"><np-icon name="chevronLeft" [size]="15" /> Newer</button>
            <span class="muted">Page {{ h.page }} of {{ h.totalPages || 1 }} · {{ h.totalCount }} visits</span>
            <button class="btn outline sm" type="button" [disabled]="page() >= h.totalPages" (click)="page.set(page() + 1)">Older <np-icon name="chevronRight" [size]="15" /></button>
          </div>
        } @else {
          <div class="empty"><div class="empty-icon"><np-icon name="history" /></div><h3>No parking yet</h3><p>Visits appear here after the first check-in.</p></div>
        }
      }
    } @else {
      @if (audit(); as a) {
        @if (a.items.length) {
          <ol class="timeline">
            @for (e of a.items; track e.id) {
              <li>
                <span class="dot" [class]="'dot ' + tone(e.action)"><np-icon [name]="icon(e.action)" [size]="14" /></span>
                <div>
                  <p>{{ describe(e) }}</p>
                  <small class="muted" [title]="dt(e.createdAt)">{{ relative(e.createdAt) }} · {{ dt(e.createdAt) }}</small>
                </div>
              </li>
            }
          </ol>
          <div class="pager">
            <button class="btn outline sm" type="button" [disabled]="page() <= 1" (click)="page.set(page() - 1)"><np-icon name="chevronLeft" [size]="15" /> Newer</button>
            <span class="muted">Page {{ a.page }} of {{ a.totalPages || 1 }}</span>
            <button class="btn outline sm" type="button" [disabled]="page() >= a.totalPages" (click)="page.set(page() + 1)">Older <np-icon name="chevronRight" [size]="15" /></button>
          </div>
        } @else {
          <div class="empty"><div class="empty-icon"><np-icon name="activity" /></div><h3>Nothing recorded</h3><p>Try a different filter.</p></div>
        }
      }
    }
  `,
  styles: `
    .toolbar { display: flex; flex-wrap: wrap; gap: .75rem; align-items: center; margin-bottom: 1rem; }
    .intro { margin: 0; }
    .filter { width: auto; min-width: 190px; min-height: 36px; padding: .35rem .7rem; }
    .table-wrap { overflow-x: auto; }
    .table { width: 100%; border-collapse: collapse; font-size: .9rem; }
    .table th { text-align: left; font-size: .72rem; text-transform: uppercase; letter-spacing: .08em; color: var(--muted); padding: .75rem 1rem; border-bottom: 1px solid var(--line); background: var(--surface-2); }
    .table td { padding: .75rem 1rem; border-bottom: 1px solid var(--line); vertical-align: top; }
    .table tr:last-child td { border-bottom: 0; }
    .table small { display: block; color: var(--muted); font-size: .78rem; }
    .spot { display: inline-block; font-weight: 800; padding: .15rem .5rem; border-radius: 6px; background: var(--paper-2); }
    .pager { display: flex; align-items: center; justify-content: center; gap: 1rem; margin-top: 1rem; font-size: .85rem; }
    .timeline { list-style: none; margin: 0; padding: 0; display: grid; gap: 0; }
    .timeline li { display: flex; gap: .9rem; padding: .7rem 0; border-bottom: 1px solid var(--line); }
    .timeline p { margin: 0 0 .15rem; }
    .dot { flex: none; display: grid; place-items: center; width: 30px; height: 30px; border-radius: 50%; background: var(--paper-2); color: var(--ink-2); }
    .dot.good { background: var(--green-soft); color: var(--green-ink); }
    .dot.bad { background: var(--red-soft); color: var(--red-ink); }
    .dot.admin { background: var(--navy); color: var(--on-navy); }
  `,
})
export class ActivityPage {
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly clock = inject(Clock);
  protected readonly filters = ACTION_FILTERS;

  protected readonly view = signal<View>('parking');
  protected readonly page = signal(1);
  protected readonly action = signal('');
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly history = signal<Paged<Occupancy> | null>(null);
  protected readonly audit = signal<Paged<AuditEntry> | null>(null);
  private readonly isAdmin = computed(() => this.store.isAdmin());

  constructor() {
    effect(() => {
      this.view();
      this.page();
      this.action();
      this.isAdmin();
      untracked(() => void this.load());
    });
  }

  protected setView(v: View): void {
    this.view.set(v);
    this.page.set(1);
  }

  private loadSeq = 0;

  async load(): Promise<void> {
    const id = this.store.id();
    if (!id) return;
    const seq = ++this.loadSeq; // ignore responses for a view/page/filter the user already left
    this.loading.set(true);
    try {
      if (this.view() === 'audit' && this.store.isAdmin()) {
        const res = await this.api.audit(id, this.page(), this.action() || undefined);
        if (seq === this.loadSeq) this.audit.set(res);
      } else {
        const res = await this.api.history(id, this.page());
        if (seq === this.loadSeq) this.history.set(res);
      }
      if (seq === this.loadSeq) this.error.set(null);
    } catch (e) {
      if (seq === this.loadSeq) this.error.set(ApiError.from(e).message);
    } finally {
      if (seq === this.loadSeq) this.loading.set(false);
    }
  }

  protected dt(iso: string): string {
    return formatDateTime(iso);
  }
  protected relative(iso: string): string {
    return formatRelative(iso, this.clock.now());
  }
  protected duration(o: Occupancy): string {
    return formatDuration(o.checkedInAt, o.checkedOutAt ? Date.parse(o.checkedOutAt) : this.clock.now());
  }
  protected checkoutLabel(o: Occupancy): string {
    switch (o.checkoutType) {
      case 'ADMIN_FORCE': return `released by ${o.checkedOutByName ?? 'an admin'}`;
      case 'MEMBER_REMOVAL': return 'member removed';
      case 'COMMUNITY_ARCHIVED': return 'community archived';
      default: return '';
    }
  }

  protected tone(action: string): string {
    if (action === 'CHECK_IN' || action === 'JOIN_APPROVED' || action === 'MEMBER_UNBANNED') return 'good';
    if (action === 'MEMBER_BANNED' || action === 'MEMBER_REMOVED' || action === 'JOIN_REJECTED') return 'bad';
    if (action.startsWith('FORCE_') || action === 'ROLE_CHANGED' || action === 'OWNERSHIP_TRANSFERRED' || action === 'LAYOUT_UPDATED') return 'admin';
    return '';
  }

  protected icon(action: string): string {
    const map: Record<string, string> = {
      CHECK_IN: 'enter', CHECK_OUT: 'exit', FORCE_CHECK_IN: 'shield', FORCE_CHECK_OUT: 'shield',
      JOIN_REQUESTED: 'inbox', JOIN_REQUEST_CANCELLED: 'x', JOIN_APPROVED: 'check', JOIN_REJECTED: 'x',
      MEMBER_LEFT: 'logout', MEMBER_REMOVED: 'minus', MEMBER_BANNED: 'ban', MEMBER_UNBANNED: 'undo',
      ROLE_CHANGED: 'shield', OWNERSHIP_TRANSFERRED: 'crown', LAYOUT_UPDATED: 'grid',
      COMMUNITY_CREATED: 'sparkle', COMMUNITY_UPDATED: 'edit', COMMUNITY_ARCHIVED: 'trash',
    };
    return map[action] ?? 'activity';
  }

  protected describe(e: AuditEntry): string {
    const actor = e.actorName;
    const target = e.targetName ?? 'a member';
    const slot = e.targetSlotName ?? (e.metadata?.['slot'] as string | undefined) ?? 'a spot';
    const reason = typeof e.metadata?.['reason'] === 'string' && e.metadata['reason'] ? ` Reason: “${e.metadata['reason']}”.` : '';
    switch (e.action) {
      case 'CHECK_IN': return `${actor} checked in to ${slot}.`;
      case 'CHECK_OUT': return `${actor} checked out of ${slot}.`;
      case 'FORCE_CHECK_IN': return `${actor} checked ${target} in to ${slot}.`;
      case 'FORCE_CHECK_OUT': return `${actor} released ${slot}${e.targetName ? ` (parked by ${e.targetName})` : ''}.`;
      case 'JOIN_REQUESTED': return `${actor} asked to join.`;
      case 'JOIN_REQUEST_CANCELLED': return `${actor} withdrew their join request.`;
      case 'JOIN_APPROVED': return `${actor} approved ${target}.`;
      case 'JOIN_REJECTED': return `${actor} declined ${target}'s request.${reason}`;
      case 'MEMBER_LEFT': return `${actor} left the community.`;
      case 'MEMBER_REMOVED': return `${actor} removed ${target}.${reason}`;
      case 'MEMBER_BANNED': return `${actor} banned ${target}.${reason}`;
      case 'MEMBER_UNBANNED': return `${actor} lifted the ban on ${target}.`;
      case 'ROLE_CHANGED': {
        const to = String(e.metadata?.['to'] ?? '').toLowerCase();
        return `${actor} changed ${target}'s role${to ? ` to ${to}` : ''}.`;
      }
      case 'OWNERSHIP_TRANSFERRED': return `${actor} transferred ownership to ${target}.`;
      case 'LAYOUT_UPDATED': {
        const m = (e.metadata?.['summary'] ?? undefined) as { added?: number; removed?: number; renamed?: number; moved?: number } | undefined;
        const parts = m ? [m.added && `${m.added} added`, m.removed && `${m.removed} removed`, m.renamed && `${m.renamed} renamed`, m.moved && `${m.moved} moved`].filter(Boolean) : [];
        return `${actor} published a new layout${parts.length ? ` (spots ${parts.join(', ')})` : ''}.`;
      }
      case 'COMMUNITY_CREATED': return `${actor} created the community.`;
      case 'COMMUNITY_UPDATED': return `${actor} updated the community details.`;
      case 'COMMUNITY_ARCHIVED': return `${actor} archived the community.`;
      default: return `${actor}: ${e.action.toLowerCase().replaceAll('_', ' ')}.`;
    }
  }
}
