import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { Cell, Member, SlotDetail, vehicleIcon, vehicleTypeLabel } from '../../core/models';
import { Clock, Dialogs, Toasts, formatDateTime, formatDuration, initials } from '../../core/ui';
import { Auth } from '../../core/auth';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { AssignMemberData, AssignMemberDialog } from './assign-member.dialog';
import { CommunityStore } from './community.store';
import { CellContent, describeCell } from './parking-cell';

const ZOOM_KEY = 'np-map-zoom';

@Component({
  selector: 'np-map-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, CellContent],
  template: `
    @if (store.map(); as map) {
      <div class="map-layout">
        <section class="map-main" aria-label="Parking map">
          <div class="toolbar">
            <div class="legend" aria-hidden="true">
              <span><i class="l-av"></i>Available</span>
              <span><i class="l-oc"></i>Occupied (icon = vehicle type)</span>
              <span><i class="l-road"></i>Road</span>
              <span><i class="l-struct"></i>Structure</span>
              <span><i class="l-gate"></i>Gate</span>
            </div>
            <span class="spacer"></span>
            <div class="find">
              <np-icon name="search" [size]="15" />
              <input class="input" type="search" placeholder="Find a spot or driver" aria-label="Find a spot or driver"
                     [value]="query()" (input)="query.set($any($event.target).value)" (keydown.enter)="selectFirstMatch()" (keydown.escape)="query.set('')" />
              @if (query().trim()) { <span class="find-count" aria-live="polite">{{ matches().size }} found</span> }
            </div>
            <div class="row">
              <button class="btn ghost icon-only sm" type="button" (click)="zoom(-8)" aria-label="Zoom out" [disabled]="cellSize() <= 40"><np-icon name="zoomOut" /></button>
              <button class="btn ghost icon-only sm" type="button" (click)="zoom(8)" aria-label="Zoom in" [disabled]="cellSize() >= 96"><np-icon name="zoomIn" /></button>
              <button class="btn ghost sm" type="button" (click)="fit()" title="Fit the whole grid on screen">Fit</button>
              <button class="btn ghost sm" type="button" (click)="refresh()" [disabled]="refreshing()"><np-icon name="refresh" [size]="15" /> Refresh</button>
            </div>
          </div>

          @if (!store.counts().total) {
            <div class="empty">
              <div class="empty-icon"><np-icon name="grid" /></div>
              <h3>No parking spots yet</h3>
              @if (store.isAdmin()) {
                <p>Design the layout: draw roads, gates and walls, then add named parking spots.</p>
                <a class="btn primary" routerLink="../designer">Open the grid designer</a>
              } @else {
                <p>An administrator hasn't published the parking layout yet. It will appear here automatically.</p>
              }
            </div>
          } @else {
            <div class="grid-stage" #stage>
              <div class="pgrid" role="grid" [attr.aria-rowcount]="map.rows" [attr.aria-colcount]="map.cols"
                   aria-label="Parking layout. Use arrow keys to move between cells and Enter to select a spot."
                   [style.--cell]="cellSize() + 'px'" [style.grid-template-columns]="'repeat(' + map.cols + ', var(--cell))'"
                   (keydown)="onKeydown($event)">
                @for (row of matrix(); track $index; let r = $index) {
                  <div role="row" style="display: contents">
                    @for (cell of row; track $index; let c = $index) {
                      <div role="gridcell" class="pcell" [id]="'cell-' + r + '-' + c"
                           [class]="cellClass(cell)"
                           [attr.tabindex]="focusR() === r && focusC() === c ? 0 : -1"
                           [attr.aria-label]="describe(cell)"
                           [attr.aria-selected]="cell.slotId ? selectedId() === cell.slotId : null"
                           (click)="onCellClick(cell, r, c)">
                        <np-cell-content [cell]="cell" [showStatus]="cellSize() >= 56" />
                        @if (cell.occupant?.isMe) { <span class="pcell-badge">YOU</span> }
                      </div>
                    }
                  </div>
                }
              </div>
            </div>
          }
        </section>

        <aside class="panel" [class.open]="!!selected()" aria-label="Spot details">
          @if (selected(); as cell) {
            <div class="panel-card card">
              <div class="row">
                <span class="spot-chip" [class.occ]="cell.status === 'OCCUPIED'">{{ cell.label }}</span>
                <div>
                  <span class="eyebrow" style="margin: 0">Parking spot</span>
                  <strong>{{ cell.status === 'OCCUPIED' ? 'Occupied' : 'Available' }}</strong>
                </div>
                <span class="spacer"></span>
                <button class="btn ghost icon-only sm" type="button" (click)="selectedId.set(null)" aria-label="Close details"><np-icon name="x" /></button>
              </div>

              @if (cell.status === 'OCCUPIED' && occupantOf(cell); as o) {
                <div class="occupant">
                  <span class="avatar">{{ initials(o.fullName) }}</span>
                  <div>
                    <strong>{{ o.isMe ? 'You' : o.fullName }}</strong>
                    <small class="vehicle-line"><np-icon [name]="vehicleIcon(o.vehicleType)" [size]="15" /> {{ vehicleTypeLabel(o.vehicleType) }} · {{ o.vehicleName }}</small>
                  </div>
                </div>
                <dl class="kv">
                  <dt>Parked for</dt><dd>{{ duration(o.checkedInAt) }}</dd>
                  <dt>Since</dt><dd>{{ dateTime(o.checkedInAt) }}</dd>
                  @if (o.licensePlate) { <dt>Plate</dt><dd class="mono">{{ o.licensePlate }}</dd> }
                  @if (o.phone) { <dt>Phone</dt><dd><a [href]="'tel:' + o.phone">{{ o.phone }}</a></dd> }
                  @if (o.email) { <dt>Email</dt><dd><a [href]="'mailto:' + o.email">{{ o.email }}</a></dd> }
                  @if (o.checkInType === 'ADMIN_FORCE') { <dt>Checked in</dt><dd>by an administrator</dd> }
                </dl>
              } @else {
                <p class="muted">This spot is free. Check in only when you are physically arriving — NeighborParking runs on trust.</p>
              }

              <div class="actions">
                @if (cell.status !== 'OCCUPIED') {
                  @if (!myActiveSlot()) {
                    <button class="btn success block" type="button" [disabled]="busy()" (click)="checkIn(cell)">
                      @if (busy()) { <span class="spinner"></span> } @else { <np-icon name="check" /> } Check in here
                    </button>
                  } @else {
                    <p class="banner info"><np-icon name="info" /> You're already parked in {{ myActiveSlotLabel() }}. Check out there first.</p>
                  }
                  @if (store.isAdmin()) {
                    <button class="btn outline block" type="button" [disabled]="busy()" (click)="assign(cell)"><np-icon name="user" /> Assign to a member</button>
                  }
                } @else if (cell.occupant?.isMe) {
                  <button class="btn primary block" type="button" [disabled]="busy()" (click)="checkOut(cell)">
                    @if (busy()) { <span class="spinner"></span> } @else { <np-icon name="exit" /> } Check out
                  </button>
                } @else if (store.isAdmin()) {
                  <button class="btn danger block" type="button" [disabled]="busy()" (click)="forceCheckOut(cell)"><np-icon name="shield" /> Force check-out</button>
                } @else {
                  <p class="muted small">Only {{ cell.occupant?.fullName ?? 'the driver' }} or an administrator can release this spot.</p>
                }
              </div>

              @if (store.isAdmin() && detail()?.recentOccupancies?.length) {
                <div class="recent">
                  <h3>Recent use</h3>
                  <ul>
                    @for (o of detail()!.recentOccupancies!; track o.id) {
                      <li><strong>{{ o.fullName }}</strong> <small class="muted">{{ dateTime(o.checkedInAt) }}{{ o.checkedOutAt ? ' → ' + dateTime(o.checkedOutAt) : ' · now' }}</small></li>
                    }
                  </ul>
                </div>
              }
            </div>
          } @else {
            <div class="panel-card card summary">
              <div class="stats">
                <div><strong class="ok">{{ store.counts().available }}</strong><span>Available</span></div>
                <div><strong class="bad">{{ store.counts().occupied }}</strong><span>Occupied</span></div>
                <div><strong>{{ store.counts().total }}</strong><span>Total</span></div>
              </div>
              @if (myActiveSlot(); as mine) {
                <div class="banner info"><np-icon name="car" /><p>You're parked in <strong>{{ mine.label }}</strong> · {{ duration(mine.occupant!.checkedInAt) }}</p></div>
                <button class="btn primary block" type="button" (click)="select(mine)">Show my spot</button>
              } @else if (store.counts().available) {
                <p class="muted">Tap a green spot to check in, or let us pick the free spot closest to the entrance.</p>
                <button class="btn success block" type="button" (click)="suggest()"><np-icon name="sparkle" /> Suggest a spot</button>
              } @else if (store.counts().total) {
                <div class="banner warn"><np-icon name="alert" /><p>The lot is full right now. Spots turn green here the moment someone leaves.</p></div>
              }
              <p class="hint muted"><np-icon name="info" [size]="14" /> Keyboard: arrow keys move, Enter selects.</p>
            </div>
          }
        </aside>
      </div>
    }
  `,
  styles: `
    .vehicle-line { display: inline-flex; align-items: center; gap: .3rem; }
    .map-layout { display: grid; grid-template-columns: minmax(0, 1fr) 340px; gap: 1.25rem; align-items: start; }
    .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-bottom: .9rem; }
    .grid-stage { max-height: calc(100vh - 260px); }
    .find { position: relative; display: flex; align-items: center; }
    .find np-icon { position: absolute; left: .65rem; color: var(--muted); pointer-events: none; }
    .find .input { min-height: 34px; width: 210px; padding: .3rem .6rem .3rem 2rem; border-radius: 999px; }
    .find-count { position: absolute; right: .7rem; font-size: .72rem; color: var(--muted); pointer-events: none; }
    :host ::ng-deep .pcell.dim { opacity: .28; }
    :host ::ng-deep .pcell.match { box-shadow: 0 0 0 3px var(--surface), 0 0 0 5px var(--amber); z-index: 2; }
    .panel { position: sticky; top: calc(var(--header-h) + 1rem); }
    .panel-card { display: grid; gap: 1rem; }
    .spot-chip { display: grid; place-items: center; min-width: 56px; height: 56px; padding: 0 .6rem; border-radius: 12px; font-weight: 800; background: var(--green-soft); color: var(--green-ink); border: 1px solid var(--green-line); }
    .spot-chip.occ { background: var(--red-soft); color: var(--red-ink); border-color: var(--red-line); }
    .occupant { display: flex; align-items: center; gap: .75rem; padding: .75rem; border-radius: var(--radius); background: var(--surface-2); }
    .occupant strong, .occupant small { display: block; }
    .occupant small { color: var(--muted); }
    .actions { display: grid; gap: .5rem; }
    .actions .banner { margin: 0; font-size: .88rem; }
    .small { font-size: .85rem; margin: 0; }
    .stats { display: grid; grid-template-columns: repeat(3, 1fr); text-align: center; gap: .5rem; }
    .stats strong { display: block; font-family: var(--font-display); font-size: 2rem; }
    .stats .ok { color: var(--green-ink); }
    .stats .bad { color: var(--red-ink); }
    .stats span { font-size: .75rem; color: var(--muted); }
    .hint { font-size: .78rem; display: flex; gap: .35rem; align-items: center; margin: 0; }
    .recent h3 { font-size: 1rem; }
    .recent ul { list-style: none; margin: 0; padding: 0; display: grid; gap: .4rem; font-size: .85rem; }
    .recent small { display: block; }
    @media (max-width: 960px) {
      .map-layout { grid-template-columns: minmax(0, 1fr); }
      .grid-stage { max-height: none; }
      .panel { position: static; }
      .panel.open { position: fixed; left: 0; right: 0; bottom: 0; top: auto; z-index: 40; padding: .5rem; }
      .panel.open .panel-card { max-height: 70vh; overflow: auto; border-radius: 20px 20px 12px 12px; box-shadow: var(--shadow-lg); }
    }
  `,
})
export class MapPage {
  protected readonly vehicleIcon = vehicleIcon;
  protected readonly vehicleTypeLabel = vehicleTypeLabel;
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly auth = inject(Auth);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');

