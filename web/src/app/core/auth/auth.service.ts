import { computed, inject, Injectable, signal } from '@angular/core';
import type { LoginRequest, LoginResponse, UserResponse } from '../api/api-types';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

interface Session {
  accessToken: string;
  /** Milliseconds since 1970, like Date.now(). */
  expiresAt: number;
  user: UserResponse;
}

/** sessionStorage: survives a reload, gone when the tab closes (06 §7). */
export const SESSION_KEY = 'tenantrag.session';

/** The signed-in user and their token. The tenant is inside the token, never chosen here (05 §1). */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly session = signal<Session | null>(readSession());

  readonly user = computed(() => this.session()?.user ?? null);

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

    const session: Session = {
      accessToken: response.accessToken,
      expiresAt: Date.now() + response.expiresIn * 1000,
      user: response.user,
    };

    sessionStorage.setItem(SESSION_KEY, JSON.stringify(session));
    this.session.set(session);
  }

  /** Forgets the token and goes to the login page; returnUrl brings the user back after signing in. */
  signOut(returnUrl?: string): void {
    this.clear();
    void this.router.navigate(['/login'], {
      queryParams: returnUrl ? { returnUrl } : {},
    });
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
