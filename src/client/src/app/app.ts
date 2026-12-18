import { ChangeDetectionStrategy, Component, ElementRef, HostListener, inject, signal, viewChild } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { Auth } from './core/auth';
import { Realtime } from './core/realtime';
import { Theme, Toasts, initials } from './core/ui';
import { Icon } from './shared/icon';

@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon],
  template: `
    <a class="skip-link" href="#main" (click)="focusMain($event)">Skip to content</a>
    <header class="site-header">
      <a class="brand" routerLink="/" aria-label="NeighborParking home">
        <span class="brand-mark">NP</span>
        <span class="brand-text"><strong>Neighbor</strong>Parking<small>Community spaces, clearly shared.</small></span>
      </a>
      <div class="spacer"></div>
      @if (auth.user(); as user) {
        <nav class="top-nav" aria-label="Main">
          <a routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }" class="nav-link"><np-icon name="home" /> <span>Communities</span></a>
          <a routerLink="/discover" routerLinkActive="active" class="nav-link"><np-icon name="search" /> <span>Discover</span></a>
        </nav>
        <span class="conn" [class]="'conn ' + realtime.status()" [attr.title]="connectionLabel()" role="status">
          <i></i><span class="sr-only">{{ connectionLabel() }}</span>
        </span>
        <button class="btn ghost icon-only" type="button" (click)="theme.toggle()" [attr.aria-label]="theme.isDark() ? 'Switch to light theme' : 'Switch to dark theme'">
          <np-icon [name]="theme.isDark() ? 'sun' : 'moon'" />
        </button>
        <div class="user-menu" #menuRoot>
          <button class="avatar-btn" type="button" (click)="menuOpen.set(!menuOpen())" [attr.aria-expanded]="menuOpen()" aria-haspopup="menu" aria-label="Account menu">
            <span class="avatar sm">{{ initials(user.fullName) }}</span>
            <np-icon name="chevronDown" [size]="14" />
          </button>
          @if (menuOpen()) {
            <div class="menu" role="menu">
              <div class="menu-head"><strong>{{ user.fullName }}</strong><small>{{ user.email }}</small></div>
              <a role="menuitem" routerLink="/profile" (click)="menuOpen.set(false)"><np-icon name="user" /> Profile & security</a>
              <button role="menuitem" type="button" (click)="logout()"><np-icon name="logout" /> Sign out</button>
            </div>
          }
        </div>
      }
    </header>

    <main id="main" tabindex="-1">
      @if (auth.ready()) {
        <router-outlet />
      } @else {
        <div class="loading-block"><span class="spinner"></span><p>Preparing your spaces…</p></div>
      }
    </main>

    <div class="toasts" aria-live="off">
      @for (t of toasts.items(); track t.id) {
        <div class="toast" [class]="'toast ' + t.kind">
          <np-icon [name]="t.kind === 'error' ? 'alert' : t.kind === 'success' ? 'check' : 'info'" />
          <p>{{ t.message }}</p>
          <button type="button" (click)="toasts.dismiss(t.id)" aria-label="Dismiss"><np-icon name="x" [size]="16" /></button>
        </div>
      }
    </div>
  `,
  styles: `
    :host { display: block; min-height: 100vh; }
    .site-header {
      position: sticky; top: 0; z-index: 50; height: var(--header-h); display: flex; align-items: center; gap: .6rem;
      padding: 0 clamp(1rem, 4vw, 2.5rem); border-bottom: 1px solid var(--line);
      background: color-mix(in srgb, var(--paper) 86%, transparent); backdrop-filter: blur(14px);
    }
    .brand { display: flex; align-items: center; gap: .7rem; color: var(--ink); text-decoration: none; font-size: 1.02rem; }
    .brand-mark { display: grid; place-items: center; width: 40px; height: 40px; border-radius: 50%; background: var(--navy); color: var(--on-navy); font-family: var(--font-display); font-weight: 700; }
    .brand-text small { display: block; font-size: .68rem; color: var(--muted); }
    .spacer { flex: 1; }
    .top-nav { display: flex; gap: .25rem; margin-right: .5rem; }
    .nav-link { display: inline-flex; align-items: center; gap: .4rem; padding: .45rem .8rem; border-radius: 999px; color: var(--muted); text-decoration: none; font-weight: 600; font-size: .9rem; }
    .nav-link:hover { color: var(--ink); background: color-mix(in srgb, var(--ink) 5%, transparent); }
    .nav-link.active { color: var(--ink); background: var(--surface); box-shadow: var(--shadow-sm); }
    .conn { width: 28px; height: 28px; display: grid; place-items: center; }
    .conn i { width: 9px; height: 9px; border-radius: 50%; background: var(--line-strong); }
    .conn.connected i { background: #3aa877; box-shadow: 0 0 0 4px color-mix(in srgb, #3aa877 18%, transparent); }
    .conn.connecting i, .conn.reconnecting i { background: var(--amber); animation: blink 1s ease-in-out infinite; }
    @keyframes blink { 50% { opacity: .3; } }
    .user-menu { position: relative; }
    .avatar-btn { display: inline-flex; align-items: center; gap: .2rem; border: 0; background: none; padding: .2rem; border-radius: 999px; color: var(--muted); }
    .avatar-btn .avatar { background: var(--green-soft); color: var(--green-ink); }
    .menu { position: absolute; right: 0; top: calc(100% + .5rem); min-width: 240px; background: var(--surface); border: 1px solid var(--line); border-radius: var(--radius); box-shadow: var(--shadow); padding: .4rem; display: grid; z-index: 60; }
    .menu-head { padding: .6rem .7rem .7rem; border-bottom: 1px solid var(--line); margin-bottom: .3rem; }
    .menu-head strong, .menu-head small { display: block; }
    .menu-head small { color: var(--muted); }
    .menu a, .menu button { display: flex; align-items: center; gap: .6rem; padding: .6rem .7rem; border-radius: 8px; border: 0; background: none; color: var(--ink); text-decoration: none; text-align: left; font-weight: 600; font-size: .9rem; }
    .menu a:hover, .menu button:hover { background: var(--surface-2); }
    main:focus { outline: none; }
    @media (max-width: 720px) {
      .brand-text small, .nav-link span { display: none; }
      .brand-text { display: none; }
    }
  `,
})
export class App {
  protected readonly auth = inject(Auth);
  protected readonly realtime = inject(Realtime);
  protected readonly theme = inject(Theme);
  protected readonly toasts = inject(Toasts);
  protected readonly menuOpen = signal(false);
  protected readonly initials = initials;
  private readonly menuRoot = viewChild<ElementRef<HTMLElement>>('menuRoot');

  constructor() {
    void this.auth.boot();
    // Move focus to the page after navigation so screen-reader and keyboard users start at the new content.
    inject(Router).events.pipe(filter(e => e instanceof NavigationEnd)).subscribe(() => {
      this.menuOpen.set(false);
    });
  }

  protected connectionLabel(): string {
    switch (this.realtime.status()) {
      case 'connected': return 'Live updates connected';
      case 'connecting': return 'Connecting to live updates…';
      case 'reconnecting': return 'Reconnecting to live updates…';
      default: return 'Live updates offline';
    }
  }

  protected focusMain(event: Event): void {
    event.preventDefault();
    document.getElementById('main')?.focus();
  }

  protected async logout(): Promise<void> {
    this.menuOpen.set(false);
    await this.auth.logout();
  }

  @HostListener('document:click', ['$event'])
  protected onDocumentClick(event: MouseEvent): void {
    const root = this.menuRoot()?.nativeElement;
    if (this.menuOpen() && root && !root.contains(event.target as Node)) this.menuOpen.set(false);
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.menuOpen.set(false);
  }
}