  protected readonly initials = initials;
  protected readonly busy = signal(false);
  protected readonly refreshing = signal(false);
  protected readonly cellSize = signal(Number(localStorage.getItem(ZOOM_KEY)) || (window.innerWidth < 640 ? 52 : 64));
  protected readonly selectedId = signal<string | null>(null);
  protected readonly suggestedId = signal<string | null>(null);
  protected readonly detail = signal<SlotDetail | null>(null);
  protected readonly focusR = signal(0);
  protected readonly query = signal('');
  /** Slot ids whose name, driver or vehicle matches the search box. */
  protected readonly matches = computed(() => {
    const q = this.query().trim().toLowerCase();
    const found = new Set<string>();
    if (!q) return found;
    for (const c of this.store.map()?.cells ?? []) {
      if (c.type !== 'PARKING' || !c.slotId) continue;
      const o = c.occupant;
      const hay = [c.label ?? '', o?.fullName ?? '', o?.vehicleName ?? '', o?.licensePlate ?? ''].join(' ').toLowerCase();
      if (hay.includes(q)) found.add(c.slotId);
    }
    return found;
  });
  protected readonly focusC = signal(0);

  /** rows × cols matrix with EMPTY placeholders, built from the sparse cell list. */
  protected readonly matrix = computed<Cell[][]>(() => {
    const map = this.store.map();
    if (!map) return [];
    const grid: Cell[][] = Array.from({ length: map.rows }, (_, r) =>
      Array.from({ length: map.cols }, (_, c) => ({ row: r, col: c, type: 'EMPTY' as const })),
    );
    for (const cell of map.cells) if (cell.row < map.rows && cell.col < map.cols) grid[cell.row][cell.col] = cell;
    return grid;
  });

