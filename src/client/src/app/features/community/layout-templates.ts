import { CellType } from '../../core/models';

export type TemplateId = 'blank' | 'aisles' | 'basement' | 'street';

export interface TemplateCell {
  row: number;
  col: number;
  type: CellType;
  label: string;
}

export interface LayoutTemplate {
  id: TemplateId;
  name: string;
  description: string;
  minRows: number;
  minCols: number;
}

export const TEMPLATES: LayoutTemplate[] = [
  { id: 'blank', name: 'Blank canvas', description: 'Draw everything yourself.', minRows: 1, minCols: 1 },
  { id: 'aisles', name: 'Rows & aisles', description: 'Spot rows facing driving aisles, with a side lane and gates.', minRows: 3, minCols: 3 },
  { id: 'basement', name: 'Basement', description: 'Walled garage with aisles, pillars, entry and exit ramps.', minRows: 6, minCols: 6 },
  { id: 'street', name: 'Street parking', description: 'One road through the middle, spots along both kerbs.', minRows: 3, minCols: 2 },
];

export const SIZE_PRESETS: { label: string; rows: number; cols: number; hint: string }[] = [
  { label: 'Small', rows: 5, cols: 8, hint: 'A driveway or small building' },
  { label: 'Medium', rows: 8, cols: 12, hint: 'An apartment block' },
  { label: 'Large', rows: 14, cols: 20, hint: 'An office garage' },
  { label: 'Huge', rows: 24, cols: 32, hint: 'A multi-building complex' },
];

export const MAX_GRID = 50;

/** Spreadsheet-style row letters: A … Z, AA, AB … */
export function rowLetter(index: number): string {
  let s = '';
  let n = index + 1;
  while (n > 0) {
    const m = (n - 1) % 26;
    s = String.fromCharCode(65 + m) + s;
    n = Math.floor((n - 1) / 26);
  }
  return s;
}

export function templateFits(t: LayoutTemplate, rows: number, cols: number): boolean {
  return rows >= t.minRows && cols >= t.minCols;
}

/** Generates the cells of a template for the given grid size. Spot names are "A-01", "A-02", … per spot row. */
export function buildTemplate(id: TemplateId, rows: number, cols: number): TemplateCell[] {
  const cells = new Map<string, TemplateCell>();
  const set = (row: number, col: number, type: CellType) => {
    if (row < 0 || col < 0 || row >= rows || col >= cols) return;
    cells.set(`${row},${col}`, { row, col, type, label: '' });
  };

  switch (id) {
    case 'blank':
      return [];

    case 'street': {
      const road = Math.floor(rows / 2);
      for (let c = 0; c < cols; c++) set(road, c, 'ROAD');
      for (let c = 0; c < cols; c++) {
        set(road - 1, c, 'PARKING');
        set(road + 1, c, 'PARKING');
      }
      set(road, 0, 'ENTRY_GATE');
      if (cols > 1) set(road, cols - 1, 'EXIT_GATE');
      break;
    }

    case 'aisles': {
      // Column 0 is a lane connecting every aisle; rows cycle spots / aisle / spots.
      for (let r = 0; r < rows; r++) set(r, 0, 'ROAD');
      for (let r = 0; r < rows; r++) {
        const isAisle = r % 3 === 1;
        for (let c = 1; c < cols; c++) set(r, c, isAisle ? 'ROAD' : 'PARKING');
      }
      // A spot row at the very bottom with no aisle next to it is unreachable: make it an aisle.
      if (rows % 3 === 1 && rows > 1) for (let c = 1; c < cols; c++) set(rows - 1, c, 'ROAD');
      set(0, 0, 'ENTRY_GATE');
      set(rows - 1, 0, 'EXIT_GATE');
      break;
    }

    case 'basement': {
      // Outer walls, inner layout like "aisles" with pillars every 4th spot.
      for (let r = 0; r < rows; r++) { set(r, 0, 'WALL'); set(r, cols - 1, 'WALL'); }
      for (let c = 0; c < cols; c++) { set(0, c, 'WALL'); set(rows - 1, c, 'WALL'); }
      const top = 1, bottom = rows - 2, left = 1, right = cols - 2;
      for (let r = top; r <= bottom; r++) set(r, left, 'ROAD');
      for (let r = top; r <= bottom; r++) {
        const local = r - top;
        const isAisle = local % 3 === 1;
        for (let c = left + 1; c <= right; c++) {
          if (isAisle) set(r, c, 'ROAD');
          else set(r, c, (c - left) % 5 === 0 ? 'PILLAR' : 'PARKING');
        }
      }
      if ((bottom - top + 1) % 3 === 1) for (let c = left + 1; c <= right; c++) set(bottom, c, 'ROAD');
      set(1, 0, 'ENTRY_GATE');
      set(rows - 2, 0, 'EXIT_GATE');
      break;
    }
  }

  // Name spots row by row: each row that has spots gets the next letter.
  let letter = 0;
  for (let r = 0; r < rows; r++) {
    let n = 0;
    for (let c = 0; c < cols; c++) {
      const cell = cells.get(`${r},${c}`);
      if (cell?.type !== 'PARKING') continue;
      cell.label = `${rowLetter(letter)}-${String(++n).padStart(2, '0')}`;
    }
    if (n) letter++;
  }
  return [...cells.values()];
}

export function countSpots(cells: TemplateCell[]): number {
  return cells.filter(c => c.type === 'PARKING').length;
}
