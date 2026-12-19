import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Cell, CellType, vehicleIcon, vehicleTypeLabel } from '../../core/models';
import { Icon } from '../../shared/icon';

export const CELL_META: Record<CellType, { label: string; icon: string | null }> = {
  EMPTY: { label: 'Empty', icon: null },
  PARKING: { label: 'Parking spot', icon: 'car' },
  ROAD: { label: 'Road', icon: null },
  ENTRY_GATE: { label: 'Entry gate', icon: 'enter' },
  EXIT_GATE: { label: 'Exit gate', icon: 'exit' },
  WALL: { label: 'Wall', icon: null },
  PILLAR: { label: 'Pillar', icon: 'pillar' },
  NO_PARKING: { label: 'No parking', icon: 'noParking' },
};

/** Visual content of one grid cell (shared by the live map and the designer). Status is shown by icon and text, not colour alone. */
@Component({
  selector: 'np-cell-content',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `
    @if (occupied()) {
      <np-icon class="pcell-icon pcell-vehicle" [name]="icon()!" [stroke]="1.7" [attr.title]="vehicleLabel()" />
      @if (text()) { <span class="pcell-label">{{ text() }}</span> }
    } @else {
      @if (icon(); as i) { <np-icon class="pcell-icon" [name]="i" /> }
      @if (text()) { <span class="pcell-label">{{ text() }}</span> }
      @if (cell().type === 'PARKING' && showStatus()) { <span class="pcell-status">Free</span> }
    }
  `,
  styles: `
    :host ::ng-deep .pcell-vehicle { width: calc(var(--cell) * .46); height: calc(var(--cell) * .46); opacity: 1; }
    :host ::ng-deep .pcell-vehicle svg { width: 100%; height: 100%; }
    :host ::ng-deep .pcell-status { font-size: .78em; font-weight: 700; opacity: .8; text-transform: uppercase; letter-spacing: .04em; }
  `,
})
export class CellContent {
  readonly cell = input.required<Cell>();
  readonly showStatus = input(true);
  protected readonly occupied = computed(() => this.cell().type === 'PARKING' && this.cell().status === 'OCCUPIED');
  protected readonly vehicleLabel = computed(() => vehicleTypeLabel(this.cell().occupant?.vehicleType));
  protected readonly icon = computed(() => {
    const c = this.cell();
    if (c.type === 'PARKING') return c.status === 'OCCUPIED' ? vehicleIcon(c.occupant?.vehicleType) : null;
    return CELL_META[c.type].icon;
  });
  protected readonly text = computed(() => {
    const c = this.cell();
    if (c.type === 'PARKING') return c.label ?? '';
    if (c.type === 'ROAD' || c.type === 'WALL' || c.type === 'EMPTY') return c.label ?? '';
    return c.label || CELL_META[c.type].label;
  });
}

export function describeCell(c: Cell): string {
  if (c.type === 'PARKING') {
    if (c.status === 'OCCUPIED') {
      const o = c.occupant;
      return `Spot ${c.label}, occupied${o ? ` by ${o.isMe ? 'you' : o.fullName} (${vehicleTypeLabel(o.vehicleType).toLowerCase()})` : ''}`;
    }
    return `Spot ${c.label}, available`;
  }
  const meta = CELL_META[c.type].label;
  return c.label ? `${meta}: ${c.label}` : meta;
}