  protected readonly selected = computed(() => {
    const id = this.selectedId();
    return id ? (this.store.map()?.cells.find(c => c.slotId === id) ?? null) : null;
  });

  protected readonly myActiveSlot = computed(() => {
    const map = this.store.map();
    return map?.viewerActiveSlotId ? (map.cells.find(c => c.slotId === map.viewerActiveSlotId) ?? null) : null;
  });
  protected readonly myActiveSlotLabel = computed(() => this.myActiveSlot()?.label ?? '');

  constructor() {
    // Without a saved zoom, size the grid to fit the screen once it first renders.
    if (!localStorage.getItem(ZOOM_KEY)) {
      let done = false;
      effect(() => {
        if (done || !this.stage() || !this.store.map()) return;
        done = true;
        untracked(() => queueMicrotask(() => this.fit(false)));
      });
    }
    // Load admin-only spot details (contact info, recent use) when a spot is selected or changes state.
    effect(() => {
      const cell = this.selected();
      const status = cell?.status;
      untracked(() => {
        this.detail.set(null);
        const id = this.store.id();
        if (cell?.slotId && id && this.store.isAdmin()) {
          void this.api.slot(id, cell.slotId).then(d => this.selectedId() === cell.slotId && this.detail.set(d)).catch(() => undefined);
        }
      });
      void status;
    });
    // If the selected spot disappears after a layout change, close the panel.
    effect(() => {
      if (this.selectedId() && !this.selected()) untracked(() => this.selectedId.set(null));
    });
  }

