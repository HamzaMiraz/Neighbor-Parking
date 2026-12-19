import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Api, ApiError } from '../../core/api';
import { Member, Role, vehicleIcon } from '../../core/models';
import { Clock, Toasts, formatDateTime, formatDuration, initials } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';

type Tab = 'APPROVED' | 'BANNED' | 'REMOVED';

@Component({
  selector: 'np-members-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    <div class="toolbar">
      @if (store.isAdmin()) {
        <div class="segmented" role="tablist" aria-label="Member list">
          <button type="button" role="tab" [attr.aria-selected]="tab() === 'APPROVED'" [class.active]="tab() === 'APPROVED'" (click)="tab.set('APPROVED')">Members</button>
          <button type="button" role="tab" [attr.aria-selected]="tab() === 'BANNED'" [class.active]="tab() === 'BANNED'" (click)="tab.set('BANNED')">Banned</button>
          <button type="button" role="tab" [attr.aria-selected]="tab() === 'REMOVED'" [class.active]="tab() === 'REMOVED'" (click)="tab.set('REMOVED')">Former</button>
        </div>
      }
      <div class="search-box">
        <np-icon name="search" [size]="16" />
        <input class="input" type="search" placeholder="Search by name, vehicle or plate" aria-label="Search members"
               [ngModel]="filter()" (ngModelChange)="filter.set($event)" />
      </div>
      <span class="spacer"></span>
      @if (store.role() !== 'OWNER') {
        <button class="btn ghost sm danger-text" type="button" (click)="leave()"><np-icon name="logout" [size]="15" /> Leave community</button>
      }
    </div>

    @if (loading()) {
      <div class="loading-block"><span class="spinner"></span></div>
    } @else if (error()) {
      <div class="banner error"><np-icon name="alert" /><p>{{ error() }}</p><button class="btn sm outline" type="button" (click)="load()">Retry</button></div>
    } @else {
      <p class="muted count">{{ visible().length }} of {{ members().length }} {{ tab() === 'APPROVED' ? 'members' : tab() === 'BANNED' ? 'banned' : 'former members' }}</p>
      <ul class="member-list">
        @for (m of visible(); track m.membershipId) {
          <li class="card member">
            <span class="avatar" [class.me]="m.isMe">{{ initials(m.fullName) }}</span>
            <div class="who">
              <div class="name">
                <strong>{{ m.fullName }}</strong>
                @if (m.isMe) { <span class="badge">You</span> }
                @if (tab() === 'APPROVED') {
                  <span class="badge" [class.owner]="m.role === 'OWNER'" [class.admin]="m.role === 'ADMIN'">
                    @if (m.role === 'OWNER') { <np-icon name="crown" [size]="12" /> } @else if (m.role === 'ADMIN') { <np-icon name="shield" [size]="12" /> }
                    {{ roleLabel(m.role) }}
                  </span>
                }
              </div>
              <small class="muted"><np-icon [name]="vehicleIcon(m.vehicleType)" [size]="13" /> {{ m.vehicleName }}@if (m.licensePlate) { · <span class="mono">{{ m.licensePlate }}</span> }</small>
              @if (m.email || m.phone) {
                <small class="contact">
                  @if (m.phone) { <a [href]="'tel:' + m.phone">{{ m.phone }}</a> }
                  @if (m.email) { <a [href]="'mailto:' + m.email">{{ m.email }}</a> }
                </small>
              }
              @if (m.statusReason && tab() !== 'APPROVED') { <small class="muted">Reason: {{ m.statusReason }}</small> }
            </div>
            <div class="state">
              @if (m.activeSlot; as s) {
                <span class="badge parked"><np-icon name="car" [size]="12" /> {{ s.slotName }} · {{ duration(s.checkedInAt) }}</span>
              }
              @if (m.joinedAt && tab() === 'APPROVED') { <small class="muted">Joined {{ date(m.joinedAt) }}</small> }
            </div>
            @if (canManage(m)) {
              <div class="menu-wrap">
                <button class="btn ghost icon-only sm" type="button" [attr.aria-label]="'Actions for ' + m.fullName" [attr.aria-expanded]="openMenu() === m.membershipId"
                        (click)="openMenu.set(openMenu() === m.membershipId ? null : m.membershipId)">
                  <np-icon name="menu" />
                </button>
                @if (openMenu() === m.membershipId) {
                  <div class="menu card" role="menu" (keydown.escape)="openMenu.set(null)">
                    @if (tab() === 'APPROVED') {
                      @if (store.isOwner() && m.role === 'MEMBER') {
                        <button role="menuitem" type="button" (click)="setRole(m, 'ADMIN')"><np-icon name="shield" [size]="15" /> Make administrator</button>
                      }
                      @if (store.isOwner() && m.role === 'ADMIN') {
                        <button role="menuitem" type="button" (click)="setRole(m, 'MEMBER')"><np-icon name="user" [size]="15" /> Remove admin rights</button>
                      }
                      @if (store.isOwner()) {
                        <button role="menuitem" type="button" (click)="transfer(m)"><np-icon name="crown" [size]="15" /> Transfer ownership</button>
                      }
                      <button role="menuitem" type="button" (click)="remove(m, false)"><np-icon name="minus" [size]="15" /> Remove from community</button>
                      <button role="menuitem" type="button" class="danger-text" (click)="remove(m, true)"><np-icon name="ban" [size]="15" /> Ban</button>
                    } @else if (tab() === 'BANNED') {
                      <button role="menuitem" type="button" (click)="unban(m)"><np-icon name="undo" [size]="15" /> Lift ban</button>
                    }
                  </div>
                }
              </div>
            }
          </li>
        } @empty {
          <li class="empty">
            <div class="empty-icon"><np-icon name="users" /></div>
            <h3>{{ filter() ? 'No matches' : tab() === 'APPROVED' ? 'No members yet' : 'Nobody here' }}</h3>
            @if (!filter() && tab() === 'APPROVED') { <p>Share the community code <strong class="mono">{{ store.detail()?.code }}</strong> so neighbors can request to join.</p> }
          </li>
        }
      </ul>
    }
  `,
  styles: `
    .toolbar { display: flex; flex-wrap: wrap; gap: .75rem; align-items: center; margin-bottom: 1rem; }
    .search-box { position: relative; flex: 1 1 260px; max-width: 380px; }
    .search-box np-icon { position: absolute; left: .75rem; top: 50%; transform: translateY(-50%); color: var(--muted); }
    .search-box .input { padding-left: 2.2rem; }
    .count { font-size: .85rem; margin: 0 0 .6rem; }
    .member-list { list-style: none; margin: 0; padding: 0; display: grid; gap: .6rem; }
    .member { display: flex; align-items: center; gap: 1rem; padding: .9rem 1rem; }
    .avatar.me { background: var(--navy); color: var(--on-navy); }
    .who { flex: 1; min-width: 0; display: grid; gap: .15rem; }
    .name { display: flex; flex-wrap: wrap; gap: .4rem; align-items: center; }
    .contact { display: flex; flex-wrap: wrap; gap: .75rem; }
    .state { display: grid; justify-items: end; gap: .25rem; text-align: right; }
    .badge.parked { background: var(--red-soft); color: var(--red-ink); border-color: var(--red-line); }
    .menu-wrap { position: relative; }
    .menu { position: absolute; right: 0; top: calc(100% + 4px); z-index: 20; min-width: 230px; padding: .35rem; display: grid; box-shadow: var(--shadow-lg); }
    .menu button { display: flex; align-items: center; gap: .55rem; padding: .55rem .7rem; border: 0; background: none; border-radius: 8px; text-align: left; font: inherit; color: inherit; }
    .menu button:hover, .menu button:focus-visible { background: var(--surface-2); }
    .danger-text { color: var(--red-ink) !important; }
    @media (max-width: 640px) {
      .member { flex-wrap: wrap; }
      .state { justify-items: start; text-align: left; width: 100%; padding-left: 3.25rem; }
    }
  `,
  host: { '(document:click)': 'onDocumentClick($event)' },
})
export class MembersPage {
  protected readonly vehicleIcon = vehicleIcon;
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly router = inject(Router);
  private readonly clock = inject(Clock);
  protected readonly initials = initials;

  protected readonly tab = signal<Tab>('APPROVED');
  protected readonly filter = signal('');
  protected readonly members = signal<Member[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly openMenu = signal<string | null>(null);

  protected readonly visible = computed(() => {
    const q = this.filter().trim().toLowerCase();
    if (!q) return this.members();
    return this.members().filter(m =>
      [m.fullName, m.vehicleName, m.licensePlate ?? '', m.email ?? '', m.phone ?? ''].some(v => v.toLowerCase().includes(q)),
    );
  });

  constructor() {
    effect(() => {
      this.tab();
      this.store.membershipVersion();
      this.store.map()?.mapVersion; // refresh "parked" badges as the map changes
      untracked(() => void this.load());
    });
  }

  private loadSeq = 0;

  async load(): Promise<void> {
    const id = this.store.id();
    if (!id) return;
    const seq = ++this.loadSeq; // only the latest request may update the list (tabs and live events overlap)
    const tab = this.tab();
    if (this.members().length === 0) this.loading.set(true);
    try {
      const res = await this.api.members(id, tab);
      if (seq !== this.loadSeq) return;
      this.members.set(res.members);
      this.error.set(null);
    } catch (e) {
      if (seq === this.loadSeq) this.error.set(ApiError.from(e).message);
    } finally {
      if (seq === this.loadSeq) this.loading.set(false);
    }
  }

  protected onDocumentClick(event: Event): void {
    if (!(event.target as Node).isConnected) return;
    if (this.openMenu() && !(event.target as HTMLElement).closest('.menu-wrap')) this.openMenu.set(null);
  }

  protected roleLabel(role: Role): string {
    return role === 'OWNER' ? 'Owner' : role === 'ADMIN' ? 'Admin' : 'Member';
  }
  protected duration(iso: string): string {
    return formatDuration(iso, this.clock.now());
  }
  protected date(iso: string): string {
    return formatDateTime(iso);
  }

  /** Owners manage everyone but themselves; admins manage regular members only. */
  protected canManage(m: Member): boolean {
    if (m.isMe || !this.store.isAdmin()) return false;
    if (this.tab() === 'REMOVED') return false;
    if (m.role === 'OWNER') return false;
    return this.store.isOwner() || m.role === 'MEMBER';
  }

  private async run(action: () => Promise<unknown>, success: string): Promise<void> {
    this.openMenu.set(null);
    try {
      await action();
      this.toasts.success(success);
    } catch (e) {
      this.toasts.error(e);
    }
    await this.load();
  }

  protected async setRole(m: Member, role: Role): Promise<void> {
    const promote = role === 'ADMIN';
    const ok = await this.confirm.ask({
      title: promote ? `Make ${m.fullName} an administrator?` : `Remove ${m.fullName}'s admin rights?`,
      message: promote
        ? 'Administrators can approve requests, manage members, edit the layout and override check-ins.'
        : 'They will remain a member of the community.',
      confirmText: promote ? 'Make administrator' : 'Remove admin rights',
      icon: 'shield',
    });
    if (!ok) return;
    await this.run(() => this.api.changeRole(this.store.id()!, m.membershipId, role), `${m.fullName} is now ${promote ? 'an administrator' : 'a member'}.`);
  }

  protected async transfer(m: Member): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Transfer ownership to ${m.fullName}?`,
      message: 'They become the owner and you become an administrator. Only the new owner can reverse this.',
      confirmText: 'Transfer ownership',
      tone: 'danger',
      icon: 'crown',
      typeToConfirm: m.fullName,
    });
    if (!ok) return;
    await this.run(() => this.api.transferOwnership(this.store.id()!, m.membershipId), `${m.fullName} now owns this community.`);
    await this.store.refreshDetail();
  }

  protected async remove(m: Member, ban: boolean): Promise<void> {
    const parked = m.activeSlot ? `${m.fullName} is parked in ${m.activeSlot.slotName}; that spot will be released.` : undefined;
    const ok = await this.confirm.ask({
      title: ban ? `Ban ${m.fullName}?` : `Remove ${m.fullName}?`,
      message: ban
        ? 'They lose access immediately and cannot request to join again until the ban is lifted.'
        : 'They lose access immediately but can request to join again later.',
      details: parked ? [{ label: 'Note', value: parked }] : undefined,
      confirmText: ban ? 'Ban member' : 'Remove member',
      tone: 'danger',
      icon: ban ? 'ban' : 'minus',
      reasonLabel: 'Reason (optional, visible to administrators)',
    });
    if (!ok) return;
    await this.run(
      () => (ban ? this.api.banMember(this.store.id()!, m.membershipId, ok.reason) : this.api.removeMember(this.store.id()!, m.membershipId, ok.reason)),
      ban ? `${m.fullName} has been banned.` : `${m.fullName} has been removed.`,
    );
  }

  protected async unban(m: Member): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Lift the ban on ${m.fullName}?`,
      message: 'They will be able to request to join again. They are not re-added automatically.',
      confirmText: 'Lift ban',
      icon: 'undo',
    });
    if (!ok) return;
    await this.run(() => this.api.unbanMember(this.store.id()!, m.membershipId), `The ban on ${m.fullName} was lifted.`);
  }

  protected async leave(): Promise<void> {
    const name = this.store.detail()?.name ?? 'this community';
    const ok = await this.confirm.ask({
      title: `Leave ${name}?`,
      message: 'If you are parked here, you will be checked out. You can request to join again later.',
      confirmText: 'Leave community',
      tone: 'danger',
      icon: 'logout',
    });
    if (!ok) return;
    try {
      await this.api.leave(this.store.id()!);
      this.toasts.success(`You left ${name}.`);
      await this.router.navigateByUrl('/');
    } catch (e) {
      this.toasts.error(e);
    }
  }
}
