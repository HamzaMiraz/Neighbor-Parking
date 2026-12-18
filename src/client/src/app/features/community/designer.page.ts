import { ChangeDetectionStrategy, Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, ApiError } from '../../core/api';
import { Cell, CellType, LayoutCellInput, SlotStatus } from '../../core/models';
import { Toasts } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';
import { CommunityStore } from './community.store';
import { CELL_META, CellContent } from './parking-cell';
import { HasUnsavedChanges } from './unsaved.guard';
import { SIZE_PRESETS, TEMPLATES, TemplateId, buildTemplate, rowLetter, templateFits } from './layout-templates';

type Tool = CellType | 'SELECT';

interface DCell {
  type: CellType;
  label: string;
  slotId?: string;
  /** Server status at load time; occupied spots cannot be moved, renamed or removed. */
  status?: SlotStatus;
}

interface Snapshot {
  rows: number;
  cols: number;
  cells: Record<string, DCell>;
}

const MAX = 50;
const key = (r: number, c: number) => `${r},${c}`;
const parseKey = (k: string) => k.split(',').map(Number) as [number, number];

const PALETTE: { tool: Tool; label: string; icon: string; hint: string }[] = [
  { tool: 'SELECT', label: 'Select / move', icon: 'cursor', hint: 'Inspect, rename, or drag a spot to move it' },
  { tool: 'PARKING', label: 'Parking spot', icon: 'car', hint: 'Named automatically; rename in the inspector' },
  { tool: 'ROAD', label: 'Road', icon: 'road', hint: 'Driving lanes' },
  { tool: 'ENTRY_GATE', label: 'Entry gate', icon: 'enter', hint: 'Used to suggest the nearest spot' },
  { tool: 'EXIT_GATE', label: 'Exit gate', icon: 'exit', hint: '' },
  { tool: 'WALL', label: 'Wall', icon: 'wall', hint: '' },
  { tool: 'PILLAR', label: 'Pillar', icon: 'pillar', hint: '' },
  { tool: 'NO_PARKING', label: 'No parking', icon: 'noParking', hint: '' },
  { tool: 'EMPTY', label: 'Eraser', icon: 'eraser', hint: 'Clear cells' },
];

