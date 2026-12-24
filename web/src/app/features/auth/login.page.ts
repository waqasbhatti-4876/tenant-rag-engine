import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { Alert, Button, Card, FormField, Input } from '../../shared/ui';

@Component({
  selector: 'app-login-page',
  imports: [ReactiveFormsModule, Alert, Button, Card, FormField, Input],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex min-h-screen items-center justify-center p-4' },
  template: `
    <ui-card class="w-full max-w-sm">
      <h1 class="mb-6 text-xl font-semibold">Sign in</h1>

      <form class="space-y-4" [formGroup]="form" (ngSubmit)="submit()" novalidate>
        @if (error()) {
          <ui-alert tone="error">{{ error() }}</ui-alert>
        }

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

        <button uiButton type="submit" class="w-full" [loading]="busy()">Sign in</button>
      </form>
    </ui-card>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** From the query string (?returnUrl=/chat), bound by withComponentInputBinding. */
  readonly returnUrl = input<string>();

  protected readonly busy = signal(false);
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

    this.busy.set(true);
    this.error.set(null);

    try {
      const { email, password } = this.form.getRawValue();
      await this.auth.signIn(email, password);
      await this.router.navigateByUrl(safeReturnUrl(this.returnUrl()));
    } catch (error) {
      this.error.set(messageFor(error));
    } finally {
      this.busy.set(false);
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
      case 429:
        return 'Too many attempts. Wait a minute, then try again.';
      case 0:
        return 'The server cannot be reached. Check your connection.';
    }
  }

  return 'Something went wrong. Please try again.';
}
