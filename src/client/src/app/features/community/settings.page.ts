import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Api, ApiError } from '../../core/api';
import { JoinPolicy, Member } from '../../core/models';
import { Toasts, formatDateTime } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';

@Component({
  selector: 'np-settings-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    @if (store.detail(); as d) {
      <div class="settings">
        @if (store.isAdmin()) {
          <form class="card stack" (ngSubmit)="save()" novalidate>
            <div class="card-title"><np-icon name="edit" /><h2>Community details</h2></div>
            <div class="field">
              <label for="s-name">Name</label>
              <input id="s-name" name="name" class="input" maxlength="100" required [(ngModel)]="name" [class.invalid]="!!errors()['name']" />
              @if (errors()['name']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="s-address">Address</label>
              <input id="s-address" name="address" class="input" maxlength="200" [(ngModel)]="address" placeholder="Street, area, city" />
              @if (errors()['address']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="s-desc">Description</label>
              <textarea id="s-desc" name="description" class="textarea" maxlength="500" [(ngModel)]="description"
                        placeholder="Parking rules, visitor policy, who to contact…"></textarea>
              <span class="hint">{{ description.length }}/500 · visible to anyone who finds the community in search</span>
            </div>
            <div class="field">
              <label for="s-policy">Who can join</label>
              <select id="s-policy" name="joinPolicy" class="select" [(ngModel)]="joinPolicy">
                <option value="APPROVAL">Approval needed: an admin approves each request</option>
                <option value="OPEN">Open: anyone who finds it joins instantly</option>
              </select>
              <span class="hint">Open suits free public lots. Banned people still can't rejoin.</span>
            </div>
            <div class="form-actions">
              <button class="btn outline" type="button" (click)="reset()" [disabled]="saving() || !changed()">Reset</button>
              <button class="btn primary" type="submit" [disabled]="saving() || !changed()">
                @if (saving()) { <span class="spinner"></span> } Save changes
              </button>
            </div>
          </form>
        } @else {
          <section class="card stack">
            <div class="card-title"><np-icon name="info" /><h2>About {{ d.name }}</h2></div>
            @if (d.description) { <p class="pre">{{ d.description }}</p> }
            <dl class="kv">
              @if (d.address) { <dt>Address</dt><dd>{{ d.address }}</dd> }
              <dt>Community code</dt><dd class="mono">{{ d.code }}</dd>
              <dt>Joining</dt><dd>{{ d.joinPolicy === 'OPEN' ? 'Open to everyone' : 'Admin approval' }}</dd>
              <dt>Members</dt><dd>{{ d.memberCount }}</dd>
              <dt>Parking spots</dt><dd>{{ d.totalSpots }}</dd>
              <dt>Created</dt><dd>{{ date(d.createdAt) }}</dd>
            </dl>
          </section>
        }

        <section class="card stack">
          <div class="card-title"><np-icon name="share" /><h2>Invite neighbors</h2></div>
          <p class="muted">Share this code. People search for it on the <em>Find a community</em> page and request to join; an administrator approves each request.</p>
          <div class="code-box">
            <span class="mono code">{{ d.code }}</span>
            <button class="btn outline sm" type="button" (click)="copy(d.code)"><np-icon name="copy" [size]="15" /> Copy code</button>
          </div>
        </section>

        @if (store.isOwner()) {
          <section class="card stack">
            <div class="card-title"><np-icon name="crown" /><h2>Transfer ownership</h2></div>
            <p class="muted">Hand this community to another member. You stay on as an administrator.</p>
            <div class="row-wrap">
              <select class="select grow" aria-label="New owner" [(ngModel)]="transferTo" [disabled]="!candidates().length">
                <option [ngValue]="null">{{ candidates().length ? 'Choose a member…' : 'No other members yet' }}</option>
                @for (m of candidates(); track m.membershipId) {
                  <option [ngValue]="m">{{ m.fullName }}{{ m.role === 'ADMIN' ? ' (admin)' : '' }}</option>
                }
              </select>
              <button class="btn outline" type="button" [disabled]="!transferTo" (click)="transfer()">Transfer</button>
            </div>
          </section>

          <section class="card stack danger-zone">
            <div class="card-title"><np-icon name="alert" /><h2>Archive community</h2></div>
            <p class="muted">
              Archiving closes the community for everyone: members lose access, it disappears from search and the code stops working.
              Records are kept. Everyone must be checked out first.
            </p>
            @if (store.counts().occupied) {
              <p class="banner warn"><np-icon name="car" [size]="16" /> {{ store.counts().occupied }} spot{{ store.counts().occupied === 1 ? ' is' : 's are' }} occupied right now.</p>
            }
            <div><button class="btn danger" type="button" (click)="archive()" [disabled]="store.counts().occupied > 0">Archive community</button></div>
          </section>
        } @else {
          <section class="card stack">
            <div class="card-title"><np-icon name="logout" /><h2>Leave community</h2></div>
            <p class="muted">You will lose access to the map. If you are parked here, you will be checked out.</p>
            <div><button class="btn danger-ghost" type="button" (click)="leave()">Leave {{ d.name }}</button></div>
          </section>
        }
      </div>
    }
  `,
  styles: `
    .settings { display: grid; gap: 1rem; max-width: 760px; }
    h2 { font-size: 1.15rem; }
    .pre { white-space: pre-line; margin: 0; }
    .code-box { display: flex; align-items: center; gap: 1rem; flex-wrap: wrap; padding: 1rem; border-radius: var(--radius); background: var(--paper-2); }
    .code { font-size: 1.6rem; letter-spacing: .25em; font-weight: 800; }
    .grow { flex: 1; min-width: 220px; width: auto; }
    .danger-zone { border-color: var(--red-line); }
    .danger-zone h2 { color: var(--red-ink); }
    .banner { margin: 0; }
  `,
})
export class SettingsPage {
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly router = inject(Router);

  protected name = '';
  protected address = '';
  protected description = '';
  protected joinPolicy: JoinPolicy = 'APPROVAL';
  protected transferTo: Member | null = null;
  protected readonly saving = signal(false);
  protected readonly errors = signal<Record<string, string>>({});
  protected readonly candidates = signal<Member[]>([]);

  constructor() {
    effect(() => {
      const d = this.store.detail();
      untracked(() => {
        if (d && !this.saving()) this.reset();
      });
    });
    effect(() => {
      const owner = this.store.isOwner();
      this.store.membershipVersion();
      untracked(() => {
        const id = this.store.id();
        if (!owner || !id) return;
        void this.api.members(id).then(r => this.candidates.set(r.members.filter(m => !m.isMe))).catch(() => undefined);
      });
    });
  }

  protected reset(): void {
    const d = this.store.detail();
    this.name = d?.name ?? '';
    this.address = d?.address ?? '';
    this.description = d?.description ?? '';
    this.joinPolicy = d?.joinPolicy ?? 'APPROVAL';
    this.errors.set({});
  }

  protected changed(): boolean {
    const d = this.store.detail();
    return !!d && (this.name.trim() !== d.name || this.address.trim() !== (d.address ?? '') || this.description.trim() !== (d.description ?? '') || this.joinPolicy !== d.joinPolicy);
  }

  protected date(iso: string): string {
    return formatDateTime(iso);
  }

  protected async save(): Promise<void> {
    if (this.name.trim().length < 2) {
      this.errors.set({ name: 'Enter a name of at least 2 characters.' });
      return;
    }
    this.saving.set(true);
    try {
      const { community } = await this.api.updateCommunity(this.store.id()!, {
        name: this.name.trim(),
        address: this.address.trim() || undefined,
        description: this.description.trim() || undefined,
        joinPolicy: this.joinPolicy,
      });
      this.store.detail.set(community);
      this.errors.set({});
      this.toasts.success('Community details saved.');
    } catch (e) {
      const err = ApiError.from(e);
      const fields: Record<string, string> = {};
      for (const [k, v] of Object.entries(err.fieldErrors)) fields[k] = v[0];
      this.errors.set(fields);
      if (!Object.keys(fields).length) this.toasts.error(err);
    } finally {
      this.saving.set(false);
    }
  }

  protected async copy(code: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(code);
      this.toasts.success('Code copied.');
    } catch {
      this.toasts.show(`Code: ${code}`);
    }
  }

  protected async transfer(): Promise<void> {
    const m = this.transferTo;
    if (!m) return;
    const ok = await this.confirm.ask({
      title: `Make ${m.fullName} the owner?`,
      message: 'You will become an administrator. Only the new owner can transfer ownership back.',
      confirmText: 'Transfer ownership',
      tone: 'danger',
      icon: 'crown',
      typeToConfirm: m.fullName,
    });
    if (!ok) return;
    try {
      await this.api.transferOwnership(this.store.id()!, m.membershipId);
      this.toasts.success(`${m.fullName} now owns this community.`);
      this.transferTo = null;
      await this.store.refreshDetail();
    } catch (e) {
      this.toasts.error(e);
    }
  }

  protected async archive(): Promise<void> {
    const d = this.store.detail();
    if (!d) return;
    const ok = await this.confirm.ask({
      title: `Archive ${d.name}?`,
      message: 'All members lose access immediately. This cannot be undone from the app.',
      confirmText: 'Archive permanently',
      tone: 'danger',
      icon: 'trash',
      typeToConfirm: d.name,
    });
    if (!ok) return;
    try {
      await this.api.archiveCommunity(d.id, d.name);
      this.toasts.success(`${d.name} was archived.`);
      await this.router.navigateByUrl('/');
    } catch (e) {
      this.toasts.error(e);
    }
  }

  protected async leave(): Promise<void> {
    const d = this.store.detail();
    if (!d) return;
    const ok = await this.confirm.ask({ title: `Leave ${d.name}?`, message: 'You can request to join again later.', confirmText: 'Leave', tone: 'danger', icon: 'logout' });
    if (!ok) return;
    try {
      await this.api.leave(d.id);
      this.toasts.success(`You left ${d.name}.`);
      await this.router.navigateByUrl('/');
    } catch (e) {
      this.toasts.error(e);
    }
  }
}