@Component({
  selector: 'np-designer-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, NgTemplateOutlet, Icon, CellContent],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
    '(window:pointerup)': 'endStroke()',
    '(window:keydown)': 'onShortcut($event)',
    '(document:click)': 'onDocumentClick($event)',
  },
  template: `
    @if (loading()) {
      <div class="loading-block"><span class="spinner"></span> Loading layout…</div>
    } @else if (loadError()) {
      <div class="banner error"><np-icon name="alert" /><p>{{ loadError() }}</p><button class="btn sm outline" type="button" (click)="load()">Retry</button></div>
    } @else {
      @if (remoteChange()) {
        <div class="banner warn top-banner" role="status">
          <np-icon name="alert" />
          <p>Another administrator published a new layout while you were editing. Saving now will be refused — reload to start from their version.</p>
          <button class="btn sm outline" type="button" (click)="reloadDiscarding()">Reload</button>
        </div>
      }

      <div class="designer">
        <aside class="palette card" aria-label="Tools">
          <h3>Tools</h3>
          <div class="tools" role="radiogroup" aria-label="Drawing tool">
            @for (p of palette; track p.tool) {
              <button type="button" role="radio" class="tool" [class.active]="tool() === p.tool" [attr.aria-checked]="tool() === p.tool"
                      [title]="p.hint" (click)="tool.set(p.tool)">
                <span class="swatch" [class]="'swatch pcell t-' + (p.tool === 'SELECT' ? 'SELECT' : p.tool) + (p.tool === 'PARKING' ? ' s-AVAILABLE' : '')"><np-icon [name]="p.icon" [size]="16" /></span>
                {{ p.label }}
              </button>
            }
          </div>

          <div class="field">
            <label for="prefix">Spot name prefix</label>
            <input id="prefix" class="input" maxlength="8" [ngModel]="prefix()" (ngModelChange)="prefix.set($event)" placeholder="A" />
            <span class="hint">Next spot: <strong class="mono">{{ nextName() }}</strong></span>
          </div>

          <div class="size-head">
            <h3>Grid size</h3>
            <span class="dim-chip mono">{{ rows() }} × {{ cols() }}</span>
          </div>
          <button class="btn outline sm size-trigger" type="button" (click)="sizeOpen.set(!sizeOpen())"><np-icon name="grid" [size]="15" /> Resize grid…</button>

          <h3>Layout tools</h3>
          <div class="segmented mode" role="radiogroup" aria-label="Painting mode">
            <button type="button" role="radio" [class.active]="mode() === 'brush'" [attr.aria-checked]="mode() === 'brush'" (click)="mode.set('brush')" title="Paint cell by cell (B toggles)">Brush</button>
            <button type="button" role="radio" [class.active]="mode() === 'box'" [attr.aria-checked]="mode() === 'box'" (click)="mode.set('box')" title="Drag a rectangle to fill it (B toggles)">Box fill</button>
          </div>
          <div class="field">
            <label for="template">Apply a template</label>
            <div class="template-pick">
              <select id="template" class="select" [ngModel]="templateChoice()" (ngModelChange)="templateChoice.set($event)">
                @for (t of templates; track t.id) {
                  @if (t.id !== 'blank') {
                    <option [value]="t.id" [disabled]="!templateFits(t, rows(), cols())">{{ t.name }}{{ templateFits(t, rows(), cols()) ? '' : ' (grid too small)' }}</option>
                  }
                }
              </select>
              <button class="btn outline sm" type="button" (click)="applyTemplate()">Apply</button>
            </div>
            <span class="hint">Replaces everything except occupied spots. Undo restores it.</span>
          </div>
          <button class="btn ghost sm" type="button" (click)="renumber()" title="Rename free spots row by row: A-01, A-02 … B-01 …"><np-icon name="hash" [size]="15" /> Renumber spots</button>
          <button class="btn ghost sm" type="button" (click)="clearAll()"><np-icon name="trash" [size]="15" /> Clear everything</button>
          <p class="muted tip"><np-icon name="lock" [size]="13" /> Occupied spots are locked until the driver checks out.</p>
        </aside>

        <section class="canvas" aria-label="Layout canvas">
          <div class="canvas-bar">
            <button class="btn ghost icon-only sm" type="button" (click)="undo()" [disabled]="!past().length" aria-label="Undo" title="Undo (Ctrl+Z)"><np-icon name="undo" /></button>
            <button class="btn ghost icon-only sm" type="button" (click)="redo()" [disabled]="!future().length" aria-label="Redo" title="Redo (Ctrl+Y)"><np-icon name="redo" /></button>
            <span class="divider"></span>
            <button class="btn ghost icon-only sm" type="button" (click)="zoom(-8)" aria-label="Zoom out"><np-icon name="zoomOut" /></button>
            <button class="btn ghost icon-only sm" type="button" (click)="zoom(8)" aria-label="Zoom in"><np-icon name="zoomIn" /></button>
            <button class="btn ghost sm" type="button" (click)="fit()" title="Fit the whole grid on screen">Fit</button>
            <span class="divider"></span>
            <div class="size-pop-wrap">
              <button class="btn outline sm" type="button" (click)="sizeOpen.set(!sizeOpen())" [attr.aria-expanded]="sizeOpen()" aria-haspopup="dialog">
                <np-icon name="grid" [size]="15" /> {{ rows() }} × {{ cols() }} <np-icon name="chevronDown" [size]="14" />
              </button>
              @if (sizeOpen()) {
                <div class="size-pop card" role="dialog" aria-label="Grid size" (keydown.escape)="sizeOpen.set(false)">
                  <div class="size-head"><h3>Grid size</h3><span class="dim-chip mono">{{ rows() }} × {{ cols() }}</span></div>
                  <ng-container *ngTemplateOutlet="sizeControls; context: { $implicit: 'pop' }" />
                </div>
              }
            </div>
            <span class="spacer"></span>
            @if (dirty()) {
              <span class="changes">
                @if (diff().added) { <span class="badge ok">+{{ diff().added }} spots</span> }
                @if (diff().removed) { <span class="badge bad">−{{ diff().removed }} spots</span> }
                @if (diff().renamed) { <span class="badge">{{ diff().renamed }} renamed</span> }
                @if (diff().moved) { <span class="badge">{{ diff().moved }} moved</span> }
                @if (diff().other) { <span class="badge">{{ diff().other }} other edit{{ diff().other === 1 ? '' : 's' }}</span> }
              </span>
              <button class="btn outline sm" type="button" (click)="revert()" [disabled]="saving()">Discard</button>
            } @else {
              <span class="muted small">All changes saved · version {{ layoutVersion() }}</span>
            }
            <button class="btn primary sm" type="button" (click)="save()" [disabled]="!dirty() || saving() || problems().length > 0">
              @if (saving()) { <span class="spinner"></span> } @else { <np-icon name="check" [size]="15" /> } Publish layout
            </button>
          </div>

          @if (problems().length) {
            <div class="banner error problems" role="alert">
              <np-icon name="alert" />
              <p>{{ problems()[0] }}@if (problems().length > 1) { <span> (+{{ problems().length - 1 }} more)</span> }</p>
            </div>
          }

          <div class="grid-stage" #stage (pointerleave)="hover.set(null)">
            <div class="grid-frame">
            <div class="pgrid design" role="grid" [attr.aria-rowcount]="rows()" [attr.aria-colcount]="cols()"
                 aria-label="Layout editor. Arrow keys move, Enter or Space applies the current tool, Delete erases."
                 [style.--cell]="cellSize() + 'px'" [style.grid-template-columns]="'repeat(' + cols() + ', var(--cell))'"
                 (keydown)="onGridKey($event)">
              @for (row of matrix(); track r; let r = $index) {
                <div role="row" style="display: contents">
                  @for (cell of row; track c; let c = $index) {
                    <div role="gridcell" class="pcell" [id]="'d-' + r + '-' + c"
                         [class]="cellClass(cell, r, c)"
                         [attr.tabindex]="focus()[0] === r && focus()[1] === c ? 0 : -1"
                         [attr.aria-label]="ariaFor(cell, r, c)"
                         (pointerdown)="startStroke($event, r, c)"
                         (pointerenter)="enterCell(r, c)">
                      <np-cell-content [cell]="cell" [showStatus]="false" />
                      @if (cell.status === 'OCCUPIED') { <np-icon class="pcell-lock" name="lock" [size]="12" /> }
                    </div>
                  }
                </div>
              }
            </div>
            <button class="edge edge-right" type="button" (click)="resizeEdges(0, 0, 0, 1)" [disabled]="cols() >= max" title="Add a column on the right" aria-label="Add a column on the right"><np-icon name="plus" [size]="14" /></button>
            <button class="edge edge-bottom" type="button" (click)="resizeEdges(0, 1, 0, 0)" [disabled]="rows() >= max" title="Add a row at the bottom" aria-label="Add a row at the bottom"><np-icon name="plus" [size]="14" /></button>
            </div>
          </div>
          <p class="muted small help">
            Click or drag to paint; switch to <strong>Box fill</strong> to fill a rectangle. With <strong>Select</strong>, drag a spot onto an empty cell to move it — its history is kept.
            Use the <strong>+</strong> bars to add a column or row. Shortcuts: <kbd>Ctrl</kbd>+<kbd>Z</kbd> undo, <kbd>Ctrl</kbd>+<kbd>Y</kbd> redo,
            <kbd>1</kbd>–<kbd>9</kbd> pick a tool, <kbd>B</kbd> brush/box, <kbd>Ctrl</kbd>+<kbd>S</kbd> publish.
          </p>
        </section>

        <aside class="inspector card" aria-label="Inspector">
          <h3>Inspector</h3>
          @if (selectedCell(); as s) {
            <p class="muted small">Row {{ s.r + 1 }}, column {{ s.c + 1 }}</p>
            <div class="row">
              <span class="swatch big" [class]="'swatch big pcell t-' + s.cell.type + (s.cell.type === 'PARKING' ? ' s-' + (s.cell.status ?? 'AVAILABLE') : '')"></span>
              <strong>{{ meta[s.cell.type].label }}</strong>
            </div>
            @if (s.cell.type !== 'EMPTY') {
              <div class="field">
                <label for="cell-label">{{ s.cell.type === 'PARKING' ? 'Spot name' : 'Label (optional)' }}</label>
                <input id="cell-label" class="input" [attr.maxlength]="s.cell.type === 'PARKING' ? 40 : 24"
                       [disabled]="s.cell.status === 'OCCUPIED'" [value]="s.cell.label" (change)="rename(s.r, s.c, $any($event.target).value)" />
                @if (s.cell.status === 'OCCUPIED') { <span class="hint">Locked: someone is parked here.</span> }
                @else if (s.cell.slotId) { <span class="hint">Existing spot — renaming keeps its parking history.</span> }
                @else if (s.cell.type === 'PARKING') { <span class="hint">New spot — created when you publish.</span> }
              </div>
              @if (s.cell.status !== 'OCCUPIED') {
                <button class="btn ghost sm danger-ghost" type="button" (click)="erase(s.r, s.c)"><np-icon name="eraser" [size]="15" /> Clear cell</button>
              }
            }
          } @else {
            <p class="muted small">Choose <strong>Select</strong> and click a cell to rename it or see its details.</p>
          }
          <h3>Summary</h3>
          <dl class="kv">
            <dt>Parking spots</dt><dd>{{ totals().spots }}</dd>
            <dt>Occupied (locked)</dt><dd>{{ totals().locked }}</dd>
            <dt>Gates</dt><dd>{{ totals().gates }}</dd>
            <dt>Grid</dt><dd>{{ rows() }} × {{ cols() }}</dd>
          </dl>
          @if (!totals().gates && totals().spots) {
            <p class="banner warn small"><np-icon name="info" [size]="15" /> Add an entry gate so “Suggest a spot” can pick the closest free spot.</p>
          }
        </aside>
      </div>
    }

    <ng-template #sizeControls let-where>
      <div class="presets">
        @for (p of presets; track p.label) {
          <button type="button" class="chip" [class.active]="rows() === p.rows && cols() === p.cols" (click)="resize(p.rows, p.cols)" [title]="p.hint">
            {{ p.label }} <span class="mono">{{ p.rows }}×{{ p.cols }}</span>
          </button>
        }
      </div>
      <div class="size">
        <div class="field">
          <label [for]="'rows-' + where">Rows</label>
          <div class="stepper">
            <button class="btn ghost icon-only sm" type="button" aria-label="Remove the bottom row" (click)="resizeEdges(0, -1, 0, 0)" [disabled]="rows() <= 1"><np-icon name="minus" /></button>
            <input [id]="'rows-' + where" class="input" type="number" min="1" [max]="max" [value]="rows()" (change)="resizeFromInput($event, 'rows')" />
            <button class="btn ghost icon-only sm" type="button" aria-label="Add a row at the bottom" (click)="resizeEdges(0, 1, 0, 0)" [disabled]="rows() >= max"><np-icon name="plus" /></button>
          </div>
        </div>
        <div class="field">
          <label [for]="'cols-' + where">Columns</label>
          <div class="stepper">
            <button class="btn ghost icon-only sm" type="button" aria-label="Remove the right column" (click)="resizeEdges(0, 0, 0, -1)" [disabled]="cols() <= 1"><np-icon name="minus" /></button>
            <input [id]="'cols-' + where" class="input" type="number" min="1" [max]="max" [value]="cols()" (change)="resizeFromInput($event, 'cols')" />
            <button class="btn ghost icon-only sm" type="button" aria-label="Add a column on the right" (click)="resizeEdges(0, 0, 0, 1)" [disabled]="cols() >= max"><np-icon name="plus" /></button>
          </div>
        </div>
      </div>
      <div class="edges" role="group" aria-label="Add or remove at the top and left">
        <span class="label">Top / left edge</span>
        <div class="edge-buttons">
          <button class="btn ghost sm" type="button" (click)="resizeEdges(1, 0, 0, 0)" [disabled]="rows() >= max || !!totals().locked">+ Row on top</button>
          <button class="btn ghost sm" type="button" (click)="resizeEdges(-1, 0, 0, 0)" [disabled]="rows() <= 1 || !!totals().locked">− Top row</button>
          <button class="btn ghost sm" type="button" (click)="resizeEdges(0, 0, 1, 0)" [disabled]="cols() >= max || !!totals().locked">+ Column on left</button>
          <button class="btn ghost sm" type="button" (click)="resizeEdges(0, 0, -1, 0)" [disabled]="cols() <= 1 || !!totals().locked">− Left column</button>
        </div>
        @if (totals().locked) { <span class="hint">Top/left changes shift every cell, so they wait until no spot is occupied.</span> }
      </div>
    </ng-template>
  `,
  styles: `
    .top-banner { margin-bottom: 1rem; }
    .designer { display: grid; grid-template-columns: 220px minmax(0, 1fr) 250px; gap: 1rem; align-items: start; }
    .palette, .inspector { display: grid; grid-template-columns: minmax(0, 1fr); gap: .9rem; position: sticky; top: calc(var(--header-h) + 1rem); }
    .palette .row { min-width: 0; }
    .palette .select { min-width: 0; }
    .mode { display: flex; }
    .template-pick { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .4rem; }
    .mode button { flex: 1; }
    h3 { font-size: .95rem; margin: 0; }
    .tools { display: grid; gap: .25rem; }
    .tool { display: flex; align-items: center; gap: .6rem; padding: .4rem .5rem; border-radius: 10px; border: 1px solid transparent; background: none; color: inherit; font: inherit; font-size: .88rem; text-align: left; }
    .tool:hover { background: var(--surface-2); }
    .tool.active { background: var(--green-soft); border-color: var(--green-line); font-weight: 700; }
    .swatch { --cell: 28px; width: 28px !important; height: 28px !important; border-radius: 7px !important; cursor: inherit !important; flex: none; }
    .swatch.big { --cell: 36px; width: 36px !important; height: 36px !important; }
    .swatch.t-SELECT { background: var(--surface-2); color: var(--ink); border: 1px solid var(--line); }
    .swatch:hover { transform: none !important; }
    .size { display: grid; grid-template-columns: 1fr 1fr; gap: .5rem; }
    .size-head { display: flex; align-items: center; justify-content: space-between; gap: .5rem; }
    .dim-chip { font-size: .8rem; font-weight: 700; padding: .15rem .5rem; border-radius: 999px; background: var(--paper-2); border: 1px solid var(--line); }
    .presets { display: flex; flex-wrap: wrap; gap: .3rem; }
    .chip { border: 1px solid var(--line-strong); background: var(--surface); color: var(--ink); border-radius: 999px; padding: .2rem .55rem; font: inherit; font-size: .76rem; font-weight: 600; }
    .chip span { color: var(--muted); font-size: .7rem; }
    .chip:hover { border-color: var(--green); }
    .chip.active { background: var(--green-soft); border-color: var(--green); }
    .edges { display: grid; gap: .3rem; }
    .edges .label { font-size: .75rem; }
    .edge-buttons { display: grid; grid-template-columns: 1fr 1fr; gap: .25rem; }
    .edge-buttons .btn { justify-content: flex-start; padding-inline: .5rem; font-size: .76rem; }
    .edges .hint { font-size: .72rem; color: var(--muted); }
    .mode { align-self: start; }
    .size-pop-wrap { position: relative; }
    .size-pop { position: absolute; top: calc(100% + 6px); left: 0; z-index: 30; width: 300px; display: grid; gap: .75rem; box-shadow: var(--shadow-lg); }
    .grid-frame { display: grid; grid-template-columns: max-content 22px; grid-template-rows: max-content 22px; gap: 6px; width: max-content; margin: 0 auto; }
    .grid-frame .pgrid { margin: 0; }
    .edge { display: grid; place-items: center; border: 1.5px dashed var(--line-strong); border-radius: 8px; background: color-mix(in srgb, var(--surface) 60%, transparent); color: var(--muted); padding: 0; }
    .edge:hover:not(:disabled) { border-color: var(--green); color: var(--green-ink); background: var(--green-soft); }
    .edge:disabled { opacity: .35; }
    .edge-right { grid-row: 1; grid-column: 2; }
    .edge-bottom { grid-row: 2; grid-column: 1; }
    .design .pcell.boxed { outline: 2px dashed var(--green); outline-offset: -2px; background-color: color-mix(in srgb, var(--green-soft) 70%, transparent); }
    .stepper { display: flex; align-items: center; gap: .25rem; }
    .stepper .input { text-align: center; min-height: 34px; padding: .3rem; }
    .tip { font-size: .78rem; display: flex; gap: .35rem; align-items: center; margin: 0; }
    .canvas { min-width: 0; display: grid; gap: .75rem; }
    .canvas-bar { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem; }
    .divider { width: 1px; height: 22px; background: var(--line); margin: 0 .25rem; }
    .changes { display: flex; flex-wrap: wrap; gap: .3rem; }
    .small { font-size: .82rem; margin: 0; }
    .problems { font-size: .88rem; }
    .grid-stage { max-height: calc(100vh - 290px); touch-action: none; }
    .design .pcell { cursor: crosshair; }
    .design .pcell.t-PARKING:hover { transform: none; }
    .design .pcell.hovered { outline: 2px solid var(--green); outline-offset: 1px; }
    .design .pcell.locked { cursor: not-allowed; }
    .design .pcell.invalid { box-shadow: 0 0 0 2px var(--surface), 0 0 0 4px var(--red); }
    .design .pcell.dragging { opacity: .45; }
    .design .pcell.drop { outline: 2px dashed var(--navy); }
    .help { line-height: 1.6; }
    kbd { font-family: var(--font-mono); font-size: .75rem; padding: .05rem .3rem; border: 1px solid var(--line-strong); border-radius: 4px; background: var(--surface); }
    @media (max-width: 1180px) {
      .designer { grid-template-columns: 200px minmax(0, 1fr); }
      .inspector { grid-column: 1 / -1; position: static; }
    }
    @media (max-width: 760px) {
      .designer { grid-template-columns: minmax(0, 1fr); }
      .palette { position: static; }
      .tools { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); }
    }
  `,
})
export class DesignerPage implements HasUnsavedChanges {
  protected readonly store = inject(CommunityStore);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly palette = PALETTE;
  protected readonly meta = CELL_META;
  protected readonly max = MAX;
  protected readonly presets = SIZE_PRESETS;
  protected readonly templates = TEMPLATES;
  protected readonly templateFits = templateFits;
  protected readonly sizeOpen = signal(false);
  protected readonly mode = signal<'brush' | 'box'>('brush');
  protected readonly box = signal<{ a: [number, number]; b: [number, number] } | null>(null);
  protected readonly templateChoice = signal<TemplateId>('aisles');

  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly remoteChange = signal(false);

