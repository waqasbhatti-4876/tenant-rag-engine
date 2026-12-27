import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService, NO_DEMO } from '../../core/auth/auth.service';
import { Alert, Button, Card, FormField, Input } from '../../shared/ui';
import { AiProvider } from '../../core/api/api-types';

/** What is signing in right now: the form, or the demo button of one tenant. */
type Pending = { kind: 'password' } | { kind: 'demo'; tenantSlug: string };
/** The names in .env (see .env.example). */
const envNames: Record<AiProvider, string> = {
  Anthropic: 'ANTHROPIC_API_KEY',
  OpenAi: 'OPENAI_API_KEY',
};

@Component({
  selector: 'app-login-page',
  imports: [ReactiveFormsModule, Alert, Button, Card, FormField, Input],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex min-h-screen items-center justify-center p-4' },
  template: `
    <ui-card class="w-full max-w-sm">
      <h1 class="mb-6 text-xl font-semibold">Sign in</h1>

      @if (error()) {
        <ui-alert tone="error" class="mb-4">{{ error() }}</ui-alert>
      }

      <form class="space-y-4" [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <ui-form-field label="Email">
          <input uiInput type="email" formControlName="email" autocomplete="username" />
        </ui-form-field>

        <ui-form-field label="Password">
          <input
            uiInput
            type="password"
            formControlName="password"
            autocomplete="current-password"
          />
        </ui-form-field>

        <button
          uiButton
          type="submit"
          class="w-full"
          [loading]="pending()?.kind === 'password'"
          [disabled]="pending() !== null"
        >
          Sign in
        </button>
      </form>

      @if (demo().accounts.length > 0) {
        <section class="mt-6 border-t border-line pt-6" aria-labelledby="demo-heading">
          <h2 id="demo-heading" class="mb-3 text-sm text-ink-muted">
            Or try the demo, no account needed:
          </h2>
          <div class="space-y-2">
            @for (account of demo().accounts; track account.tenantSlug) {
              <button
                uiButton
                type="button"
                variant="secondary"
                class="w-full"
                [loading]="isSigningInAs(account.tenantSlug)"
                [disabled]="pending() !== null"
                (click)="enterDemo(account.tenantSlug)"
              >
                Enter as {{ account.label }}
              </button>
            }
          </div>
        </section>
      } @else if (missingKeys().length > 0) {
        <ui-alert tone="warning" class="mt-6">
          <p class="font-medium">The demo needs API keys</p>
          <p class="mt-1">
            Whoever runs this app has to set
            @for (key of missingKeys(); track key; let last = $last) {
              <code class="font-mono text-xs">{{ key }}</code>{{ last ? '' : ' and ' }}
            }
            in <code class="font-mono text-xs">.env</code>, then start the app again.
          </p>
        </ui-alert>
      }
    </ui-card>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** From the query string (?returnUrl=/chat), bound by withComponentInputBinding. */
  readonly returnUrl = input<string>();

  /** Without accounts the page shows no demo buttons, but it says so when only a key is missing. */
  protected readonly demo = toSignal(this.auth.demoAccounts(), { initialValue: NO_DEMO });
  protected readonly missingKeys = computed(() =>
    this.demo().missingKeys.map((provider) => envNames[provider]),
  );

  protected readonly pending = signal<Pending | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected async submit(): Promise<void> {
    if (this.form.invalid) {
      this.error.set('Enter your email and password.');
      return;
    }

    const { email, password } = this.form.getRawValue();
    await this.signIn({ kind: 'password' }, () => this.auth.signIn(email, password));
  }

  protected async enterDemo(tenantSlug: string): Promise<void> {
    await this.signIn({ kind: 'demo', tenantSlug }, () => this.auth.signInAsDemo(tenantSlug));
  }

  protected isSigningInAs(tenantSlug: string): boolean {
    const pending = this.pending();
    return pending?.kind === 'demo' && pending.tenantSlug === tenantSlug;
  }

  /** One sign-in at a time: every button is disabled until this one has finished. */
  private async signIn(what: Pending, signIn: () => Promise<void>): Promise<void> {
    this.pending.set(what);
    this.error.set(null);
    try {
      await signIn();
      await this.router.navigateByUrl(safeReturnUrl(this.returnUrl()));
    } catch (error) {
      this.error.set(messageFor(error));
    } finally {
      this.pending.set(null);
    }
  }
}

/** Only paths inside this app: "//evil.example" or "https://…" would leave it (open redirect). */
export function safeReturnUrl(url: string | undefined): string {
  return url && url.startsWith('/') && !url.startsWith('//') ? url : '/';
}

function messageFor(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.status) {
      case 401:
        return 'Invalid email or password.';
      case 404:
        return 'This demo is not available right now.';
      case 429:
        return 'Too many attempts. Wait a minute, then try again.';
      case 0:
        return 'The server cannot be reached. Check your connection.';
    }
  }

  return 'Something went wrong. Please try again.';
}
