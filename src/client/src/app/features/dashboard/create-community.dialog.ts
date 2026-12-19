import { DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, ApiError } from '../../core/api';
import { CommunityDetail, JoinPolicy } from '../../core/models';
import { Toasts } from '../../core/ui';
import { Icon } from '../../shared/icon';
import { MAX_GRID, SIZE_PRESETS, TEMPLATES, TemplateId, buildTemplate, countSpots, templateFits } from '../community/layout-templates';

@Component({
  selector: 'np-create-community',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, Icon],
  template: `
    <form class="dialog wide create" [formGroup]="form" (ngSubmit)="submit()" novalidate aria-labelledby="create-title">
      <button class="btn ghost icon-only sm dialog-close" type="button" (click)="ref.close()" aria-label="Close"><np-icon name="x" /></button>
      <span class="eyebrow">A new shared space · step {{ step() }} of 2</span>
      <h2 id="create-title">{{ step() === 1 ? 'Create a community' : 'Set up the parking grid' }}</h2>

      @if (step() === 1) {
        <p class="muted">You will be its owner. A private share code is generated so neighbours can find it.</p>
        <div class="stack">
          <div class="field">
            <label for="c-name">Community name</label>
            <input id="c-name" class="input" formControlName="name" placeholder="Lakeview Apartments" maxlength="100" />
            @if (err('name'); as e) { <span class="error">{{ e }}</span> }
          </div>
          <div class="field">
            <label for="c-desc">Short description <span class="muted">(visible in search)</span></label>
            <textarea id="c-desc" class="textarea" formControlName="description" rows="2" maxlength="500" placeholder="Basement parking for residents of building B"></textarea>
          </div>
          <div class="field">
            <label for="c-address">Private address <span class="muted">(members only)</span></label>
            <input id="c-address" class="input" formControlName="address" maxlength="200" placeholder="Road 12, Dhanmondi" />
          </div>
          <fieldset class="field policy">
            <legend class="label">Who can join?</legend>
            <div class="templates">
              <label class="template" [class.active]="form.controls.joinPolicy.value === 'APPROVAL'">
                <input type="radio" class="sr-only" formControlName="joinPolicy" value="APPROVAL" />
                <strong><np-icon name="lock" [size]="14" /> Approval needed</strong>
                <small>Residents ask to join; an admin approves them.</small>
              </label>
              <label class="template" [class.active]="form.controls.joinPolicy.value === 'OPEN'">
                <input type="radio" class="sr-only" formControlName="joinPolicy" value="OPEN" />
                <strong><np-icon name="users" [size]="14" /> Open to everyone</strong>
                <small>Anyone who finds it joins instantly, e.g. a free public lot.</small>
              </label>
            </div>
          </fieldset>
        </div>
      } @else {
        <div class="grid-setup">
          <div class="stack">
            <div>
              <span class="label">Size</span>
              <div class="presets" role="radiogroup" aria-label="Grid size presets">
                @for (p of presets; track p.label) {
                  <button type="button" role="radio" class="preset" [class.active]="rows() === p.rows && cols() === p.cols"
                          [attr.aria-checked]="rows() === p.rows && cols() === p.cols" (click)="setSize(p.rows, p.cols)">
                    <strong>{{ p.label }}</strong><span>{{ p.rows }} × {{ p.cols }}</span><small>{{ p.hint }}</small>
                  </button>
                }
              </div>
            </div>

            <div class="dims">
              <div class="field">
                <label for="c-rows">Rows</label>
                <div class="stepper">
                  <button class="btn outline icon-only sm" type="button" aria-label="Fewer rows" (click)="setSize(rows() - 1, cols())" [disabled]="rows() <= 1"><np-icon name="minus" /></button>
                  <input id="c-rows" class="input" type="number" min="1" [max]="max" [value]="rows()" (input)="setSize(+$any($event.target).value, cols())" />
                  <button class="btn outline icon-only sm" type="button" aria-label="More rows" (click)="setSize(rows() + 1, cols())" [disabled]="rows() >= max"><np-icon name="plus" /></button>
                </div>
              </div>
              <span class="times" aria-hidden="true">×</span>
              <div class="field">
                <label for="c-cols">Columns</label>
                <div class="stepper">
                  <button class="btn outline icon-only sm" type="button" aria-label="Fewer columns" (click)="setSize(rows(), cols() - 1)" [disabled]="cols() <= 1"><np-icon name="minus" /></button>
                  <input id="c-cols" class="input" type="number" min="1" [max]="max" [value]="cols()" (input)="setSize(rows(), +$any($event.target).value)" />
                  <button class="btn outline icon-only sm" type="button" aria-label="More columns" (click)="setSize(rows(), cols() + 1)" [disabled]="cols() >= max"><np-icon name="plus" /></button>
                </div>
              </div>
            </div>
            <p class="hint muted">Up to {{ max }} × {{ max }}. You can still resize from any edge later in the designer.</p>

            <div>
              <span class="label">Starting layout</span>
              <div class="templates" role="radiogroup" aria-label="Starting layout">
                @for (t of templates; track t.id) {
                  <button type="button" role="radio" class="template" [class.active]="template() === t.id" [attr.aria-checked]="template() === t.id"
                          [disabled]="!fits(t.id)" (click)="template.set(t.id)">
                    <strong>{{ t.name }}</strong>
                    <small>{{ fits(t.id) ? t.description : 'Needs at least ' + t.minRows + ' × ' + t.minCols + '.' }}</small>
                  </button>
                }
              </div>
            </div>
          </div>

          <figure class="preview" aria-label="Layout preview">
            <div class="mini" [style.grid-template-columns]="'repeat(' + cols() + ', ' + miniCell() + 'px)'" [style.--m]="miniCell() + 'px'">
              @for (cell of previewCells(); track $index) {
                <i [class]="'m-' + cell"></i>
              }
            </div>
            <figcaption>
              <strong>{{ rows() }} × {{ cols() }}</strong> · {{ rows() * cols() }} cells
              @if (spotCount()) { · <span class="ok">{{ spotCount() }} spots</span> }
            </figcaption>
          </figure>
        </div>
      }

      @if (error()) { <div class="banner danger" role="alert"><np-icon name="alert" /><p>{{ error() }}</p></div> }

      <div class="dialog-actions">
        @if (step() === 1) {
          <button class="btn outline" type="button" (click)="ref.close()">Cancel</button>
          <button class="btn primary" type="button" (click)="next()">Next: parking grid <np-icon name="chevronRight" [size]="16" /></button>
        } @else {
          <button class="btn outline" type="button" (click)="step.set(1)" [disabled]="busy()"><np-icon name="chevronLeft" [size]="16" /> Back</button>
          <button class="btn primary" type="submit" [disabled]="busy()">
            @if (busy()) { <span class="spinner"></span> } Create community
          </button>
        }
      </div>
    </form>
  `,
  styles: `
    .create { width: min(880px, calc(100vw - 2rem)); }
    .grid-setup { display: grid; grid-template-columns: minmax(0, 1.1fr) minmax(0, 1fr); gap: 1.5rem; align-items: start; margin-top: 1rem; }
    .label { display: block; margin-bottom: .45rem; }
    .presets { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: .5rem; }
    .preset, .template {
      display: grid; gap: .1rem; text-align: left; padding: .6rem .7rem; border-radius: 12px;
      border: 1px solid var(--line-strong); background: var(--surface); color: var(--ink); font: inherit;
    }
    .preset span { font-family: var(--font-mono); font-size: .8rem; }
    .preset small, .template small { color: var(--muted); font-size: .72rem; line-height: 1.3; }
    .preset:hover:not(:disabled), .template:hover:not(:disabled) { border-color: var(--green); }
    .preset.active, .template.active { border-color: var(--green); background: var(--green-soft); box-shadow: 0 0 0 1px var(--green) inset; }
    .template:disabled { opacity: .5; cursor: not-allowed; }
    .templates { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .5rem; }
    .dims { display: flex; align-items: end; gap: .6rem; }
    .times { padding-bottom: .5rem; color: var(--muted); font-size: 1.2rem; }
    .stepper { display: flex; align-items: center; gap: .3rem; }
    .stepper .input { width: 4.2rem; text-align: center; min-height: 34px; padding: .3rem; }
    .hint { font-size: .8rem; margin: 0; }
    .policy { border: 0; padding: 0; margin: 0; }
    .policy .template { cursor: pointer; }
    .policy .template:focus-within { box-shadow: var(--focus); }
    .policy strong { display: inline-flex; align-items: center; gap: .35rem; }
    .preview { margin: 0; position: sticky; top: 0; display: grid; gap: .6rem; justify-items: center; padding: 1rem; border-radius: var(--radius); background: var(--paper-2); border: 1px solid var(--line); }
    .mini { display: grid; gap: 1px; }
    .mini i { width: var(--m); height: var(--m); border-radius: 2px; background: color-mix(in srgb, var(--empty) 80%, var(--line)); }
    .mini .m-PARKING { background: var(--green); opacity: .7; }
    .mini .m-ROAD { background: var(--road); }
    .mini .m-WALL, .mini .m-PILLAR { background: var(--structure); }
    .mini .m-ENTRY_GATE, .mini .m-EXIT_GATE { background: var(--gate); }
    figcaption { font-size: .82rem; color: var(--muted); }
    figcaption .ok { color: var(--green-ink); font-weight: 700; }
    @media (max-width: 760px) {
      .grid-setup { grid-template-columns: 1fr; }
      .presets { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .preview { position: static; }
    }
  `,
})
export class CreateCommunityDialog {
  protected readonly ref = inject<DialogRef<CommunityDetail>>(DialogRef);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  protected readonly presets = SIZE_PRESETS;
  protected readonly templates = TEMPLATES;
  protected readonly max = MAX_GRID;

