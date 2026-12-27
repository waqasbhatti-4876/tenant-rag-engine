import { computed, inject, Injectable, signal } from '@angular/core';
import type {
  DemoAccounts,
  DemoLoginRequest,
  LoginRequest,
  LoginResponse,
  UserResponse,
} from '../api/api-types';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { catchError, firstValueFrom, Observable, of } from 'rxjs';

interface Session {
  accessToken: string;
  /** Milliseconds since 1970, like Date.now(). */
  expiresAt: number;
  user: UserResponse;
}

/** sessionStorage: survives a reload, gone when the tab closes (06 §7). */
export const SESSION_KEY = 'tenantrag.session';

export const NO_DEMO: DemoAccounts = { accounts: [], missingKeys: [] };

/** The signed-in user and their token. The tenant is inside the token, never chosen here (05 §1). */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly session = signal<Session | null>(readSession());

  readonly user = computed(() => this.session()?.user ?? null);

  /** May retry and delete documents, and open the admin pages (05 §2). The Api checks this too. */
  readonly isAdmin = computed(() => {
    const role = this.user()?.role;
    return role === 'TenantAdmin' || role === 'PlatformAdmin';
  });

  /** Signed in with a token that has not expired yet. */
  isSignedIn(): boolean {
    return this.accessToken() !== null;
  }

  /** The token for the Authorization header, or null when there is none or it has expired. */
  accessToken(): string | null {
    const session = this.session();
    if (session === null) {
      return null;
    }

    if (session.expiresAt <= Date.now()) {
      this.clear();
      return null;
    }

    return session.accessToken;
  }

  /** Throws the HttpErrorResponse when the API refuses (401 wrong credentials, 429 too many tries). */
  async signIn(email: string, password: string): Promise<void> {
    const body: LoginRequest = { email, password };
    const response = await firstValueFrom(
      this.http.post<LoginResponse>('/api/v1/auth/login', body),
    );

    this.start(response);
  }

  /** Signs in as a demo tenant's account, no password (05 §3). Throws like signIn (404, 429). */
  async signInAsDemo(tenantSlug: string): Promise<void> {
    const body: DemoLoginRequest = { tenantSlug };
    const response = await firstValueFrom(
      this.http.post<LoginResponse>('/api/v1/auth/demo-login', body),
    );
    this.start(response);
  }

  /**
   * The demo buttons for the login page, or the shared keys the demo still needs. Nothing when the
   * demo is off or the Api cannot be reached.
   */
  demoAccounts(): Observable<DemoAccounts> {
    return this.http
      .get<DemoAccounts>('/api/v1/auth/demo-accounts')
      .pipe(catchError(() => of(NO_DEMO)));
  }

  /** Forgets the token and goes to the login page; returnUrl brings the user back after signing in. */
  signOut(returnUrl?: string): void {
    this.clear();
    void this.router.navigate(['/login'], {
      queryParams: returnUrl ? { returnUrl } : {},
    });
  }

  private start(response: LoginResponse): void {
    const session: Session = {
      accessToken: response.accessToken,
      expiresAt: Date.now() + response.expiresIn * 1000,
      user: response.user,
    };
    sessionStorage.setItem(SESSION_KEY, JSON.stringify(session));
    this.session.set(session);
  }

  private clear(): void {
    sessionStorage.removeItem(SESSION_KEY);
    this.session.set(null);
  }
}

function readSession(): Session | null {
  try {
    const stored = sessionStorage.getItem(SESSION_KEY);
    return stored ? (JSON.parse(stored) as Session) : null;
  } catch {
    return null; // unreadable: sign in again
  }
}
