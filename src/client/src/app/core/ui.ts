import { LiveAnnouncer } from '@angular/cdk/a11y';
import { Dialog, DialogConfig, DialogRef } from '@angular/cdk/dialog';
import { ComponentType } from '@angular/cdk/portal';
import { DestroyRef, Injectable, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiError } from './api';

export interface Toast {
  id: number;
  kind: 'info' | 'success' | 'error';
  message: string;
}

@Injectable({ providedIn: 'root' })
export class Toasts {
  private readonly announcer = inject(LiveAnnouncer);
  private nextId = 1;
  readonly items = signal<Toast[]>([]);

  show(message: string, kind: Toast['kind'] = 'info', ms = 4500): void {
    const toast = { id: this.nextId++, kind, message };
    this.items.update(list => [...list.slice(-3), toast]);
    void this.announcer.announce(message, kind === 'error' ? 'assertive' : 'polite');
    setTimeout(() => this.dismiss(toast.id), ms);
  }
  success = (message: string) => this.show(message, 'success');
  error(error: unknown): void {
    this.show(ApiError.from(error).message, 'error', 7000);
  }
  dismiss(id: number): void {
    this.items.update(list => list.filter(t => t.id !== id));
  }
}

export type ThemePreference = 'light' | 'dark' | 'system';

@Injectable({ providedIn: 'root' })
export class Theme {
  readonly preference = signal<ThemePreference>((localStorage.getItem('np-theme') as ThemePreference) ?? 'system');
  private readonly media = window.matchMedia('(prefers-color-scheme: dark)');
  readonly systemDark = signal(this.media.matches);

  constructor() {
    this.media.addEventListener('change', e => this.systemDark.set(e.matches));
    effect(() => {
      const pref = this.preference();
      const dark = pref === 'dark' || (pref === 'system' && this.systemDark());
      document.documentElement.dataset['theme'] = dark ? 'dark' : 'light';
      localStorage.setItem('np-theme', pref);
    });
  }

  isDark(): boolean {
    return document.documentElement.dataset['theme'] === 'dark';
  }
  toggle(): void {
    this.preference.set(this.isDark() ? 'light' : 'dark');
  }
}

/** A shared ticking clock so relative times ("12 min") refresh without timers in every component. */
@Injectable({ providedIn: 'root' })
export class Clock {
  readonly now = signal(Date.now());
  constructor() {
    setInterval(() => this.now.set(Date.now()), 30_000);
  }
}

@Injectable({ providedIn: 'root' })
export class Dialogs {
  private readonly dialog = inject(Dialog);

  open<R, D = unknown, C = unknown>(component: ComponentType<C>, data?: D, config?: Partial<DialogConfig<D, DialogRef<R, C>>>): Promise<R | undefined> {
    const ref = this.dialog.open<R, D, C>(component, {
      data,
      backdropClass: 'np-backdrop',
      panelClass: 'np-dialog-panel',
      autoFocus: 'first-tabbable',
      restoreFocus: true,
      ...config,
    });
    return firstValueFrom(ref.closed);
  }
}

export function initials(name: string | null | undefined): string {
  return (name ?? '?').trim().split(/\s+/).slice(0, 2).map(p => p[0] ?? '').join('').toUpperCase() || '?';
}

export function formatDuration(fromIso: string, now = Date.now()): string {
  const minutes = Math.max(0, Math.floor((now - new Date(fromIso).getTime()) / 60000));
  if (minutes < 1) return 'just now';
  if (minutes < 60) return `${minutes} min`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours} h ${minutes % 60} min`;
  const days = Math.floor(hours / 24);
  return `${days} d ${hours % 24} h`;
}

export function formatDateTime(iso: string | undefined | null): string {
  if (!iso) return '';
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso));
}

export function formatRelative(iso: string, now = Date.now()): string {
  const seconds = Math.round((new Date(iso).getTime() - now) / 1000);
  const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' });
  const abs = Math.abs(seconds);
  if (abs < 60) return rtf.format(seconds, 'second');
  if (abs < 3600) return rtf.format(Math.round(seconds / 60), 'minute');
  if (abs < 86400) return rtf.format(Math.round(seconds / 3600), 'hour');
  if (abs < 86400 * 30) return rtf.format(Math.round(seconds / 86400), 'day');
  return formatDateTime(iso);
}

/** Runs an async action while a busy signal is set, preventing double submission. */
export async function withBusy<T>(busy: { set(v: boolean): void; (): boolean }, action: () => Promise<T>): Promise<T | undefined> {
  if (busy()) return undefined;
  busy.set(true);
  try {
    return await action();
  } finally {
    busy.set(false);
  }
}

export function onDestroy(fn: () => void): void {
  inject(DestroyRef).onDestroy(fn);
}
