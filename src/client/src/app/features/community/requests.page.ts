import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { Api, ApiError } from '../../core/api';
import { JoinRequest } from '../../core/models';
import { Clock, Toasts, formatRelative, initials } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';

@Component({
  selector: 'np-requests-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    @if (loading()) {
      <div class="loading-block"><span class="spinner"></span></div>
    } @else if (error()) {
      <div class="banner error"><np-icon name="alert" /><p>{{ error() }}</p><button class="btn sm outline" type="button" (click)="load()">Retry</button></div>
    } @else {
      <div class="head">
        <p class="muted">Only approve people you recognize — approved members can see who is parked where.</p>
        @if (requests().length > 1) {
          <button class="btn outline sm" type="button" [disabled]="busy().size" (click)="approveAll()"><np-icon name="check" [size]="15" /> Approve all ({{ requests().length }})</button>
        }
      </div>
      <ul class="list">
        @for (r of requests(); track r.membershipId) {
          <li class="card req">
            <span class="avatar">{{ initials(r.fullName) }}</span>
            <div class="who">
              <strong>{{ r.fullName }}</strong>
              <small>{{ r.vehicleName }} · <span class="mono">{{ r.licensePlate }}</span></small>
              <small class="contact"><a [href]="'tel:' + r.phone">{{ r.phone }}</a><a [href]="'mailto:' + r.email">{{ r.email }}</a></small>
            </div>
            <small class="muted when" [title]="r.requestedAt">{{ relative(r.requestedAt) }}</small>
            <div class="actions">
              <button class="btn outline sm" type="button" [disabled]="busy().has(r.membershipId)" (click)="reject(r)">Decline</button>
              <button class="btn success sm" type="button" [disabled]="busy().has(r.membershipId)" (click)="approve(r)">
                @if (busy().has(r.membershipId)) { <span class="spinner"></span> } @else { <np-icon name="check" [size]="15" /> } Approve
              </button>
            </div>
          </li>
        } @empty {
          <li class="empty">
            <div class="empty-icon"><np-icon name="inbox" /></div>
            <h3>No pending requests</h3>
            <p>New requests appear here instantly. Share the code <strong class="mono">{{ store.detail()?.code }}</strong> with your neighbors.</p>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    .head { display: flex; flex-wrap: wrap; gap: 1rem; align-items: center; justify-content: space-between; margin-bottom: 1rem; }
    .head p { margin: 0; }
    .list { list-style: none; margin: 0; padding: 0; display: grid; gap: .6rem; }
    .req { display: flex; align-items: center; gap: 1rem; padding: .9rem 1rem; flex-wrap: wrap; }
    .who { flex: 1; min-width: 200px; display: grid; gap: .15rem; }
    .who small { color: var(--muted); }
    .contact { display: flex; gap: .75rem; flex-wrap: wrap; }
    .actions { display: flex; gap: .5rem; }
  `,
})
export class RequestsPage {
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly clock = inject(Clock);
  protected readonly initials = initials;

  protected readonly requests = signal<JoinRequest[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(new Set<string>());

  constructor() {
    effect(() => {
      this.store.membershipVersion();
      untracked(() => void this.load());
    });
  }

  private loadSeq = 0;

  async load(): Promise<void> {
    const id = this.store.id();
    if (!id) return;
    const seq = ++this.loadSeq;
    try {
      const res = await this.api.joinRequests(id);
      if (seq !== this.loadSeq) return;
      this.requests.set(res.requests);
      this.error.set(null);
    } catch (e) {
      if (seq === this.loadSeq) this.error.set(ApiError.from(e).message);
    } finally {
      if (seq === this.loadSeq) this.loading.set(false);
    }
  }

  protected relative(iso: string): string {
    return formatRelative(iso, this.clock.now());
  }

  private mark(id: string, on: boolean): void {
    const next = new Set(this.busy());
    if (on) next.add(id); else next.delete(id);
    this.busy.set(next);
  }

  private async decide(r: JoinRequest, approve: boolean, reason?: string, quiet = false): Promise<boolean> {
    this.mark(r.membershipId, true);
    try {
      if (approve) await this.api.approve(this.store.id()!, r.membershipId);
      else await this.api.reject(this.store.id()!, r.membershipId, reason);
      this.requests.update(list => list.filter(x => x.membershipId !== r.membershipId));
      if (!quiet) this.toasts.success(approve ? `${r.fullName} joined the community.` : `Declined ${r.fullName}'s request.`);
      return true;
    } catch (e) {
      const err = ApiError.from(e);
      // Another admin may have decided first; the list will refresh.
      if (err.status === 404 || err.status === 409) this.requests.update(list => list.filter(x => x.membershipId !== r.membershipId));
      this.toasts.error(err);
      return false;
    } finally {
      this.mark(r.membershipId, false);
    }
  }

  protected async approve(r: JoinRequest): Promise<void> {
    if (await this.decide(r, true)) await this.store.refreshDetail();
  }

  protected async reject(r: JoinRequest): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Decline ${r.fullName}?`,
      message: 'They will see that the request was declined and may ask again later.',
      confirmText: 'Decline request',
      tone: 'danger',
      reasonLabel: 'Reason (optional, shown to the requester)',
    });
    if (!ok) return;
    if (await this.decide(r, false, ok.reason)) await this.store.refreshDetail();
  }

  protected async approveAll(): Promise<void> {
    const list = [...this.requests()];
    const ok = await this.confirm.ask({
      title: `Approve all ${list.length} requests?`,
      details: list.map(r => ({ label: r.fullName, value: `${r.vehicleName} · ${r.licensePlate}` })),
      confirmText: 'Approve all',
      tone: 'success',
    });
    if (!ok) return;
    let done = 0;
    for (const r of list) if (await this.decide(r, true, undefined, true)) done++;
    this.toasts.success(`${done} new member${done === 1 ? '' : 's'} approved.`);
    await this.store.refreshDetail();
  }
}
