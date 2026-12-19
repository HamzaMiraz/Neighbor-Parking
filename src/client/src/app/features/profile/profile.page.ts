import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, ApiError } from '../../core/api';
import { Auth } from '../../core/auth';
import { SessionInfo, VEHICLE_TYPES, VehicleType } from '../../core/models';
import { Clock, Theme, ThemePreference, Toasts, formatDateTime, formatRelative, initials } from '../../core/ui';
import { Confirm } from '../../shared/dialogs';
import { Icon } from '../../shared/icon';

function deviceName(ua?: string): string {
  if (!ua) return 'Unknown device';
  const browser = /Edg\//.test(ua) ? 'Edge' : /OPR\//.test(ua) ? 'Opera' : /Firefox\//.test(ua) ? 'Firefox' : /Chrome\//.test(ua) ? 'Chrome' : /Safari\//.test(ua) ? 'Safari' : 'Browser';
  const os = /Windows/.test(ua) ? 'Windows' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Mac OS X/.test(ua) ? 'macOS' : /Linux/.test(ua) ? 'Linux' : '';
  return os ? `${browser} on ${os}` : browser;
}

@Component({
  selector: 'np-profile-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon],
  template: `
    <div class="page page-narrow stack">
      <header class="page-head">
        <span class="eyebrow">Account</span>
        <h1>Your profile</h1>
      </header>

      @if (auth.user(); as u) {
        <form class="card stack" (ngSubmit)="saveProfile()" novalidate>
          <div class="person">
            <span class="avatar lg">{{ initials(u.fullName) }}</span>
            <div><strong>{{ u.fullName }}</strong><small>{{ u.email }} · member since {{ date(u.createdAt) }}</small></div>
          </div>
          <p class="muted small">Other members see your name and vehicle. Administrators of your communities also see your phone, email and plate.</p>
          <div class="grid-2">
            <div class="field">
              <label for="p-name">Full name</label>
              <input id="p-name" name="fullName" class="input" autocomplete="name" maxlength="120" [(ngModel)]="form.fullName" [class.invalid]="!!errors()['fullName']" />
              @if (errors()['fullName']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="p-phone">Phone</label>
              <input id="p-phone" name="phone" class="input" type="tel" autocomplete="tel" maxlength="24" [(ngModel)]="form.phone" [class.invalid]="!!errors()['phone']" />
              @if (errors()['phone']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="p-vtype">Vehicle type</label>
              <select id="p-vtype" name="vehicleType" class="select" [(ngModel)]="form.vehicleType">
                @for (v of vehicleTypes; track v.value) { <option [value]="v.value">{{ v.label }}</option> }
              </select>
              @if (errors()['vehicleType']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="p-vehicle">Vehicle model</label>
              <input id="p-vehicle" name="vehicleName" class="input" maxlength="80" placeholder="e.g. White Toyota Axio" [(ngModel)]="form.vehicleName" [class.invalid]="!!errors()['vehicleName']" />
              @if (errors()['vehicleName']; as e) { <span class="error">{{ e }}</span> }
            </div>
            <div class="field">
              <label for="p-plate">License plate</label>
              <input id="p-plate" name="licensePlate" class="input mono" maxlength="20" [(ngModel)]="form.licensePlate" [class.invalid]="!!errors()['licensePlate']" />
              @if (errors()['licensePlate']; as e) { <span class="error">{{ e }}</span> }
            </div>
          </div>
          <div class="form-actions">
            <button class="btn primary" type="submit" [disabled]="savingProfile()">
              @if (savingProfile()) { <span class="spinner"></span> } Save profile
            </button>
          </div>
        </form>
      }

      <section class="card stack">
        <div class="card-title"><np-icon name="monitor" /><h2>Appearance</h2></div>
        <div class="segmented" role="radiogroup" aria-label="Theme">
          @for (t of themes; track t.value) {
            <button type="button" role="radio" [class.active]="theme.preference() === t.value" [attr.aria-checked]="theme.preference() === t.value" (click)="theme.preference.set(t.value)">
              <np-icon [name]="t.icon" [size]="14" /> {{ t.label }}
            </button>
          }
        </div>
      </section>

      <form class="card stack" (ngSubmit)="changePassword()" novalidate>
        <div class="card-title"><np-icon name="key" /><h2>Change password</h2></div>
        <div class="field">
          <label for="pw-current">Current password</label>
          <input id="pw-current" name="currentPassword" class="input" type="password" autocomplete="current-password" [(ngModel)]="pw.current" [class.invalid]="!!pwErrors()['currentPassword']" />
          @if (pwErrors()['currentPassword']; as e) { <span class="error">{{ e }}</span> }
        </div>
        <div class="field">
          <label for="pw-new">New password</label>
          <input id="pw-new" name="newPassword" class="input" type="password" autocomplete="new-password" [(ngModel)]="pw.next" [class.invalid]="!!pwErrors()['newPassword']" />
          <span class="hint">At least 8 characters, with a letter and a number.</span>
          @if (pwErrors()['newPassword']; as e) { <span class="error">{{ e }}</span> }
        </div>
        <label class="checkbox"><input type="checkbox" name="signOutOthers" [(ngModel)]="pw.signOutOthers" /> Sign out of all other devices</label>
        <div class="form-actions">
          <button class="btn primary" type="submit" [disabled]="savingPassword() || !pw.current || !pw.next">
            @if (savingPassword()) { <span class="spinner"></span> } Update password
          </button>
        </div>
      </form>

      <section class="card stack">
        <div class="card-title">
          <np-icon name="shield" /><h2>Signed-in devices</h2>
          <span class="spacer"></span>
          @if (otherSessions() > 0) {
            <button class="btn ghost sm" type="button" (click)="revokeOthers()">Sign out others</button>
          }
        </div>
        @if (sessions(); as list) {
          <ul class="sessions">
            @for (s of list; track s.id) {
              <li>
                <np-icon name="monitor" />
                <div class="grow">
                  <strong>{{ device(s.userAgent) }}</strong>
                  @if (s.current) { <span class="badge ok">This device</span> }
                  <small class="muted">Active {{ relative(s.lastSeenAt) }}@if (s.ipAddress) { · {{ s.ipAddress }} } · signed in {{ date(s.createdAt) }}</small>
                </div>
                @if (!s.current) {
                  <button class="btn ghost sm" type="button" (click)="revoke(s)">Sign out</button>
                }
              </li>
            }
          </ul>
        } @else {
          <div class="skeleton" style="height: 60px"></div>
        }
      </section>

      <div class="row">
        <span class="spacer"></span>
        <button class="btn danger-ghost" type="button" (click)="auth.logout()"><np-icon name="logout" [size]="16" /> Sign out</button>
      </div>
    </div>
  `,
  styles: `
    h2 { font-size: 1.15rem; }
    .small { font-size: .85rem; margin: 0; }
    .avatar.lg { width: 56px; height: 56px; font-size: 1.1rem; background: var(--navy); color: var(--on-navy); }
    .segmented button { display: inline-flex; align-items: center; gap: .35rem; }
    .sessions { list-style: none; margin: 0; padding: 0; display: grid; }
    .sessions li { display: flex; align-items: center; gap: .8rem; padding: .75rem 0; border-bottom: 1px solid var(--line); }
    .sessions li:last-child { border-bottom: 0; }
    .grow { flex: 1; min-width: 0; }
    .grow small { display: block; }
    @media (max-width: 640px) { .grid-2 { grid-template-columns: 1fr; } }
  `,
})
export class ProfilePage {
  protected readonly auth = inject(Auth);
  protected readonly theme = inject(Theme);
  private readonly api = inject(Api);
  private readonly toasts = inject(Toasts);
  private readonly confirm = inject(Confirm);
  private readonly clock = inject(Clock);
  protected readonly initials = initials;
  protected readonly device = deviceName;