  /** Admin spot details include contact fields that realtime patches do not carry. */
  protected occupantOf(cell: Cell) {
    const d = this.detail();
    return d && d.slot.slotId === cell.slotId && d.slot.occupant?.userId === cell.occupant?.userId ? d.slot.occupant : cell.occupant;
  }

  protected cellClass(cell: Cell): string {
    let cls = `pcell t-${cell.type}`;
    if (cell.status) cls += ` s-${cell.status}`;
    if (cell.occupant?.isMe) cls += ' mine';
    if (cell.slotId && cell.slotId === this.selectedId()) cls += ' selected';
    if (cell.slotId && cell.slotId === this.suggestedId()) cls += ' suggested';
    if (this.query().trim() && cell.type === 'PARKING') cls += cell.slotId && this.matches().has(cell.slotId) ? ' match' : ' dim';
    return cls;
  }

  protected describe(cell: Cell): string {
    return describeCell(cell);
  }
  protected duration(iso: string): string {
    return formatDuration(iso, this.clock.now());
  }
  protected dateTime(iso: string): string {
    return formatDateTime(iso);
  }

  protected zoom(delta: number): void {
    const next = Math.min(96, Math.max(28, this.cellSize() + delta));
    this.cellSize.set(next);
    localStorage.setItem(ZOOM_KEY, String(next));
  }

  /** Largest cell size (28–80 px) at which the whole grid fits the width of the map area. */
  protected fit(remember = true): void {
    const el = this.stage()?.nativeElement;
    const map = this.store.map();
    if (!el || !map) return;
    const style = getComputedStyle(el);
    const inner = el.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    const size = Math.min(80, Math.max(28, Math.floor((inner - (map.cols - 1) * 5) / map.cols)));
    this.cellSize.set(size);
    if (remember) localStorage.setItem(ZOOM_KEY, String(size));
  }

  protected async refresh(): Promise<void> {
    this.refreshing.set(true);
    await this.store.refresh();
    this.refreshing.set(false);
  }

  protected select(cell: Cell): void {
    if (!cell.slotId) return;
    this.selectedId.set(cell.slotId);
    this.focusR.set(cell.row);
    this.focusC.set(cell.col);
    queueMicrotask(() => this.host.nativeElement.querySelector<HTMLElement>(`#cell-${cell.row}-${cell.col}`)?.scrollIntoView({ block: 'nearest', inline: 'nearest' }));
  }

  protected onCellClick(cell: Cell, r: number, c: number): void {
    this.focusR.set(r);
    this.focusC.set(c);
    if (cell.slotId) this.selectedId.set(cell.slotId);
  }