  protected readonly step = signal<1 | 2>(1);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly serverErrors = signal<Record<string, string[]>>({});

  protected readonly rows = signal(8);
  protected readonly cols = signal(12);
  protected readonly template = signal<TemplateId>('aisles');

  protected readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    description: [''],
    address: [''],
    joinPolicy: ['APPROVAL' as JoinPolicy],
  });

  private readonly generated = computed(() => buildTemplate(this.fits(this.template()) ? this.template() : 'blank', this.rows(), this.cols()));
  protected readonly spotCount = computed(() => countSpots(this.generated()));
  protected readonly miniCell = computed(() => Math.max(3, Math.min(18, Math.floor(300 / Math.max(this.rows(), this.cols())))));
  protected readonly previewCells = computed(() => {
    const types: string[] = new Array(this.rows() * this.cols()).fill('EMPTY');
    for (const c of this.generated()) types[c.row * this.cols() + c.col] = c.type;
    return types;
  });

  protected fits(id: TemplateId): boolean {
    const t = TEMPLATES.find(x => x.id === id)!;
    return templateFits(t, this.rows(), this.cols());
  }

  protected setSize(rows: number, cols: number): void {
    const clamp = (n: number) => Math.min(MAX_GRID, Math.max(1, Math.round(Number.isFinite(n) ? n : 1)));
    this.rows.set(clamp(rows));
    this.cols.set(clamp(cols));
  }

  protected err(name: string): string | null {
    const server = this.serverErrors()[name]?.[0];
    if (server) return server;
    const c = this.form.get(name);
    return c?.touched && c.invalid ? 'Enter at least 2 characters.' : null;
  }

  protected next(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Give the community a name of at least 2 characters.');
      return;
    }
    this.error.set(null);
    this.step.set(2);
  }

  protected async submit(): Promise<void> {
    if (this.step() === 1) return this.next();
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const v = this.form.getRawValue();
      const { community } = await this.api.createCommunity({
        name: v.name,
        description: v.description || undefined,
        address: v.address || undefined,
        joinPolicy: v.joinPolicy,
        gridRows: this.rows(),
        gridCols: this.cols(),
      });
      const cells = this.generated();
      if (cells.length) {
        try {
          await this.api.saveLayout(community.id, {
            rows: this.rows(),
            cols: this.cols(),
            layoutVersion: community.layoutVersion,
            cells: cells.map(c => ({ row: c.row, col: c.col, type: c.type, label: c.label || null, slotId: null })),
          });
        } catch (e) {
          // The community exists; the owner can still draw the layout by hand.
          this.toasts.error(e);
        }
      }
      this.ref.close(community);
    } catch (e) {
      const err = ApiError.from(e);
      this.serverErrors.set(err.fieldErrors);
      if (err.fieldErrors['name']) this.step.set(1);
      this.error.set(err.message);
    } finally {
      this.busy.set(false);
    }
  }
}
