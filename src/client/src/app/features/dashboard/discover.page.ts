import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { SearchResult } from '../../core/models';
import { Toasts } from '../../core/ui';
import { Icon } from '../../shared/icon';

@Component({
  selector: 'np-discover',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, Icon],
  template: `
    <div class="page page-narrow">
      <header class="page-head">
        <div>
          <span class="eyebrow">Find your neighbours</span>
          <h1>Join a community</h1>
          <p>Search by name, or enter the 8-character code a neighbour shared with you.
             <strong>Open</strong> communities (like free public lots) let you in straight away;
             the others show you the map after an administrator approves you.</p>
        </div>
      </header>

      <form class="search card" role="search" (ngSubmit)="search()">
        <np-icon name="search" [size]="20" />
        <label for="q" class="sr-only">Community name or code</label>
        <input id="q" class="search-input" [ngModel]="query()" (ngModelChange)="onType($event)" name="q" placeholder="e.g. Lakeview or LAKE2026"
               autocomplete="off" maxlength="100" autofocus />
        @if (searching()) { <span class="spinner"></span> }
      </form>

      @if (!query().trim()) {
        <div class="row suggest-head">
          <h2>Communities to explore</h2>
          <button class="btn ghost sm" type="button" (click)="loadSuggestions()" [disabled]="loadingSuggestions()">
            <np-icon name="refresh" [size]="16" /> Show others
          </button>
        </div>
      }
      <div class="results" aria-live="polite">
        @if (!query().trim() && loadingSuggestions() && !suggestions().length) {
          <div class="center"><span class="spinner"></span></div>
        }
        @if (searched() && !results().length && !searching()) {
          <div class="empty">
            <div class="empty-icon"><np-icon name="search" /></div>
            <h3>No communities found</h3>
            <p>Check the spelling or ask a neighbour for the exact community code. You can also create your own.</p>
            <a class="btn outline" routerLink="/">Back to dashboard</a>
          </div>
        }
        @for (r of shown(); track r.id) {
          <article class="card result">
            <div class="result-body">
              <div class="row wrap"><h3>{{ r.name }}</h3><span class="code-chip">{{ r.code }}</span></div>
              <div class="row wrap tags">
                @if (r.joinPolicy === 'OPEN') {
                  <span class="badge ok"><np-icon name="check" [size]="12" /> Open · join instantly</span>
                } @else {
                  <span class="badge"><np-icon name="lock" [size]="12" /> Needs approval</span>
                }
                @if (r.isSample) { <span class="badge warn">Sample</span> }
                <span class="meta"><np-icon name="users" [size]="14" /> {{ r.memberCount }} {{ r.memberCount === 1 ? 'member' : 'members' }}</span>
                <span class="meta"><np-icon name="grid" [size]="14" /> {{ r.totalSpots }} spots</span>
              </div>
              <p class="muted">{{ r.description || (r.joinPolicy === 'OPEN' ? 'Open community' : 'Private community') }}</p>
            </div>
            @switch (r.membershipStatus) {
              @case ('APPROVED') { <a class="btn outline sm" [routerLink]="['/communities', r.id, 'map']">Open map</a> }
              @case ('PENDING') {
                <div class="row"><span class="badge warn">Pending approval</span>
                  <button class="btn ghost sm" type="button" [disabled]="busyId() === r.id" (click)="withdraw(r)">Withdraw</button></div>
              }
              @case ('BANNED') { <span class="badge bad">Not available</span> }
              @default {
                <button class="btn primary sm" type="button" [disabled]="busyId() === r.id" (click)="request(r)">
                  @if (busyId() === r.id) { <span class="spinner"></span> } {{ r.joinPolicy === 'OPEN' ? 'Join now' : 'Request access' }}
                </button>
              }
            }
          </article>
        }
      </div>
      <p class="muted center hint" style="margin-top: 2rem">Type at least 2 characters to search.</p>
    </div>
  `,
  styles: `
    .search { display: flex; align-items: center; gap: .75rem; padding: .5rem 1.1rem; border-radius: 999px; color: var(--muted); }
    .search-input { flex: 1; border: 0; background: none; font-size: 1.05rem; padding: .7rem 0; outline: none; color: var(--ink); }
    .search:focus-within { box-shadow: 0 0 0 3px color-mix(in srgb, var(--green) 25%, transparent); }
    .results { display: grid; gap: .8rem; margin-top: 1.5rem; }
    .result { display: flex; align-items: center; gap: 1rem; }
    .result-body { flex: 1; min-width: 0; }
    .result h3 { margin: 0; }
    .result p { margin: .2rem 0 0; }
    .hint { font-size: .85rem; }
    .suggest-head { justify-content: space-between; margin-top: 2rem; }
    .suggest-head h2 { margin: 0; font-size: 1.1rem; }
    .suggest-head + .results { margin-top: .8rem; }
    .wrap { flex-wrap: wrap; }
    .tags { gap: .45rem; margin-top: .4rem; }
    .meta { display: inline-flex; align-items: center; gap: .25rem; font-size: .8rem; color: var(--muted); }
  `,
})
export class DiscoverPage implements OnInit {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly suggestions = signal<SearchResult[]>([]);
  protected readonly loadingSuggestions = signal(false);
  /** Search results while typing; a random selection of communities otherwise. */
  protected readonly shown = computed(() => (this.query().trim() ? this.results() : this.suggestions()));
  private readonly toasts = inject(Toasts);
  protected readonly query = signal('');
  protected readonly results = signal<SearchResult[]>([]);
  protected readonly searching = signal(false);
  protected readonly searched = signal(false);
  protected readonly busyId = signal<string | null>(null);
  private debounce: ReturnType<typeof setTimeout> | null = null;
  private seq = 0;

