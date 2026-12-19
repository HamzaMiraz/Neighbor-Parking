import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiError } from '../../core/api';
import { Auth } from '../../core/auth';
import { VEHICLE_TYPES, VehicleType } from '../../core/models';
import { Toasts } from '../../core/ui';
import { Icon } from '../../shared/icon';

@Component({
  selector: 'np-auth-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, RouterLink, Icon],
  template: `
    <section class="auth-shell">
      <div class="auth-story">
        <span class="eyebrow">A calmer arrival</span>
        <h1>Know where to park <br /><em>before you turn in.</em></h1>
        <p>A private, live parking board for the people who share your building, society or office.
           Check in when you arrive, check out when you leave — everyone sees it instantly.</p>
        <div class="mini-map" aria-hidden="true">
          <i class="gate">IN</i><i class="road"></i><i class="free">A1</i><i class="busy">A2</i><i class="free">A3</i>
          <i class="road"></i><i class="road"></i><i class="road"></i><i class="road"></i><i class="road"></i>
          <i class="wall"></i><i class="busy">B1</i><i class="free">B2</i><i class="free">B3</i><i class="gate">OUT</i>
        </div>
        <ul class="points">
          <li><np-icon name="shield" /> Private to approved members only</li>
          <li><np-icon name="wifi" /> Live updates across every device</li>
          <li><np-icon name="grid" /> Design your own parking layout</li>
        </ul>
      </div>

      <div class="auth-card card">
        <nav class="segmented" aria-label="Account">
          <a class="seg" routerLink="/login" [class.active]="mode() === 'login'" [attr.aria-current]="mode() === 'login' ? 'page' : null">Sign in</a>
          <a class="seg" routerLink="/register" [class.active]="mode() === 'register'" [attr.aria-current]="mode() === 'register' ? 'page' : null">Create account</a>
        </nav>

        @if (expired()) {
          <div class="banner warn" role="status"><np-icon name="clock" /><p>Your session ended. Please sign in again.</p></div>
        }

        @if (mode() === 'login') {
          <form [formGroup]="loginForm" (ngSubmit)="submitLogin()" class="stack" novalidate>
            <div><span class="eyebrow">Welcome back</span><h2>Sign in to your communities</h2></div>
            <div class="field">
              <label for="login-email">Email</label>
              <input id="login-email" class="input" type="email" formControlName="email" autocomplete="email" placeholder="you@example.com" />
            </div>
            <div class="field">
              <label for="login-password">Password</label>
              <div class="input-group">
                <input id="login-password" class="input" [type]="showPassword() ? 'text' : 'password'" formControlName="password" autocomplete="current-password" />
                <button class="btn ghost icon-only sm" type="button" (click)="showPassword.set(!showPassword())" [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'">
                  <np-icon [name]="showPassword() ? 'eyeOff' : 'eye'" />
                </button>
              </div>
            </div>
            @if (error()) { <p class="error-text" role="alert">{{ error() }}</p> }
            <button class="btn primary lg block" type="submit" [disabled]="busy()">
              @if (busy()) { <span class="spinner"></span> Signing in… } @else { Sign in }
            </button>
            @if (isLocal) {
              <details class="demo">
                <summary>Demo accounts (development)</summary>
                <p class="muted">All use the password <code>DemoPass123!</code></p>
                <div class="row-wrap">
                  @for (d of demo; track d.email) {
                    <button class="btn outline sm" type="button" (click)="useDemo(d.email)">{{ d.label }}</button>
                  }
                </div>
              </details>
            }
          </form>
        } @else {
          <form [formGroup]="registerForm" (ngSubmit)="submitRegister()" class="stack" novalidate>
            <div><span class="eyebrow">Join your neighbours</span><h2>Create your account</h2></div>
            <div class="grid-2">
              <div class="field">
                <label for="reg-name">Full name</label>
                <input id="reg-name" class="input" formControlName="fullName" autocomplete="name" [class.invalid]="fieldError('fullName')" />
                @if (fieldError('fullName'); as e) { <span class="error">{{ e }}</span> }
              </div>
              <div class="field">
                <label for="reg-email">Email</label>
                <input id="reg-email" class="input" type="email" formControlName="email" autocomplete="email" [class.invalid]="fieldError('email')" />
                @if (fieldError('email'); as e) { <span class="error">{{ e }}</span> }
              </div>
            </div>
            <div class="grid-2">
              <div class="field">
                <label for="reg-phone">Phone</label>
                <input id="reg-phone" class="input" type="tel" formControlName="phone" autocomplete="tel" placeholder="+880 1700 000000" [class.invalid]="fieldError('phone')" />
                @if (fieldError('phone'); as e) { <span class="error">{{ e }}</span> }
              </div>
              <div class="field">
                <label for="reg-password">Password</label>
                <input id="reg-password" class="input" type="password" formControlName="password" autocomplete="new-password" [class.invalid]="fieldError('password')" />
                @if (fieldError('password'); as e) { <span class="error">{{ e }}</span> } @else { <span class="hint">8+ characters with a letter and a number.</span> }
              </div>
            </div>
            <div class="field">
              <label for="reg-vtype">Vehicle type</label>
              <select id="reg-vtype" class="select" formControlName="vehicleType">
                @for (v of vehicleTypes; track v.value) { <option [value]="v.value">{{ v.label }}</option> }
              </select>
              @if (fieldError('vehicleType'); as e) { <span class="error">{{ e }}</span> } @else { <span class="hint">Shown as the icon on your parking spot.</span> }
            </div>
            <div class="grid-2">
              <div class="field">
                <label for="reg-vehicle">Vehicle model</label>
                <input id="reg-vehicle" class="input" formControlName="vehicleName" placeholder="Toyota Corolla" [class.invalid]="fieldError('vehicleName')" />
                @if (fieldError('vehicleName'); as e) { <span class="error">{{ e }}</span> }
              </div>
              <div class="field">
                <label for="reg-plate">License plate</label>
                <input id="reg-plate" class="input plate" formControlName="licensePlate" placeholder="DHAKA-12-3456" [class.invalid]="fieldError('licensePlate')" />
                @if (fieldError('licensePlate'); as e) { <span class="error">{{ e }}</span> }
              </div>
            </div>
            @if (error()) { <p class="error-text" role="alert">{{ error() }}</p> }
            <button class="btn primary lg block" type="submit" [disabled]="busy()">
              @if (busy()) { <span class="spinner"></span> Creating account… } @else { Create account }
            </button>
            <p class="muted small-print">Your phone and license plate are visible only to administrators of communities you join.</p>
          </form>
        }
      </div>
    </section>
  `,
  styles: `
    .auth-shell { min-height: calc(100vh - var(--header-h)); display: grid; grid-template-columns: 1.05fr .95fr; align-items: center; gap: 2rem; max-width: 1320px; margin: 0 auto; padding: 2rem clamp(1rem, 4vw, 3rem); }
    .auth-story > p { font-size: 1.1rem; color: var(--muted); max-width: 34rem; line-height: 1.7; }
    .mini-map { display: grid; grid-template-columns: repeat(5, 56px); gap: 6px; margin: 2rem 0; transform: perspective(700px) rotateX(8deg) rotateZ(-3deg); }
    .mini-map i { height: 40px; border-radius: 7px; display: grid; place-items: center; font-style: normal; font-size: .64rem; font-weight: 800; }
    .mini-map .free { background: var(--green-soft); color: var(--green-ink); border: 1px solid var(--green-line); }
    .mini-map .busy { background: var(--red-soft); color: var(--red-ink); border: 1px solid var(--red-line); }
    .mini-map .road { background: var(--road); }
    .mini-map .wall { background: var(--structure); }
    .mini-map .gate { background: var(--gate); color: var(--on-navy); }
    .points { list-style: none; padding: 0; margin: 0; display: grid; gap: .6rem; color: var(--ink-2); }
    .points li { display: flex; align-items: center; gap: .6rem; }
    .auth-card { padding: clamp(1.5rem, 4vw, 2.5rem); border-radius: 26px; box-shadow: var(--shadow); width: min(100%, 600px); justify-self: center; display: grid; gap: 1.25rem; }
    .segmented { width: 100%; }
    .seg { flex: 1; text-align: center; padding: .55rem 1rem; border-radius: 999px; color: var(--muted); text-decoration: none; font-weight: 700; font-size: .9rem; }
    .seg.active { background: var(--surface); color: var(--ink); box-shadow: var(--shadow-sm); }
    .error-text { color: var(--red-ink); font-weight: 600; margin: 0; }
    .plate { text-transform: uppercase; font-family: var(--font-mono); letter-spacing: .05em; }
    .demo summary { cursor: pointer; color: var(--muted); font-weight: 600; font-size: .88rem; }
    .demo p { margin: .5rem 0; }
    .small-print { font-size: .8rem; margin: 0; }
    @media (max-width: 900px) { .auth-shell { grid-template-columns: 1fr; } .mini-map, .points { display: none; } .auth-story h1 { font-size: 2.4rem; } }
  `,
})
export class AuthPage {
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toasts = inject(Toasts);
  private readonly fb = inject(FormBuilder).nonNullable;

