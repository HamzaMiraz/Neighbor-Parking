import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api';
import { Member } from '../../core/models';
import { initials } from '../../core/ui';
import { Icon } from '../../shared/icon';

export interface AssignMemberData {
  communityId: string;
  slotLabel: string;
}

/** Administrator override: choose an approved member who is not parked, to check them into a spot. */
@Component({
  selector: 'np-assign-member',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    <div class="dialog" role="dialog" aria-modal="true" aria-labelledby="assign-title">
      <button class="btn ghost icon-only sm dialog-close" type="button" (click)="ref.close()" aria-label="Close"><np-icon name="x" /></button>
      <span class="eyebrow">Administrator override</span>
      <h2 id="assign-title">Assign {{ data.slotLabel }} to a member</h2>
      <p class="muted">Use this when someone parked without checking in. Members already parked here are not listed.</p>
      <div class="field">
        <label for="assign-filter">Search members</label>
        <input id="assign-filter" class="input" [ngModel]="filter()" (ngModelChange)="filter.set($event)" placeholder="Name, vehicle or plate" autocomplete="off" />
      </div>
      <div class="pick-list" role="listbox" aria-label="Members" tabindex="-1">
        @if (loading()) {
          <div class="loading-block" style="min-height: 120px"><span class="spinner"></span></div>
        } @else {
          @for (m of visible(); track m.userId) {
            <button type="button" role="option" class="pick" [class.active]="selected()?.userId === m.userId" [attr.aria-selected]="selected()?.userId === m.userId" (click)="selected.set(m)">
              <span class="avatar sm">{{ initials(m.fullName) }}</span>
              <span class="pick-text"><strong>{{ m.fullName }}</strong><small>{{ m.vehicleName }} · <span class="mono">{{ m.licensePlate }}</span></small></span>
              @if (selected()?.userId === m.userId) { <np-icon name="check" /> }
            </button>
          } @empty {
            <p class="muted center" style="padding: 1.5rem">No available members match.</p>
          }
        }
      </div>
      <div class="dialog-actions">
        <button class="btn outline" type="button" (click)="ref.close()">Cancel</button>
        <button class="btn primary" type="button" [disabled]="!selected()" (click)="ref.close(selected()!)">
          Check {{ selected()?.fullName ?? 'member' }} in
        </button>
      </div>
    </div>
  `,
  styles: `
    .pick-list { margin-top: 1rem; max-height: 320px; overflow: auto; border: 1px solid var(--line); border-radius: var(--radius); }
    .pick { display: flex; align-items: center; gap: .75rem; width: 100%; padding: .7rem .9rem; border: 0; border-bottom: 1px solid var(--line); background: none; text-align: left; }
    .pick:last-child { border-bottom: 0; }
    .pick:hover { background: var(--surface-2); }
    .pick.active { background: var(--green-soft); }
    .pick-text { flex: 1; display: grid; }
    .pick-text small { color: var(--muted); }
  `,
})
export class AssignMemberDialog {
  protected readonly ref = inject<DialogRef<Member>>(DialogRef);
  protected readonly data = inject<AssignMemberData>(DIALOG_DATA);
  private readonly api = inject(Api);
  protected readonly initials = initials;
  protected readonly members = signal<Member[]>([]);
  protected readonly loading = signal(true);
  protected readonly filter = signal('');
  protected readonly selected = signal<Member | null>(null);
  protected readonly visible = computed(() => {
    const q = this.filter().trim().toLowerCase();
    return this.members()
      .filter(m => !m.activeSlot)
      .filter(m => !q || [m.fullName, m.vehicleName, m.licensePlate ?? ''].some(v => v.toLowerCase().includes(q)));
  });

  constructor() {
    void this.api.members(this.data.communityId).then(r => this.members.set(r.members)).finally(() => this.loading.set(false));
  }
}