  protected readonly themes: { value: ThemePreference; label: string; icon: string }[] = [
    { value: 'light', label: 'Light', icon: 'sun' },
    { value: 'dark', label: 'Dark', icon: 'moon' },
    { value: 'system', label: 'System', icon: 'monitor' },
  ];

  protected form = { fullName: '', phone: '', vehicleName: '', licensePlate: '', vehicleType: 'CAR' as VehicleType };
  protected readonly vehicleTypes = VEHICLE_TYPES;
  protected pw = { current: '', next: '', signOutOthers: true };
  protected readonly errors = signal<Record<string, string>>({});
  protected readonly pwErrors = signal<Record<string, string>>({});
  protected readonly savingProfile = signal(false);
  protected readonly savingPassword = signal(false);
  protected readonly sessions = signal<SessionInfo[] | null>(null);
  protected readonly otherSessions = signal(0);

  constructor() {
    const u = this.auth.user();
    if (u) this.form = { fullName: u.fullName, phone: u.phone, vehicleName: u.vehicleName, licensePlate: u.licensePlate, vehicleType: u.vehicleType ?? 'CAR' };
    void this.loadSessions();
  }

  protected date(iso: string): string {
    return formatDateTime(iso);
  }
  protected relative(iso: string): string {
    return formatRelative(iso, this.clock.now());
  }

