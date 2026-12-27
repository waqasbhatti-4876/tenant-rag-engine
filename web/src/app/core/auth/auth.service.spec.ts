import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import type { LoginResponse } from '../api/api-types';
import { AuthService, SESSION_KEY } from './auth.service';
import { firstValueFrom } from 'rxjs';

export const alice: LoginResponse = {
  accessToken: 'token-alice',
  expiresIn: 3600,
  user: {
    id: 'u1',
    email: 'alice@acme.test',
    displayName: 'Alice',
    role: 'TenantUser',
    tenant: { id: 't1', name: 'Acme' },
  },
};

describe('AuthService', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  async function signIn(auth: AuthService): Promise<void> {
    const done = auth.signIn('alice@acme.test', 'secret');
    const request = http.expectOne('/api/v1/auth/login');
    expect(request.request.body).toEqual({ email: 'alice@acme.test', password: 'secret' });
    request.flush(alice);
    await done;
  }

  it('signs in and keeps the user and token for this tab', async () => {
    const auth = TestBed.inject(AuthService);

    await signIn(auth);

    expect(auth.isSignedIn()).toBe(true);
    expect(auth.accessToken()).toBe('token-alice');
    expect(auth.user()?.tenant.name).toBe('Acme');
    expect(sessionStorage.getItem(SESSION_KEY)).toContain('token-alice');
  });

  it('is still signed in after a reload of the page', async () => {
    await signIn(TestBed.inject(AuthService));

    // A new service reads what the old one stored, as after F5.
    const reloaded = TestBed.runInInjectionContext(() => new AuthService());

    expect(reloaded.accessToken()).toBe('token-alice');
  });

  it('forgets an expired token', async () => {
    vi.useFakeTimers();
    const auth = TestBed.inject(AuthService);
    await signIn(auth);

    vi.advanceTimersByTime(3600 * 1000);

    expect(auth.accessToken()).toBeNull();
    expect(auth.user()).toBeNull();
    expect(sessionStorage.getItem(SESSION_KEY)).toBeNull();
  });

  it('signs out to the login page and remembers where the user was', async () => {
    const auth = TestBed.inject(AuthService);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await signIn(auth);

    auth.signOut('/chat');

    expect(auth.isSignedIn()).toBe(false);
    expect(sessionStorage.getItem(SESSION_KEY)).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/chat' } });
  });

  it('enters the demo as a tenant, without a password', async () => {
    const auth = TestBed.inject(AuthService);

    const done = auth.signInAsDemo('northwind');
    const request = http.expectOne('/api/v1/auth/demo-login');
    expect(request.request.body).toEqual({ tenantSlug: 'northwind' });
    request.flush(alice);
    await done;

    expect(auth.accessToken()).toBe('token-alice');
    expect(sessionStorage.getItem(SESSION_KEY)).toContain('token-alice');
  });

  it('lists the demo tenants the Api offers', async () => {
    const accounts = firstValueFrom(TestBed.inject(AuthService).demoAccounts());

    const demo = { accounts: [{ tenantSlug: 'northwind', label: 'N' }], missingKeys: [] };
    http.expectOne('/api/v1/auth/demo-accounts').flush(demo);

    expect(await accounts).toEqual(demo);
  });

  it('offers no demo when the Api cannot say', async () => {
    const accounts = firstValueFrom(TestBed.inject(AuthService).demoAccounts());

    http.expectOne('/api/v1/auth/demo-accounts').flush(null, { status: 0, statusText: 'Unknown' });

    expect(await accounts).toEqual({ accounts: [], missingKeys: [] });
  });

  it.each([
    ['TenantUser', false],
    ['TenantAdmin', true],
    ['PlatformAdmin', true],
  ])('knows whether a %s is an admin', async (role, admin) => {
    const auth = TestBed.inject(AuthService);
    const done = auth.signIn('alice@acme.test', 'secret');
    http.expectOne('/api/v1/auth/login').flush({ ...alice, user: { ...alice.user, role } });
    await done;

    expect(auth.isAdmin()).toBe(admin);
  });

  it('starts signed out when the stored session cannot be read', () => {
    sessionStorage.setItem(SESSION_KEY, '{not json');

    expect(TestBed.inject(AuthService).isSignedIn()).toBe(false);
  });
});