  protected readonly rows = signal(1);
  protected readonly cols = signal(1);
  protected readonly cells = signal<Record<string, DCell>>({});
  protected readonly layoutVersion = signal(0);
  private readonly original = signal<Snapshot>({ rows: 1, cols: 1, cells: {} });

  protected readonly tool = signal<Tool>('PARKING');
  protected readonly prefix = signal('A');
  protected readonly cellSize = signal(56);
  protected readonly focus = signal<[number, number]>([0, 0]);
  protected readonly selected = signal<[number, number] | null>(null);
  protected readonly hover = signal<[number, number] | null>(null);
  protected readonly past = signal<Snapshot[]>([]);
  protected readonly future = signal<Snapshot[]>([]);

  private stroke: { active: boolean; recorded: boolean } = { active: false, recorded: false };
  protected readonly drag = signal<{ from: [number, number]; over: [number, number] | null } | null>(null);

  protected readonly matrix = computed<Cell[][]>(() => {
    const cells = this.cells();
    return Array.from({ length: this.rows() }, (_, r) =>
      Array.from({ length: this.cols() }, (_, c) => {
        const d = cells[key(r, c)];
        return d
          ? { row: r, col: c, type: d.type, label: d.label, slotId: d.slotId, status: d.type === 'PARKING' ? (d.status ?? 'AVAILABLE') : undefined }
          : { row: r, col: c, type: 'EMPTY' as const };
      }),
    );
  });