  readonly returnUrl = input<string>();
  protected readonly mode = signal<'login' | 'register'>(this.route.snapshot.data['mode'] ?? 'login');
  protected readonly expired = computed(() => this.route.snapshot.queryParamMap.has('expired'));
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly serverErrors = signal<Record<string, string[]>>({});
  protected readonly showPassword = signal(false);
  protected readonly isLocal = ['localhost', '127.0.0.1'].includes(location.hostname);
  protected readonly demo = [
    { label: 'Owner', email: 'owner@demo.local' },
    { label: 'Admin', email: 'admin@demo.local' },
    { label: 'Member', email: 'member@demo.local' },
    { label: 'Applicant', email: 'pending@demo.local' },
  ];

  protected readonly loginForm = this.fb.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected readonly registerForm = this.fb.group({
    fullName: ['', [Validators.required, Validators.minLength(2)]],
    email: ['', [Validators.required, Validators.email]],
    phone: ['', Validators.required],
    password: ['', [Validators.required, Validators.minLength(8)]],
    vehicleName: ['', Validators.required],
    licensePlate: ['', Validators.required],
    vehicleType: ['CAR' as VehicleType],
  });
  protected readonly vehicleTypes = VEHICLE_TYPES;

  protected fieldError(name: string): string | null {
    const server = this.serverErrors()[name]?.[0];
    if (server) return server;
    const control = this.registerForm.get(name);
    if (!control || !control.touched || control.valid) return null;
    if (control.hasError('required')) return 'This field is required.';
    if (control.hasError('email')) return 'Enter a valid email address.';
    if (control.hasError('minlength')) return `Use at least ${control.getError('minlength').requiredLength} characters.`;
    return null;
  }

