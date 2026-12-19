import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { Auth } from '../../core/auth';
import { CommunityCard, Dashboard, MyParking, SearchResult, isAdminRole } from '../../core/models';
import { Realtime } from '../../core/realtime';
import { Clock, Dialogs, Toasts, formatDuration, formatRelative } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { CreateCommunityDialog } from './create-community.dialog';

@Component({
  selector: 'np-dashboard',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon],
  template: `
    <div class="page">
      <header class="page-head">
        <div>
          <span class="eyebrow">Your neighbourhood network</span>
          <h1>{{ greeting() }}, {{ firstName() }}.</h1>
          <p>Every community you belong to, in one calm view. Availability updates live.</p>
        </div>
        <div class="row-wrap">
          <a class="btn outline" routerLink="/discover"><np-icon name="search" /> Find a community</a>
          <button class="btn primary" type="button" (click)="create()"><np-icon name="plus" /> Create community</button>
        </div>
      </header>

      @if (loading() && !data()) {
        <div class="skeleton" style="height: 96px; border-radius: 22px"></div>
        <div class="cards" style="margin-top: 2rem">
          @for (i of [1, 2, 3]; track i) { <div class="skeleton" style="height: 210px; border-radius: 14px"></div> }
        </div>
      } @else if (loadError()) {
        <div class="empty" role="alert">
          <div class="empty-icon"><np-icon name="wifiOff" /></div>
          <h3>We couldn't load your communities</h3>
          <p>{{ loadError() }}</p>
          <button class="btn primary" type="button" (click)="load()">Try again</button>
        </div>
      } @else if (data(); as d) {
        <section class="stat-strip" aria-label="Summary">
          <div><strong>{{ d.communities.length }}</strong><span>Communities</span></div>
          <div><strong>{{ openSpaces() }}</strong><span>Spaces open now</span></div>
          <div><strong>{{ managed() }}</strong><span>Managed by you</span></div>
          <div><strong>{{ d.activeParking.length }}</strong><span>Where you're parked</span></div>
        </section>

        @if (d.activeParking.length) {
          <section class="section-head"><div><span class="eyebrow">Right now</span><h2>You're parked</h2></div></section>
          <div class="parked">
            @for (p of d.activeParking; track p.slotId) {
              <article class="card parked-card">
                <div class="parked-spot"><np-icon name="car" [size]="22" /><strong>{{ p.slotName }}</strong></div>
                <div class="parked-info">
                  <a [routerLink]="['/communities', p.communityId, 'map']"><strong>{{ p.communityName }}</strong></a>
                  <small class="muted"><np-icon name="clock" [size]="13" /> {{ duration(p.checkedInAt) }}</small>
                </div>
                <button class="btn outline sm" type="button" [disabled]="busyId() === p.slotId" (click)="checkOut(p)">
                  @if (busyId() === p.slotId) { <span class="spinner"></span> } Check out
                </button>
              </article>
            }
          </div>
        }

        @if (d.pendingRequests.length) {
          <section class="section-head"><div><span class="eyebrow">Waiting on approval</span><h2>Your requests</h2></div></section>
          <div class="card card-flush list">
            @for (r of d.pendingRequests; track r.membershipId) {
              <div class="list-item">
                <div class="person">
                  <span class="avatar"><np-icon [name]="r.status === 'PENDING' ? 'clock' : 'x'" /></span>
                  <div><strong>{{ r.communityName }}</strong><small>
                    {{ r.status === 'PENDING' ? 'Requested ' + relative(r.requestedAt) : 'Not approved' + (r.reason ? ': ' + r.reason : '') }}
                  </small></div>
                </div>
                <span class="spacer"></span>
                <span class="code-chip">{{ r.communityCode }}</span>
                @if (r.status === 'PENDING') {
                  <span class="badge warn">Pending</span>
                  <button class="btn ghost sm" type="button" (click)="cancel(r.communityId, r.communityName)">Withdraw</button>
                } @else {
                  <span class="badge bad">Declined</span>
                }
              </div>
            }
          </div>
        }

        <section class="section-head">
          <div><span class="eyebrow">Live overview</span><h2>Your communities</h2></div>
        </section>
        @if (!d.communities.length) {
          <div class="empty">
            <div class="empty-icon"><np-icon name="sparkle" /></div>
            <h3>Your parking network starts here</h3>
            <p>Create a community for your building, or find one your neighbours already run and ask to join.</p>
            <div class="row-wrap" style="justify-content:center; margin-top: .5rem">
              <a class="btn outline" routerLink="/discover">Find a community</a>
              <button class="btn primary" type="button" (click)="create()">Create community</button>
            </div>
          </div>
          @if (suggestions().length) {
            <section class="explore" aria-labelledby="explore-title">
              <h2 id="explore-title">Try one of these</h2>
              <div class="explore-grid">
                @for (s of suggestions(); track s.id) {
                  <article class="card explore-card">
                    <div class="row-wrap">
                      @if (s.joinPolicy === 'OPEN') { <span class="badge ok">Open</span> } @else { <span class="badge">Approval</span> }
                      @if (s.isSample) { <span class="badge warn">Sample</span> }
                    </div>
                    <h3>{{ s.name }}</h3>
                    <p class="muted">{{ s.totalSpots }} spots · {{ s.memberCount }} members</p>
                    @if (s.membershipStatus === 'PENDING') {
                      <span class="badge warn">Request sent</span>
                    } @else {
                      <button class="btn sm" [class.primary]="s.joinPolicy === 'OPEN'" [class.outline]="s.joinPolicy !== 'OPEN'" type="button"
                              [disabled]="busyId() === s.id" (click)="join(s)">
                        {{ s.joinPolicy === 'OPEN' ? 'Join now' : 'Request access' }}
                      </button>
                    }
                  </article>
                }
              </div>
            </section>
          }
        } @else {
          <div class="cards">
            @for (c of d.communities; track c.id) {
              <a class="community-card" [routerLink]="['/communities', c.id, 'map']" [attr.aria-label]="c.name + ', ' + c.availableSpots + ' of ' + c.totalSpots + ' spaces available'">
                <header>
                  <span class="badge" [class.owner]="c.role === 'OWNER'" [class.admin]="c.role === 'ADMIN'">{{ c.role }}</span>
                  @if (c.pendingRequestCount) { <span class="badge warn" title="Pending join requests">{{ c.pendingRequestCount }} request{{ c.pendingRequestCount > 1 ? 's' : '' }}</span> }
                  <span class="spacer"></span>
                  @if (c.isSample) { <span class="badge warn" title="Sample community with fictional residents">Sample</span> }
                  <span class="code-chip">{{ c.code }}</span>
                </header>
                <h3>{{ c.name }}</h3>
                <p>{{ c.description || 'A private community parking space.' }}</p>
                @if (c.myParking) { <p class="mine"><np-icon name="car" [size]="15" /> You're in {{ c.myParking.slotName }}</p> }
                <footer>
                  @if (c.totalSpots) {
                    <div class="meter" role="presentation"><i [style.width.%]="(c.availableSpots / c.totalSpots) * 100"></i></div>
                    <div class="row"><span><strong>{{ c.availableSpots }}</strong> of {{ c.totalSpots }} spaces open</span><span class="spacer"></span><b>Open map →</b></div>
                  } @else {
                    <div class="row"><span class="muted">{{ isAdmin(c) ? 'No layout yet — design it' : 'Layout not published yet' }}</span><span class="spacer"></span><b>Open →</b></div>
                  }
                </footer>
              </a>
            }
          </div>
        }
      }
    </div>
  `,
  styles: `
    .explore { margin-top: 1.5rem; }
    .explore h2 { font-size: 1.05rem; margin: 0 0 .8rem; }
    .explore-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: .8rem; }
    .explore-card { display: flex; flex-direction: column; gap: .4rem; align-items: flex-start; }
    .explore-card h3 { margin: .2rem 0 0; font-size: 1rem; }
    .explore-card p { margin: 0 0 .3rem; font-size: .85rem; }
    .explore-card .btn { margin-top: auto; }
    .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(290px, 1fr)); gap: 1.1rem; }
    .community-card {
      display: flex; flex-direction: column; gap: .4rem; padding: 1.3rem; border-radius: var(--radius); border: 1px solid var(--line);
      background: var(--surface); color: inherit; text-decoration: none; box-shadow: var(--shadow-sm); transition: transform .18s, box-shadow .18s, border-color .18s;
    }
    .community-card:hover { transform: translateY(-3px); box-shadow: var(--shadow); border-color: var(--line-strong); }
    .community-card header { display: flex; align-items: center; gap: .4rem; }
    .community-card h3 { margin: .5rem 0 0; font-size: 1.4rem; }
    .community-card p { color: var(--muted); margin: 0; flex: 1; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
    .community-card .mine { flex: none; color: var(--navy); font-weight: 700; display: flex; align-items: center; gap: .35rem; font-size: .88rem; }
    .community-card footer { border-top: 1px solid var(--line); padding-top: .9rem; margin-top: .6rem; display: grid; gap: .55rem; font-size: .85rem; }
    .community-card footer strong { font-size: 1.1rem; }
    .stat-strip { margin-bottom: .5rem; }
    .parked { display: grid; grid-template-columns: repeat(auto-fill, minmax(300px, 1fr)); gap: 1rem; }
    .parked-card { display: flex; align-items: center; gap: 1rem; }
    .parked-spot { display: grid; place-items: center; gap: 2px; width: 64px; height: 64px; border-radius: 12px; background: var(--red-soft); color: var(--red-ink); border: 1px solid var(--red-line); font-size: .8rem; }
    .parked-info { flex: 1; min-width: 0; display: grid; }
    .parked-info a { color: var(--ink); text-decoration: none; }
    .parked-info small { display: flex; align-items: center; gap: .3rem; }
  `,
})
export class DashboardPage {
  private readonly api = inject(Api);
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly realtime = inject(Realtime);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly clock = inject(Clock);