  protected readonly selectedCell = computed(() => {
    const s = this.selected();
    if (!s) return null;
    const [r, c] = s;
    if (r >= this.rows() || c >= this.cols()) return null;
    return { r, c, cell: this.cells()[key(r, c)] ?? { type: 'EMPTY' as CellType, label: '' } };
  });

  protected readonly nextName = computed(() => this.computeNextName(this.cells()));

  protected readonly totals = computed(() => {
    let spots = 0, locked = 0, gates = 0;
    for (const d of Object.values(this.cells())) {
      if (d.type === 'PARKING') { spots++; if (d.status === 'OCCUPIED') locked++; }
      if (d.type === 'ENTRY_GATE' || d.type === 'EXIT_GATE') gates++;
    }
    return { spots, locked, gates };
  });

  /** Duplicate or missing spot names (keys of offending cells) plus human-readable messages. */
  private readonly validation = computed(() => {
    const invalid = new Set<string>();
    const messages: string[] = [];
    const byName = new Map<string, string>();
    for (const [k, d] of Object.entries(this.cells())) {
      if (d.type !== 'PARKING') continue;
      const name = d.label.trim();
      const [r, c] = parseKey(k);
      if (!name) {
        invalid.add(k);
        messages.push(`The spot at row ${r + 1}, column ${c + 1} needs a name.`);
        continue;
      }
      const norm = name.toUpperCase();
      const other = byName.get(norm);
      if (other) {
        invalid.add(k);
        invalid.add(other);
        messages.push(`The name “${name}” is used more than once.`);
      } else byName.set(norm, k);
    }
    return { invalid, messages };
  });
  protected readonly problems = computed(() => this.validation().messages);

