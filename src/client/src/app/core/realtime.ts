import { Injectable, effect, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { Auth } from './auth';
import { RealtimeEvent } from './models';

export type ConnectionStatus = 'offline' | 'connecting' | 'connected' | 'reconnecting';

/**
 * One SignalR connection per signed-in browser tab.
 * - Exponential backoff with jitter, capped at 30 s, retried forever while signed in.
 * - Community subscriptions are re-established after every reconnect, and `resynced`
 *   tells stores to refetch their authoritative HTTP snapshot (events may have been missed).
 */
@Injectable({ providedIn: 'root' })
export class Realtime {
  private readonly auth = inject(Auth);
  private connection: HubConnection | null = null;
  private starting: Promise<void> | null = null;
  private readonly subscriptions = new Map<string, number>(); // communityId -> ref count

  readonly status = signal<ConnectionStatus>('offline');
  readonly events = new Subject<RealtimeEvent>();
  /** Emits a community id after its subscription was restored following a reconnect. */
  readonly resynced = new Subject<string>();

  constructor() {
    effect(() => {
      if (this.auth.signedIn()) void this.ensureStarted();
      else void this.stop();
    });
  }

  private build(): HubConnection {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/parking', { withCredentials: true })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: ctx => {
          const base = Math.min(30_000, 500 * 2 ** Math.min(ctx.previousRetryCount, 6));
          return base / 2 + Math.random() * (base / 2);
        },
      })
      .configureLogging(LogLevel.Warning)
      .build();

    connection.on('Event', (evt: RealtimeEvent) => {
      if (evt.type === 'SESSION_REVOKED') {
        this.auth.sessionEnded();
        return;
      }
      this.events.next(evt);
    });
    connection.onreconnecting(() => this.status.set('reconnecting'));
    connection.onreconnected(async () => {
      this.status.set('connected');
      for (const id of this.subscriptions.keys()) {
        try {
          await connection.invoke('Subscribe', id);
          this.resynced.next(id);
        } catch {
          this.events.next({ id: crypto.randomUUID(), type: 'ACCESS_REVOKED', communityId: id, timestamp: new Date().toISOString() });
        }
      }
    });
    connection.onclose(() => {
      this.status.set('offline');
      // Automatic reconnect gave up (or the server closed us). Try again later while signed in.
      if (this.auth.signedIn()) setTimeout(() => void this.ensureStarted(true), 5_000);
    });
    return connection;
  }

  private ensureStarted(force = false): Promise<void> {
    if (this.connection?.state === HubConnectionState.Connected && !force) return Promise.resolve();
    if (this.starting) return this.starting;
    this.connection ??= this.build();
    const connection = this.connection;
    this.status.set('connecting');
    this.starting = (async () => {
      for (let attempt = 0; this.auth.signedIn() && connection.state === HubConnectionState.Disconnected; attempt++) {
        try {
          await connection.start();
          this.status.set('connected');
          for (const id of this.subscriptions.keys()) {
            await connection.invoke('Subscribe', id).then(() => this.resynced.next(id)).catch(() => undefined);
          }
        } catch {
          this.status.set('reconnecting');
          await new Promise(r => setTimeout(r, Math.min(30_000, 1000 * 2 ** attempt)));
        }
      }
    })().finally(() => (this.starting = null));
    return this.starting;
  }

  private async stop(): Promise<void> {
    this.subscriptions.clear();
    const connection = this.connection;
    this.connection = null;
    this.status.set('offline');
    if (connection) await connection.stop().catch(() => undefined);
  }

  /** Subscribes to a community. Resolves with the server's current map version. Rejects when access is denied. */
  async subscribe(communityId: string): Promise<number | null> {
    this.subscriptions.set(communityId, (this.subscriptions.get(communityId) ?? 0) + 1);
    await this.ensureStarted();
    if (this.connection?.state !== HubConnectionState.Connected) return null;
    return this.connection.invoke<number>('Subscribe', communityId);
  }

  async unsubscribe(communityId: string): Promise<void> {
    const count = (this.subscriptions.get(communityId) ?? 1) - 1;
    if (count > 0) {
      this.subscriptions.set(communityId, count);
      return;
    }
    this.subscriptions.delete(communityId);
    if (this.connection?.state === HubConnectionState.Connected) {
      await this.connection.invoke('Unsubscribe', communityId).catch(() => undefined);
    }
  }
}