  protected readonly data = signal<Dashboard | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly busyId = signal<string | null>(null);
  protected readonly suggestions = signal<SearchResult[]>([]);
  private subscribed: string[] = [];
  private reloadTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly firstName = computed(() => this.auth.user()?.fullName.split(' ')[0] ?? '');
  protected readonly openSpaces = computed(() => this.data()?.communities.reduce((n, c) => n + c.availableSpots, 0) ?? 0);
  protected readonly managed = computed(() => this.data()?.communities.filter(c => isAdminRole(c.role)).length ?? 0);
  protected readonly greeting = computed(() => {
    const hour = new Date(this.clock.now()).getHours();
    return hour < 5 ? 'Good evening' : hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening';
  });
  protected readonly isAdmin = (c: CommunityCard) => isAdminRole(c.role);

  constructor() {
    void this.load();
    // Live updates: availability changes and membership decisions refresh the dashboard.
    this.realtime.events.pipe(takeUntilDestroyed()).subscribe(evt => {
      if (evt.type === 'MEMBERSHIP_UPDATED' && evt.data?.kind === 'APPROVED' && !this.data()?.communities.some(c => c.id === evt.communityId)) {
        this.toasts.success('Your join request was approved.');
      }
      if (evt.type === 'ACCESS_REVOKED') this.toasts.show('Your access to a community has ended.');
      this.scheduleReload();
    });
    inject(DestroyRef).onDestroy(() => {
      for (const id of this.subscribed) void this.realtime.unsubscribe(id);
      if (this.reloadTimer) clearTimeout(this.reloadTimer);
    });
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.loadError.set(null);
    try {
      const d = await this.api.dashboard();
      this.data.set(d);
      this.syncSubscriptions(d.communities.map(c => c.id));
      if (!d.communities.length && !this.suggestions().length) {
        this.api.discover().then(r => this.suggestions.set(r.results.slice(0, 4)), () => undefined);
      }
    } catch (e) {
      this.loadError.set((e as Error).message);
    } finally {
      this.loading.set(false);
    }
  }