  private static fieldErrors(err: ApiError): Record<string, string> {
    return Object.fromEntries(Object.entries(err.fieldErrors).map(([k, v]) => [k, v[0]]));
  }

  protected async saveProfile(): Promise<void> {
    this.savingProfile.set(true);
    try {
      const { user } = await this.api.updateProfile({ ...this.form });
      this.auth.user.set(user);
      this.form = { fullName: user.fullName, phone: user.phone, vehicleName: user.vehicleName, licensePlate: user.licensePlate, vehicleType: user.vehicleType ?? 'CAR' };
      this.errors.set({});
      this.toasts.success('Profile saved.');
    } catch (e) {
      const err = ApiError.from(e);
      this.errors.set(ProfilePage.fieldErrors(err));
      if (!Object.keys(err.fieldErrors).length) this.toasts.error(err);
    } finally {
      this.savingProfile.set(false);
    }
  }

  protected async changePassword(): Promise<void> {
    this.savingPassword.set(true);
    try {
      await this.api.changePassword(this.pw.current, this.pw.next, this.pw.signOutOthers);
      this.pw = { current: '', next: '', signOutOthers: true };
      this.pwErrors.set({});
      this.toasts.success('Password updated.');
      await this.loadSessions();
    } catch (e) {
      const err = ApiError.from(e);
      const fields = ProfilePage.fieldErrors(err);
      if (err.code === 'WRONG_PASSWORD') fields['currentPassword'] = err.message;
      this.pwErrors.set(fields);
      if (!Object.keys(fields).length) this.toasts.error(err);
    } finally {
      this.savingPassword.set(false);
    }
  }

  private async loadSessions(): Promise<void> {
    try {
      const { sessions } = await this.api.sessions();
      this.sessions.set(sessions);
      this.otherSessions.set(sessions.filter(s => !s.current).length);
    } catch {
      this.sessions.set([]);
    }
  }

  protected async revoke(s: SessionInfo): Promise<void> {
    try {
      await this.api.revokeSession(s.id);
      this.toasts.success('That device was signed out.');
      await this.loadSessions();
    } catch (e) {
      this.toasts.error(e);
    }
  }

  protected async revokeOthers(): Promise<void> {
    const ok = await this.confirm.ask({ title: 'Sign out all other devices?', message: 'This device stays signed in.', confirmText: 'Sign out others', tone: 'danger' });
    if (!ok) return;
    try {
      const { revoked } = await this.api.revokeOtherSessions();
      this.toasts.success(`${revoked} device${revoked === 1 ? '' : 's'} signed out.`);
      await this.loadSessions();
    } catch (e) {
      this.toasts.error(e);
    }
  }
}