  protected useDemo(email: string): void {
    this.loginForm.setValue({ email, password: 'DemoPass123!' });
    void this.submitLogin();
  }

  protected async submitLogin(): Promise<void> {
    if (this.loginForm.invalid) {
      this.loginForm.markAllAsTouched();
      this.error.set('Enter your email and password.');
      return;
    }
    await this.run(async () => {
      const { email, password } = this.loginForm.getRawValue();
      await this.auth.login(email, password);
      this.toasts.success('Welcome back.');
    });
  }

  protected async submitRegister(): Promise<void> {
    this.serverErrors.set({});
    if (this.registerForm.invalid) {
      this.registerForm.markAllAsTouched();
      this.error.set('Please complete the highlighted fields.');
      return;
    }
    await this.run(async () => {
      await this.auth.register(this.registerForm.getRawValue());
      this.toasts.success('Your account is ready. Create or join a community to begin.');
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      const target = this.returnUrl();
      await this.router.navigateByUrl(target && target.startsWith('/') && !target.startsWith('//') ? target : '/');
    } catch (e) {
      const err = ApiError.from(e);
      this.serverErrors.set(err.fieldErrors);
      this.error.set(Object.keys(err.fieldErrors).length ? 'Please fix the highlighted fields.' : err.message);
    } finally {
      this.busy.set(false);
    }
  }
}