  protected async join(s: SearchResult): Promise<void> {
    this.busyId.set(s.id);
    try {
      const { status } = await this.api.requestJoin(s.id);
      if (status === 'APPROVED') {
        this.toasts.success(`Welcome to ${s.name}!`);
        await this.router.navigate(['/communities', s.id, 'map']);
      } else {
        this.suggestions.update(list => list.map(x => (x.id === s.id ? { ...x, membershipStatus: status } : x)));
        this.toasts.success(`Request sent to ${s.name}.`);
        void this.load();
      }
    } catch (e) {
      this.toasts.error(e);
    } finally {
      this.busyId.set(null);
    }
  }

  /** Coalesces bursts of realtime events into one refetch. */
  private scheduleReload(): void {
    if (this.reloadTimer) clearTimeout(this.reloadTimer);
    this.reloadTimer = setTimeout(() => void this.load(), 400);
  }

  private syncSubscriptions(ids: string[]): void {
    for (const id of this.subscribed.filter(x => !ids.includes(x))) void this.realtime.unsubscribe(id);
    for (const id of ids.filter(x => !this.subscribed.includes(x))) void this.realtime.subscribe(id).catch(() => undefined);
    this.subscribed = ids;
  }

  protected duration(iso: string): string {
    return formatDuration(iso, this.clock.now());
  }
  protected relative(iso: string): string {
    return formatRelative(iso, this.clock.now());
  }

  protected async create(): Promise<void> {
    const community = await this.dialogs.open<{ id: string; name: string }>(CreateCommunityDialog);
    if (community) {
      this.toasts.success(`${community.name} is ready. Now design its parking grid.`);
      await this.router.navigate(['/communities', community.id, 'designer']);
    }
  }

  protected async checkOut(p: MyParking): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Check out of ${p.slotName}?`,
      message: `This frees the spot in ${p.communityName} for your neighbours.`,
      confirmText: 'Check out',
      icon: 'exit',
    });
    if (!ok) return;
    this.busyId.set(p.slotId);
    try {
      await this.api.checkOut(p.communityId, p.slotId);
      this.toasts.success(`Checked out of ${p.slotName}.`);
      await this.load();
    } catch (e) {
      this.toasts.error(e);
    } finally {
      this.busyId.set(null);
    }
  }

  protected async cancel(communityId: string, name: string): Promise<void> {
    const ok = await this.confirm.ask({ title: 'Withdraw your request?', message: `You can ask to join ${name} again later.`, confirmText: 'Withdraw' });
    if (!ok) return;
    try {
      await this.api.cancelJoin(communityId);
      this.toasts.show('Request withdrawn.');
      await this.load();
    } catch (e) {
      this.toasts.error(e);
    }
  }
}
