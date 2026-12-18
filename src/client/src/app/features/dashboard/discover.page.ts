import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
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
          <p>Search by name, or enter the 8-character code a neighbour shared with you. Communities stay private:
             you only see the map after an administrator approves you.</p>
        </div>
      </header>

      <form class="search card" role="search" (ngSubmit)="search()">
        <np-icon name="search" [size]="20" />
        <label for="q" class="sr-only">Community name or code</label>
        <input id="q" class="search-input" [ngModel]="query()" (ngModelChange)="onType($event)" name="q" placeholder="e.g. Lakeview or LAKE2026"
               autocomplete="off" maxlength="100" autofocus />
        @if (searching()) { <span class="spinner"></span> }
      </form>

      <div class="results" aria-live="polite">
        @if (searched() && !results().length && !searching()) {
          <div class="empty">
            <div class="empty-icon"><np-icon name="search" /></div>
            <h3>No communities found</h3>
            <p>Check the spelling or ask a neighbour for the exact community code. You can also create your own.</p>
            <a class="btn outline" routerLink="/">Back to dashboard</a>
          </div>
        }
        @for (r of results(); track r.id) {
          <article class="card result">
            <div class="result-body">
              <div class="row"><h3>{{ r.name }}</h3><span class="code-chip">{{ r.code }}</span></div>
              <p class="muted">{{ r.description || 'Private community' }}</p>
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
                  @if (busyId() === r.id) { <span class="spinner"></span> } Request access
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
  `,
})
export class DiscoverPage {
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  protected readonly query = signal('');
  protected readonly results = signal<SearchResult[]>([]);
  protected readonly searching = signal(false);
  protected readonly searched = signal(false);
  protected readonly busyId = signal<string | null>(null);
  private debounce: ReturnType<typeof setTimeout> | null = null;
  private seq = 0;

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
    this.results.update(list => list.map(r => (r.id === id ? { ...r, membershipStatus: status } : r)));
  }

  protected async request(r: SearchResult): Promise<void> {
    this.busyId.set(r.id);
    try {
      await this.api.requestJoin(r.id);
      this.patch(r.id, 'PENDING');
      this.toasts.success(`Request sent to ${r.name}. You'll be notified when an administrator responds.`);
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