  protected readonly diff = computed(() => {
    const before = this.original();
    const now = this.cells();
    const oldById = new Map<string, { k: string; d: DCell }>();
    for (const [k, d] of Object.entries(before.cells)) if (d.slotId) oldById.set(d.slotId, { k, d });
    let added = 0, renamed = 0, moved = 0, other = 0;
    const kept = new Set<string>();
    for (const [k, d] of Object.entries(now)) {
      if (d.type === 'PARKING') {
        if (!d.slotId) { added++; continue; }
        const prev = oldById.get(d.slotId);
        if (!prev) { added++; continue; }
        kept.add(d.slotId);
        if (prev.d.label.trim() !== d.label.trim()) renamed++;
        if (prev.k !== k) moved++;
      } else {
        const prev = before.cells[k];
        if (!prev || prev.type !== d.type || prev.label !== d.label) other++;
      }
    }
    for (const [k, d] of Object.entries(before.cells)) {
      if (d.type !== 'PARKING' && (!now[k] || now[k].type !== d.type)) other++;
    }
    const removed = [...oldById.keys()].filter(id => !kept.has(id)).length;
    if (before.rows !== this.rows() || before.cols !== this.cols()) other++;
    return { added, removed, renamed, moved, other };
  });

  protected readonly dirty = computed(() => {
    const d = this.diff();
    return d.added + d.removed + d.renamed + d.moved + d.other > 0;
  });

  constructor() {
    void this.load();
    // React to another admin's layout publish: reload when clean, warn when there are local edits.
    effect(() => {
      const latest = this.store.latestLayoutVersion();
      const local = this.layoutVersion();
      const busy = this.saving() || this.loading();
      untracked(() => {
        if (busy || !local || latest <= local) return;
        if (this.dirty()) this.remoteChange.set(true);
        else void this.load();
      });
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty() && !this.saving();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) event.preventDefault();
  }

  async load(): Promise<void> {
    const id = this.store.id();
    if (!id) return;
    const first = this.layoutVersion() === 0;
    this.loading.set(first);
    try {
      const res = await this.api.layout(id);
      const cells: Record<string, DCell> = {};
      for (const c of res.cells) {
        if (c.type === 'EMPTY') continue;
        cells[key(c.row, c.col)] = { type: c.type, label: c.label ?? '', slotId: c.slotId ?? undefined, status: c.status };
      }
      this.rows.set(res.rows);
      this.cols.set(res.cols);
      this.cells.set(cells);
      this.layoutVersion.set(res.layoutVersion);
      this.original.set({ rows: res.rows, cols: res.cols, cells: structuredClone(cells) });
      this.past.set([]);
      this.future.set([]);
      this.remoteChange.set(false);
      this.loadError.set(null);
      this.guessPrefix(cells);
      if (first) afterNextRender(() => this.fit(), { injector: this.injector });
    } catch (e) {
      this.loadError.set(ApiError.from(e).message);
    } finally {
      this.loading.set(false);
    }
  }

  private guessPrefix(cells: Record<string, DCell>): void {
    const names = Object.values(cells).filter(d => d.type === 'PARKING').map(d => d.label);
    const m = names.map(n => /^(.*?)[-\s]?\d+$/.exec(n)?.[1]).find(p => p !== undefined);
    if (m !== undefined) this.prefix.set(m);
  }

  private computeNextName(cells: Record<string, DCell>): string {
    const prefix = this.prefix().trim();
    const sep = prefix ? '-' : '';
    const used = new Set(Object.values(cells).filter(d => d.type === 'PARKING').map(d => d.label.trim().toUpperCase()));
    for (let n = 1; n < 10000; n++) {
      const name = `${prefix}${sep}${String(n).padStart(2, '0')}`;
      if (!used.has(name.toUpperCase())) return name;
    }
    return `${prefix}${sep}${Date.now() % 10000}`;
  }

  // ----- History -----
  private snapshot(): Snapshot {
    return { rows: this.rows(), cols: this.cols(), cells: structuredClone(this.cells()) };
  }
  private record(): void {
    this.past.update(p => [...p.slice(-99), this.snapshot()]);
    this.future.set([]);
  }
  private restore(s: Snapshot): void {
    this.rows.set(s.rows);
    this.cols.set(s.cols);
    this.cells.set(s.cells);
  }
  protected undo(): void {
    const p = this.past();
    if (!p.length) return;
    this.future.update(f => [...f, this.snapshot()]);
    this.restore(p[p.length - 1]);
    this.past.set(p.slice(0, -1));
  }
  protected redo(): void {
    const f = this.future();
    if (!f.length) return;
    this.past.update(p => [...p, this.snapshot()]);
    this.restore(f[f.length - 1]);
    this.future.set(f.slice(0, -1));
  }

  // ----- Rendering helpers -----
  protected cellClass(cell: Cell, r: number, c: number): string {
    const k = key(r, c);
    let cls = `pcell t-${cell.type}`;
    if (cell.status) cls += ` s-${cell.status}`;
    if (cell.status === 'OCCUPIED') cls += ' locked';
    const sel = this.selected();
    if (sel && sel[0] === r && sel[1] === c) cls += ' selected';
    const h = this.hover();
    if (h && h[0] === r && h[1] === c && this.tool() !== 'SELECT') cls += ' hovered';
    if (this.validation().invalid.has(k)) cls += ' invalid';
    const d = this.drag();
    if (d && d.from[0] === r && d.from[1] === c) cls += ' dragging';
    if (d?.over && d.over[0] === r && d.over[1] === c) cls += ' drop';
    if (this.inBox(r, c)) cls += ' boxed';
    return cls;
  }

  protected ariaFor(cell: Cell, r: number, c: number): string {
    const where = `Row ${r + 1}, column ${c + 1}`;
    if (cell.type === 'EMPTY') return `${where}, empty`;
    const name = CELL_META[cell.type].label;
    const label = cell.label ? ` ${cell.label}` : '';
    return `${where}, ${name}${label}${cell.status === 'OCCUPIED' ? ', occupied and locked' : ''}`;
  }

  protected zoom(delta: number): void {
    this.cellSize.set(Math.min(88, Math.max(24, this.cellSize() + delta)));
  }

  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');

  /** Picks the largest cell size (24–64 px) at which the whole grid fits the canvas width. */
  protected fit(): void {
    const el = this.stage()?.nativeElement;
    if (!el) return;
    const style = getComputedStyle(el);
    const inner = el.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight) - 28; // + handle column
    const size = Math.floor((inner - (this.cols() - 1) * 5) / this.cols());
    this.cellSize.set(Math.min(64, Math.max(24, size)));
  }

