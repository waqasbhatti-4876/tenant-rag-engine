import { TestBed } from '@angular/core/testing';
import { CanMatchFn, provideRouter, Router, UrlSegment, UrlTree } from '@angular/router';
import { signedInGuard, signedOutGuard } from './auth.guards';
import { AuthService } from './auth.service';

describe('auth guards', () => {
  let signedIn: boolean;

  beforeEach(() => {
    signedIn = false;
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { isSignedIn: () => signedIn } },
      ],
    });
  });

  /** Runs a guard for a URL like /chat/abc. Our guards use only the URL segments. */
  function run(guard: CanMatchFn, ...paths: string[]): unknown {
    const segments = paths.map((path) => new UrlSegment(path, {}));
    return TestBed.runInInjectionContext(() =>
      guard({}, segments, {} as Parameters<CanMatchFn>[2]),
    );
  }

  const url = (result: unknown) => TestBed.inject(Router).serializeUrl(result as UrlTree);

  it('sends a signed-out user to the login page, and back afterwards', () => {
    expect(url(run(signedInGuard, 'chat', 'abc'))).toBe('/login?returnUrl=%2Fchat%2Fabc');
  });

  it('lets a signed-in user in', () => {
    signedIn = true;

    expect(run(signedInGuard, 'chat')).toBe(true);
  });

  it('sends a signed-in user away from the login page', () => {
    signedIn = true;

    expect(url(run(signedOutGuard))).toBe('/');
  });
});