  ngOnInit(): void {
    void this.loadSuggestions();
  }

  protected async loadSuggestions(): Promise<void> {
    this.loadingSuggestions.set(true);
    try {
      const { results } = await this.api.discover();
      this.suggestions.set(results);
    } catch (e) {
      this.toasts.error(e);
    } finally {
      this.loadingSuggestions.set(false);
    }
  }

  protected onType(value: string): void {
    this.query.set(value);
    if (this.debounce) clearTimeout(this.debounce);
    this.debounce = setTimeout(() => void this.search(), 300);
  }

  protected async search(): Promise<void> {
    const q = this.query().trim();
    if (q.length < 2) {
      this.results.set([]);
      this.searched.set(false);
      return;
    }
    const mine = ++this.seq;
    this.searching.set(true);
    try {
      const { results } = await this.api.search(q);
      if (mine === this.seq) {
        this.results.set(results);
        this.searched.set(true);
      }
    } catch (e) {
      this.toasts.error(e);
    } finally {
      if (mine === this.seq) this.searching.set(false);
    }
  }

  private patch(id: string, status: SearchResult['membershipStatus']): void {
    const update = (list: SearchResult[]) => list.map(r => (r.id === id ? { ...r, membershipStatus: status } : r));
    this.results.update(update);
    this.suggestions.update(update);
  }

  protected async request(r: SearchResult): Promise<void> {
    this.busyId.set(r.id);
    try {
      const { status } = await this.api.requestJoin(r.id);
      this.patch(r.id, status);
      if (status === 'APPROVED') {
        this.toasts.success(`Welcome to ${r.name}! Pick a free spot to park.`);
        await this.router.navigate(['/communities', r.id, 'map']);
      } else {
        this.toasts.success(`Request sent to ${r.name}. You'll be notified when an administrator responds.`);
      }
    } catch (e) {
      this.toasts.error(e);
    } finally {
      this.busyId.set(null);
    }
  }

  protected async withdraw(r: SearchResult): Promise<void> {
    this.busyId.set(r.id);
    try {
      await this.api.cancelJoin(r.id);
      this.patch(r.id, undefined);
      this.toasts.show('Request withdrawn.');
    } catch (e) {
      this.toasts.error(e);
    } finally {
      this.busyId.set(null);
    }
  }
}