  // ----- Editing -----
  /** Applies the current tool to one cell. Returns false when nothing changed. */
  private apply(r: number, c: number, tool: CellType): boolean {
    const k = key(r, c);
    const current = this.cells()[k];
    if (current?.status === 'OCCUPIED') return false;
    if (tool === 'EMPTY') {
      if (!current) return false;
      this.cells.update(cells => {
        const next = { ...cells };
        delete next[k];
        return next;
      });
      return true;
    }
    if (current?.type === tool) return false;
    const label = tool === 'PARKING' ? this.computeNextName(this.cells()) : '';
    this.cells.update(cells => ({ ...cells, [k]: { type: tool, label } }));
    return true;
  }

  private paint(r: number, c: number): void {
    const tool = this.tool();
    if (tool === 'SELECT') return;
    const k = key(r, c);
    const current = this.cells()[k];
    if (current?.status === 'OCCUPIED') return;
    if (!this.stroke.recorded && (tool === 'EMPTY' ? !!current : current?.type !== tool)) {
      this.record();
      this.stroke.recorded = true;
    }
    this.apply(r, c, tool);
  }

  protected startStroke(event: PointerEvent, r: number, c: number): void {
    if (event.button !== 0) return;
    event.preventDefault();
    this.focus.set([r, c]);
    (event.currentTarget as HTMLElement).releasePointerCapture?.(event.pointerId);
    if (this.tool() === 'SELECT') {
      this.selected.set([r, c]);
      const d = this.cells()[key(r, c)];
      if (d?.type === 'PARKING' && d.status !== 'OCCUPIED') this.drag.set({ from: [r, c], over: null });
      return;
    }
    if (this.mode() === 'box') {
      this.box.set({ a: [r, c], b: [r, c] });
      return;
    }
    this.stroke = { active: true, recorded: false };
    this.paint(r, c);
  }

  protected enterCell(r: number, c: number): void {
    this.hover.set([r, c]);
    const bx = this.box();
    if (bx) {
      this.box.set({ ...bx, b: [r, c] });
      return;
    }
    const d = this.drag();
    if (d) {
      this.drag.set({ ...d, over: [r, c] });
      return;
    }
    if (this.stroke.active) this.paint(r, c);
  }

  endStroke(): void {
    this.stroke.active = false;
    const bx = this.box();
    if (bx) {
      this.box.set(null);
      this.fillBox(bx.a, bx.b);
      return;
    }
    const d = this.drag();
    if (!d) return;
    this.drag.set(null);
    if (!d.over || (d.over[0] === d.from[0] && d.over[1] === d.from[1])) return;
    this.moveCell(d.from, d.over);
  }

  /** Applies the current tool to every cell of the rectangle (one undo step). */
  private fillBox(a: [number, number], b: [number, number]): void {
    const tool = this.tool();
    if (tool === 'SELECT') return;
    this.stroke = { active: false, recorded: false };
    for (let r = Math.min(a[0], b[0]); r <= Math.max(a[0], b[0]); r++) {
      for (let c = Math.min(a[1], b[1]); c <= Math.max(a[1], b[1]); c++) this.paint(r, c);
    }
  }

  private inBox(r: number, c: number): boolean {
    const bx = this.box();
    if (!bx) return false;
    return r >= Math.min(bx.a[0], bx.b[0]) && r <= Math.max(bx.a[0], bx.b[0]) && c >= Math.min(bx.a[1], bx.b[1]) && c <= Math.max(bx.a[1], bx.b[1]);
  }

  private moveCell(from: [number, number], to: [number, number]): void {
    const fromKey = key(...from), toKey = key(...to);
    const cells = this.cells();
    const target = cells[toKey];
    if (target && target.type !== 'EMPTY') {
      this.toasts.show('Drop a spot onto an empty cell. Clear the cell first to replace it.');
      return;
    }
    this.record();
    this.cells.update(cs => {
      const next = { ...cs, [toKey]: cs[fromKey] };
      delete next[fromKey];
      return next;
    });
    this.selected.set(to);
    this.focus.set(to);
  }

  protected rename(r: number, c: number, value: string): void {
    const k = key(r, c);
    const d = this.cells()[k];
    if (!d || d.status === 'OCCUPIED' || d.label === value.trim()) return;
    this.record();
    this.cells.update(cs => ({ ...cs, [k]: { ...d, label: value.trim() } }));
  }

  protected erase(r: number, c: number): void {
    if (!this.cells()[key(r, c)]) return;
    this.record();
    this.apply(r, c, 'EMPTY');
  }

  /** Resizes so the grid becomes rows × cols, growing or shrinking at the bottom and right edges. */
  protected async resize(rows: number, cols: number): Promise<void> {
    rows = Math.min(MAX, Math.max(1, Math.round(rows) || 1));
    cols = Math.min(MAX, Math.max(1, Math.round(cols) || 1));
    await this.resizeEdges(0, rows - this.rows(), 0, cols - this.cols());
  }