  protected onKeydown(event: KeyboardEvent): void {
    const map = this.store.map();
    if (!map) return;
    let r = this.focusR(), c = this.focusC();
    switch (event.key) {
      case 'ArrowUp': r = Math.max(0, r - 1); break;
      case 'ArrowDown': r = Math.min(map.rows - 1, r + 1); break;
      case 'ArrowLeft': c = Math.max(0, c - 1); break;
      case 'ArrowRight': c = Math.min(map.cols - 1, c + 1); break;
      case 'Home': c = 0; break;
      case 'End': c = map.cols - 1; break;
      case 'Enter':
      case ' ': {
        const cell = this.matrix()[r]?.[c];
        if (cell?.slotId) this.selectedId.set(cell.slotId);
        event.preventDefault();
        return;
      }
      case 'Escape': this.selectedId.set(null); return;
      default: return;
    }
    event.preventDefault();
    this.focusR.set(r);
    this.focusC.set(c);
    queueMicrotask(() => this.host.nativeElement.querySelector<HTMLElement>(`#cell-${r}-${c}`)?.focus());
  }

  protected selectFirstMatch(): void {
    const id = this.matches().values().next().value;
    const cell = id ? this.store.map()?.cells.find(c => c.slotId === id) : undefined;
    if (cell) this.select(cell);
  }

  /** Picks the available spot closest to an entry gate (Manhattan distance), or the first free spot. */
  protected suggest(): void {
    const map = this.store.map();
    if (!map) return;
    const gates = map.cells.filter(c => c.type === 'ENTRY_GATE');
    const free = map.cells.filter(c => c.type === 'PARKING' && c.status !== 'OCCUPIED');
    if (!free.length) return;
    const score = (c: Cell) => (gates.length ? Math.min(...gates.map(g => Math.abs(g.row - c.row) + Math.abs(g.col - c.col))) : c.row * 100 + c.col);
    const best = free.reduce((a, b) => (score(b) < score(a) ? b : a));
    this.suggestedId.set(best.slotId!);
    this.select(best);
    setTimeout(() => this.suggestedId.set(null), 4500);
  }

  private async act(action: () => Promise<unknown>, success: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await action();
      this.toasts.success(success);
      await this.store.refresh();
    } catch (e) {
      this.toasts.error(e);
      await this.store.refresh();
    } finally {
      this.busy.set(false);
    }
  }

  protected async checkIn(cell: Cell): Promise<void> {
    const user = this.auth.user();
    const ok = await this.confirm.ask({
      title: `Check in to ${cell.label}?`,
      message: 'Only check in when you are arriving now. Remember to check out when you leave.',
      details: [
        { label: 'Community', value: this.store.detail()?.name ?? '' },
        { label: 'Spot', value: cell.label ?? '' },
        { label: 'Vehicle', value: `${user?.vehicleName ?? ''} · ${user?.licensePlate ?? ''}` },
      ],
      confirmText: 'Check in',
      tone: 'success',
      icon: 'car',
    });
    if (!ok) return;
    await this.act(() => this.api.checkIn(this.store.id()!, cell.slotId!), `You're checked in to ${cell.label}.`);
  }

  protected async checkOut(cell: Cell): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Check out of ${cell.label}?`,
      message: 'The spot turns green for everyone immediately.',
      confirmText: 'Check out',
      icon: 'exit',
    });
    if (!ok) return;
    await this.act(() => this.api.checkOut(this.store.id()!, cell.slotId!), `Checked out of ${cell.label}. Drive safe!`);
  }

  protected async forceCheckOut(cell: Cell): Promise<void> {
    const o = cell.occupant;
    const ok = await this.confirm.ask({
      title: `Force check-out of ${cell.label}?`,
      message: 'Use this when a driver forgot to check out. The action is recorded in the activity log with your name.',
      details: o
        ? [
            { label: 'Driver', value: o.fullName },
            { label: 'Vehicle', value: `${o.vehicleName}${o.licensePlate ? ' · ' + o.licensePlate : ''}` },
            { label: 'Parked for', value: this.duration(o.checkedInAt) },
          ]
        : undefined,
      confirmText: 'Force check-out',
      tone: 'danger',
      icon: 'shield',
    });
    if (!ok) return;
    await this.act(() => this.api.forceCheckOut(this.store.id()!, cell.slotId!), `${cell.label} has been released.`);
  }

  protected async assign(cell: Cell): Promise<void> {
    const member = await this.dialogs.open<Member, AssignMemberData>(AssignMemberDialog, {
      communityId: this.store.id()!,
      slotLabel: cell.label ?? '',
    });
    if (!member) return;
    await this.act(() => this.api.forceCheckIn(this.store.id()!, cell.slotId!, member.userId), `${member.fullName} is now checked in to ${cell.label}.`);
  }
}
