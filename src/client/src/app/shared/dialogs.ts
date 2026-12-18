import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, Injectable, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Dialogs } from '../core/ui';
import { Icon } from './icon';

export interface ConfirmOptions {
  title: string;
  message?: string;
  details?: { label: string; value: string }[];
  confirmText?: string;
  cancelText?: string;
  tone?: 'primary' | 'danger' | 'success';
  icon?: string;
  /** When set, the user must type this exact text to enable the confirm button. */
  typeToConfirm?: string;
  /** When set, an optional free-text reason field is shown and returned. */
  reasonLabel?: string;
}

export interface ConfirmResult {
  confirmed: true;
  reason?: string;
}

@Component({
  selector: 'np-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    <div class="dialog" role="alertdialog" aria-modal="true" [attr.aria-labelledby]="'confirm-title'" [attr.aria-describedby]="o.message ? 'confirm-msg' : null">
      <button class="btn ghost icon-only sm dialog-close" type="button" (click)="ref.close()" aria-label="Close"><np-icon name="x" /></button>
      @if (o.icon) {
        <div class="confirm-icon" [class]="'confirm-icon ' + (o.tone ?? 'primary')"><np-icon [name]="o.icon" [size]="22" /></div>
      }
      <h2 id="confirm-title">{{ o.title }}</h2>
      @if (o.message) { <p id="confirm-msg" class="muted">{{ o.message }}</p> }
      @if (o.details?.length) {
        <dl class="kv card" style="margin: 1rem 0">
          @for (d of o.details; track d.label) { <dt>{{ d.label }}</dt><dd>{{ d.value }}</dd> }
        </dl>
      }
      @if (o.reasonLabel) {
        <div class="field">
          <label for="confirm-reason">{{ o.reasonLabel }} <span class="muted">(optional)</span></label>
          <textarea id="confirm-reason" class="textarea" maxlength="300" [(ngModel)]="reason" rows="2"></textarea>
        </div>
      }
      @if (o.typeToConfirm) {
        <div class="field" style="margin-top: 1rem">
          <label for="confirm-type">Type <strong>{{ o.typeToConfirm }}</strong> to confirm</label>
          <input id="confirm-type" class="input" [ngModel]="typed()" (ngModelChange)="typed.set($event)" autocomplete="off" />
        </div>
      }
      <div class="dialog-actions">
        <button class="btn outline" type="button" (click)="ref.close()">{{ o.cancelText ?? 'Cancel' }}</button>
        <button class="btn" type="button" [class]="'btn ' + (o.tone ?? 'primary')"
                [disabled]="!!o.typeToConfirm && typed() !== o.typeToConfirm" (click)="confirm()" cdkFocusInitial>
          {{ o.confirmText ?? 'Confirm' }}
        </button>
      </div>
    </div>
  `,
  styles: `
    .confirm-icon { display: grid; place-items: center; width: 48px; height: 48px; border-radius: 50%; margin-bottom: 1rem; }
    .confirm-icon.primary { background: var(--paper-2); color: var(--navy); }
    .confirm-icon.success { background: var(--green-soft); color: var(--green-ink); }
    .confirm-icon.danger { background: var(--red-soft); color: var(--red-ink); }
  `,
})
export class ConfirmDialog {
  protected readonly ref = inject<DialogRef<ConfirmResult>>(DialogRef);
  protected readonly o = inject<ConfirmOptions>(DIALOG_DATA);
  protected readonly typed = signal('');
  protected reason = '';

  confirm(): void {
    this.ref.close({ confirmed: true, reason: this.reason.trim() || undefined });
  }
}

@Injectable({ providedIn: 'root' })
export class Confirm {
  private readonly dialogs = inject(Dialogs);

  /** Resolves with the result when confirmed, or undefined when dismissed. */
  ask(options: ConfirmOptions): Promise<ConfirmResult | undefined> {
    return this.dialogs.open<ConfirmResult, ConfirmOptions>(ConfirmDialog, options);
  }
}