  /**
   * Grows (positive) or shrinks (negative) the grid at each edge. Changes at the top or left shift every
   * cell, which would move occupied spots, so they are only allowed while nothing is occupied.
   */
  protected async resizeEdges(top: number, bottom: number, left: number, right: number): Promise<boolean> {
    const rows = this.rows() + top + bottom;
    const cols = this.cols() + left + right;
    if (rows === this.rows() && cols === this.cols() && !top && !left) return false;
    if (rows < 1 || cols < 1 || rows > MAX || cols > MAX) {
      this.toasts.show(`The grid must stay between 1 × 1 and ${MAX} × ${MAX}.`, 'error');
      return false;
    }
    if ((top || left) && this.totals().locked) {
      this.toasts.show('Rows and columns can only be added or removed at the top or left while no spot is occupied. Use the bottom and right edges instead.', 'error');
      return false;
    }
    const kept: [string, DCell][] = [];
    const lost: DCell[] = [];
    for (const [k, d] of Object.entries(this.cells())) {
      const [r, c] = parseKey(k);
      const nr = r + top, nc = c + left;
      if (nr < 0 || nc < 0 || nr >= rows || nc >= cols) lost.push(d);
      else kept.push([key(nr, nc), d]);
    }
    if (lost.some(d => d.status === 'OCCUPIED')) {
      this.toasts.show('That would remove an occupied spot. Wait until it is free, or shrink a different edge.', 'error');
      return false;
    }
    if (lost.length) {
      const spots = lost.filter(d => d.type === 'PARKING').length;
      const ok = await this.confirm.ask({
        title: 'Shrink the grid?',
        message: `${lost.length} cell${lost.length === 1 ? '' : 's'} on the removed edge will be deleted${spots ? `, including ${spots} parking spot${spots === 1 ? '' : 's'}` : ''}. You can undo this.`,
        confirmText: 'Shrink grid',
        tone: 'danger',
      });
      if (!ok) return false;
    }
    this.record();
    this.cells.set(Object.fromEntries(kept));
    this.rows.set(rows);
    this.cols.set(cols);
    const clampPos = ([r, c]: [number, number]): [number, number] => [Math.min(Math.max(r + top, 0), rows - 1), Math.min(Math.max(c + left, 0), cols - 1)];
    this.focus.set(clampPos(this.focus()));
    const sel = this.selected();
    this.selected.set(sel ? clampPos(sel) : null);
    return true;
  }

  protected async resizeFromInput(event: Event, which: 'rows' | 'cols'): Promise<void> {
    const input = event.target as HTMLInputElement;
    const value = Number(input.value);
    await (which === 'rows' ? this.resize(value, this.cols()) : this.resize(this.rows(), value));
    input.value = String(which === 'rows' ? this.rows() : this.cols()); // reflect clamping or a cancelled shrink
  }

  /** Replaces the layout with a template at the current size, keeping occupied spots and reusing existing spots with the same name. */
  protected async applyTemplate(): Promise<void> {
    const t = TEMPLATES.find(x => x.id === this.templateChoice());
    if (!t || !templateFits(t, this.rows(), this.cols())) {
      this.toasts.show(`That template needs a grid of at least ${t?.minRows} × ${t?.minCols}.`, 'error');
      return;
    }
    const ok = await this.confirm.ask({
      title: `Apply “${t.name}”?`,
      message: 'Everything on the canvas is replaced, except occupied spots. Spots that keep their name keep their history. Nothing is published until you click Publish, and you can undo.',
      confirmText: 'Apply template',
    });
    if (!ok) return;
    const current = this.cells();
    const locked = Object.entries(current).filter(([, d]) => d.status === 'OCCUPIED');
    const lockedKeys = new Set(locked.map(([k]) => k));
    const lockedNames = new Set(locked.map(([, d]) => d.label.trim().toUpperCase()));
    const reusable = new Map<string, string>();
    for (const d of Object.values(current)) {
      if (d.type === 'PARKING' && d.slotId && d.status !== 'OCCUPIED') reusable.set(d.label.trim().toUpperCase(), d.slotId);
    }
    const next: Record<string, DCell> = Object.fromEntries(locked);
    const pending: string[] = [];
    for (const cell of buildTemplate(t.id, this.rows(), this.cols())) {
      const k = key(cell.row, cell.col);
      if (lockedKeys.has(k)) continue;
      if (cell.type !== 'PARKING') { next[k] = { type: cell.type, label: '' }; continue; }
      const name = cell.label.toUpperCase();
      if (lockedNames.has(name)) { next[k] = { type: 'PARKING', label: '' }; pending.push(k); continue; }
      const slotId = reusable.get(name);
      reusable.delete(name);
      next[k] = { type: 'PARKING', label: cell.label, slotId };
    }
    // Spots whose template name belongs to an occupied spot get the next free name.
    for (const k of pending) next[k] = { ...next[k], label: this.computeNextName(next) };
    this.record();
    this.cells.set(next);
    this.selected.set(null);
  }

  /** Renames every free spot in reading order: each row with spots gets a letter (A-01, A-02 … B-01 …). */
  protected async renumber(): Promise<void> {
    const entries = Object.entries(this.cells())
      .filter(([, d]) => d.type === 'PARKING')
      .map(([k, d]) => ({ k, d, pos: parseKey(k) }))
      .sort((x, y) => x.pos[0] - y.pos[0] || x.pos[1] - y.pos[1]);
    if (!entries.length) {
      this.toasts.show('There are no parking spots to renumber yet.');
      return;
    }
    const ok = await this.confirm.ask({
      title: 'Renumber all spots?',
      message: 'Free spots are renamed row by row: A-01, A-02 … then B-01 … Occupied spots keep their names. Parking history stays attached to each spot.',
      confirmText: 'Renumber',
      icon: 'hash',
    });
    if (!ok) return;
    const taken = new Set(entries.filter(e => e.d.status === 'OCCUPIED').map(e => e.d.label.trim().toUpperCase()));
    const next = { ...this.cells() };
    let letterIndex = -1, lastRow = -1, n = 0;
    for (const e of entries) {
      if (e.pos[0] !== lastRow) { lastRow = e.pos[0]; letterIndex++; n = 0; }
      if (e.d.status === 'OCCUPIED') continue;
      let name: string;
      do name = `${rowLetter(letterIndex)}-${String(++n).padStart(2, '0')}`; while (taken.has(name.toUpperCase()));
      taken.add(name.toUpperCase());
      next[e.k] = { ...e.d, label: name };
    }
    this.record();
    this.cells.set(next);
  }

