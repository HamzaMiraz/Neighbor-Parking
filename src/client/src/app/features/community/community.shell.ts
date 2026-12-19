import { Clipboard } from '@angular/cdk/clipboard';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, untracked } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Realtime } from '../../core/realtime';
import { Toasts } from '../../core/ui';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';

@Component({
  selector: 'np-community-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon],
  providers: [CommunityStore],
  template: `
    @if (store.error(); as err) {
      <div class="page page-narrow">
        <div class="empty" role="alert">
          <div class="empty-icon"><np-icon [name]="err.status === 404 || err.status === 403 ? 'lock' : 'wifiOff'" /></div>
          @if (err.status === 404 || err.status === 403) {
            <h2>This community isn't available</h2>
            <p>It may not exist, or you're not an approved member yet. Communities are private — ask an administrator to approve your request.</p>
          } @else {
            <h2>We couldn't open this community</h2>
            <p>{{ err.message }}</p>
          }
          <div class="row-wrap" style="justify-content: center">
            <a class="btn outline" routerLink="/">Back to dashboard</a>
            <a class="btn primary" routerLink="/discover">Find communities</a>
          </div>
        </div>
      </div>
    } @else {
      <section class="community-bar">
        <div class="bar-inner">
          <a class="back" routerLink="/"><np-icon name="back" [size]="16" /> All communities</a>
          <div class="heading">
            <div class="title">
              @if (store.detail(); as d) {
                <span class="badge" [class.owner]="d.role === 'OWNER'" [class.admin]="d.role === 'ADMIN'">{{ d.role }}</span>
                @if (d.joinPolicy === 'OPEN') { <span class="badge ok">Open community</span> }
                @if (d.isSample) { <span class="badge warn" title="Sample community with fictional residents">Sample</span> }
                <h1>{{ d.name }}</h1>
                <p class="muted sub">
                  @if (d.address) { <span><np-icon name="pin" [size]="14" /> {{ d.address }}</span> }
                  <button class="code-btn" type="button" (click)="copyCode(d.code)" title="Copy community code">
                    <np-icon name="copy" [size]="13" /> <span class="code-chip">{{ d.code }}</span>
                  </button>
                  <span><np-icon name="users" [size]="14" /> {{ d.memberCount }} member{{ d.memberCount === 1 ? '' : 's' }}</span>
                </p>
              } @else {
                <div class="skeleton" style="width: 70px; height: 20px; border-radius: 99px"></div>
                <div class="skeleton" style="width: min(420px, 80vw); height: 44px; margin-top: .6rem"></div>
              }
            </div>
            <div class="live" [class]="'live ' + realtime.status()" role="status" aria-live="polite">
              <i></i>
              <span>{{ realtime.status() === 'connected' ? 'Live' : realtime.status() === 'offline' ? 'Offline' : 'Reconnecting…' }}</span>
            </div>
          </div>
          <nav class="tabs" aria-label="Community sections">
            <a routerLink="map" routerLinkActive="active"><np-icon name="map" [size]="16" /> Live map</a>
            <a routerLink="members" routerLinkActive="active"><np-icon name="users" [size]="16" /> Members</a>
            @if (store.isAdmin()) {
              <a routerLink="requests" routerLinkActive="active"><np-icon name="inbox" [size]="16" /> Requests
                @if (store.detail()?.pendingRequestCount) { <span class="count-dot">{{ store.detail()?.pendingRequestCount }}</span> }
              </a>
              <a routerLink="designer" routerLinkActive="active"><np-icon name="grid" [size]="16" /> Grid designer</a>
            }
            <a routerLink="activity" routerLinkActive="active"><np-icon name="history" [size]="16" /> {{ store.isAdmin() ? 'Activity' : 'My history' }}</a>
            <a routerLink="settings" routerLinkActive="active"><np-icon name="settings" [size]="16" /> {{ store.isAdmin() ? 'Settings' : 'About' }}</a>
          </nav>
        </div>
      </section>
      <div class="community-content">
        @if (store.loading() && !store.map()) {
          <div class="loading-block"><span class="spinner"></span><p>Opening the live map…</p></div>
        } @else {
          <router-outlet />
        }
      </div>
    }
  `,
  styles: `
    .community-bar { background: var(--surface); border-bottom: 1px solid var(--line); }
    .bar-inner { max-width: 1400px; margin: 0 auto; padding: 1.1rem clamp(1rem, 4vw, 2.5rem) 0; }
    .back { display: inline-flex; align-items: center; gap: .35rem; color: var(--muted); text-decoration: none; font-size: .88rem; margin-bottom: .75rem; }
    .back:hover { color: var(--ink); }
    .heading { display: flex; align-items: flex-end; justify-content: space-between; gap: 1rem; }
    .title h1 { font-size: clamp(1.8rem, 4vw, 2.6rem); margin: .45rem 0 .25rem; }
    .sub { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem 1.1rem; font-size: .88rem; margin: 0 0 .25rem; }
    .sub span { display: inline-flex; align-items: center; gap: .3rem; }
    .code-btn { display: inline-flex; align-items: center; gap: .3rem; border: 1px dashed var(--line-strong); background: none; border-radius: 6px; padding: .1rem .45rem; color: var(--muted); }
    .code-btn:hover { border-color: var(--green); color: var(--green-ink); }
    .live { display: inline-flex; align-items: center; gap: .45rem; font-weight: 700; font-size: .85rem; color: var(--muted); white-space: nowrap; padding-bottom: .4rem; }
    .live i { width: 9px; height: 9px; border-radius: 50%; background: var(--line-strong); }
    .live.connected { color: var(--green-ink); }
    .live.connected i { background: #3aa877; box-shadow: 0 0 0 5px color-mix(in srgb, #3aa877 16%, transparent); }
    .live.connecting i, .live.reconnecting i { background: var(--amber); }
    .live.connecting, .live.reconnecting { color: var(--amber); }
    .tabs { margin-top: .9rem; border-bottom: 0; }
    .community-content { max-width: 1400px; margin: 0 auto; padding: 1.5rem clamp(1rem, 4vw, 2.5rem) 4rem; }
  `,
})
export class CommunityShell {
  protected readonly store = inject(CommunityStore);
  protected readonly realtime = inject(Realtime);
  private readonly clipboard = inject(Clipboard);
  private readonly toasts = inject(Toasts);
  readonly communityId = input.required<string>();

  constructor() {
    effect(() => {
      const id = this.communityId();
      untracked(() => void this.store.open(id));
    });
    inject(DestroyRef).onDestroy(() => this.store.close());
  }

  protected copyCode(code: string): void {
    this.clipboard.copy(code);
    this.toasts.success(`Community code ${code} copied. Share it with neighbours so they can find you.`);
  }
}
