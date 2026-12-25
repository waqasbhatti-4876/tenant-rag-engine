import { inject } from '@angular/core';
import { CanMatchFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Pages that need a signed-in user: others go to /login and come back afterwards. */
export const signedInGuard: CanMatchFn = (_route, segments) => {
  if (inject(AuthService).isSignedIn()) {
    return true;
  }

  const returnUrl = '/' + segments.map((s) => s.path).join('/');
  return inject(Router).createUrlTree(['/login'], {
    queryParams: returnUrl === '/' ? {} : { returnUrl },
  });
};

/** The admin pages (05 §2): other users go to the start page. The Api checks the role too. */
export const adminGuard: CanMatchFn = () =>
  inject(AuthService).isAdmin() ? true : inject(Router).createUrlTree(['/']);

/** The login page: a signed-in user goes straight to the app. */
export const signedOutGuard: CanMatchFn = () =>
  inject(AuthService).isSignedIn() ? inject(Router).createUrlTree(['/']) : true;