  protected onDocumentClick(event: Event): void {
    // Clicks inside a dialog that closed during the click (e.g. Cancel) arrive detached from the page: ignore them.
    if (!(event.target as Node).isConnected) return;
    if (this.sizeOpen() && !(event.target as HTMLElement).closest('.size-pop-wrap, .size-trigger, .cdk-overlay-container')) this.sizeOpen.set(false);
  }

  protected async clearAll(): Promise<void> {
    const removable = Object.values(this.cells()).filter(d => d.status !== 'OCCUPIED').length;
    if (!removable) return;
    const ok = await this.confirm.ask({
      title: 'Clear the whole layout?',
      message: 'Every cell except occupied spots is erased. Nothing is saved until you publish, and you can undo.',
      confirmText: 'Clear',
      tone: 'danger',
    });
    if (!ok) return;
    this.record();
    this.cells.update(cs => Object.fromEntries(Object.entries(cs).filter(([, d]) => d.status === 'OCCUPIED')));
    this.selected.set(null);
  }

  protected async revert(): Promise<void> {
    const ok = await this.confirm.ask({ title: 'Discard your changes?', message: 'The layout goes back to the published version.', confirmText: 'Discard', tone: 'danger' });
    if (!ok) return;
    this.record();
    this.restore(structuredClone(this.original()));
    this.selected.set(null);
  }

  protected async reloadDiscarding(): Promise<void> {
    if (this.dirty()) {
      const ok = await this.confirm.ask({ title: 'Reload the latest layout?', message: 'Your unpublished edits will be lost.', confirmText: 'Reload', tone: 'danger' });
      if (!ok) return;
    }
    await this.load();
  }

  // ----- Keyboard -----
  protected onGridKey(event: KeyboardEvent): void {
    let [r, c] = this.focus();
    switch (event.key) {
      case 'ArrowUp': r = Math.max(0, r - 1); break;
      case 'ArrowDown': r = Math.min(this.rows() - 1, r + 1); break;
      case 'ArrowLeft': c = Math.max(0, c - 1); break;
      case 'ArrowRight': c = Math.min(this.cols() - 1, c + 1); break;
      case 'Enter':
      case ' ':
        event.preventDefault();
        if (this.tool() === 'SELECT') this.selected.set([r, c]);
        else { this.stroke = { active: false, recorded: false }; this.paint(r, c); }
        return;
      case 'Delete':
      case 'Backspace':
        event.preventDefault();
        this.erase(r, c);
        return;
      default:
        return;
    }
    event.preventDefault();
    this.focus.set([r, c]);
    if (event.shiftKey && this.tool() !== 'SELECT') { this.stroke = { active: false, recorded: false }; this.paint(r, c); }
    queueMicrotask(() => this.host.nativeElement.querySelector<HTMLElement>(`#d-${r}-${c}`)?.focus());
  }

  protected onShortcut(event: KeyboardEvent): void {
    const target = event.target as HTMLElement;
    if (target.closest('input, textarea, select, .dialog')) return;
    const mod = event.ctrlKey || event.metaKey;
    if (mod && event.key.toLowerCase() === 'z' && !event.shiftKey) { event.preventDefault(); this.undo(); return; }
    if (mod && (event.key.toLowerCase() === 'y' || (event.key.toLowerCase() === 'z' && event.shiftKey))) { event.preventDefault(); this.redo(); return; }
    if (mod && event.key.toLowerCase() === 's') { event.preventDefault(); void this.save(); return; }
    if (!mod && !event.altKey && event.key.toLowerCase() === 'b') { this.mode.set(this.mode() === 'box' ? 'brush' : 'box'); return; }
    if (!mod && !event.altKey && /^[1-9]$/.test(event.key)) {
      const p = PALETTE[Number(event.key) - 1];
      if (p) this.tool.set(p.tool);
    }
  }

  // ----- Save -----
  protected async save(): Promise<void> {
    const id = this.store.id();
    if (!id || !this.dirty() || this.saving() || this.problems().length) return;
    const d = this.diff();
    if (d.removed) {
      const ok = await this.confirm.ask({
        title: `Remove ${d.removed} parking spot${d.removed === 1 ? '' : 's'}?`,
        message: 'Removed spots disappear from the map. Their past parking history stays in the activity log.',
        confirmText: 'Publish layout',
        tone: 'danger',
      });
      if (!ok) return;
    }
    const cells: LayoutCellInput[] = Object.entries(this.cells()).map(([k, cell]) => {
      const [row, col] = parseKey(k);
      return { row, col, type: cell.type, label: cell.label.trim() || null, slotId: cell.type === 'PARKING' ? (cell.slotId ?? null) : null };
    });
    this.saving.set(true);
    try {
      const res = await this.api.saveLayout(id, { rows: this.rows(), cols: this.cols(), layoutVersion: this.layoutVersion(), cells });
      const s = res.summary;
      const parts = [s.added && `${s.added} added`, s.removed && `${s.removed} removed`, s.renamed && `${s.renamed} renamed`, s.moved && `${s.moved} moved`].filter(Boolean);
      this.toasts.success(`Layout published${parts.length ? ` — spots ${parts.join(', ')}` : ''}.`);
      this.layoutVersion.set(res.layoutVersion);
      await Promise.all([this.load(), this.store.refresh()]);
    } catch (e) {
      const err = ApiError.from(e);
      if (err.code === 'LAYOUT_VERSION_CONFLICT') this.remoteChange.set(true);
      this.toasts.error(err);
      if (err.code === 'OCCUPIED_SLOT_IMMUTABLE') await this.refreshLocks();
    } finally {
      this.saving.set(false);
    }
  }

  /** Someone parked since the layout was loaded: pull fresh occupancy so those spots show as locked, keeping local edits. */
  private async refreshLocks(): Promise<void> {
    const id = this.store.id();
    if (!id) return;
    try {
      const res = await this.api.layout(id);
      const status = new Map(res.cells.filter(c => c.slotId).map(c => [c.slotId!, c.status]));
      this.cells.update(cs => Object.fromEntries(Object.entries(cs).map(([k, d]) => [k, d.slotId ? { ...d, status: status.get(d.slotId) } : d])));
      this.original.update(o => ({
        ...o,
        cells: Object.fromEntries(Object.entries(o.cells).map(([k, d]) => [k, d.slotId ? { ...d, status: status.get(d.slotId) } : d])),
      }));
    } catch {
      /* the error toast already explains the problem */
    }
  }
}
