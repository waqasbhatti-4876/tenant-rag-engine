import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { Shell } from './shell';

describe('Shell', () => {
  async function linksFor(admin: boolean): Promise<(string | undefined)[]> {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { user: signal(null), isAdmin: signal(admin), signOut: () => undefined },
        },
      ],
    });
    const fixture = TestBed.createComponent(Shell);
    await fixture.whenStable();
    const nav = (fixture.nativeElement as HTMLElement).querySelector('nav')!;
    return [...nav.querySelectorAll('a')].map((a) => a.textContent?.trim());
  }

  it('shows the admin pages to admins', async () => {
    expect(await linksFor(true)).toEqual(['Documents', 'Chat', 'Admin']);
  });

  it('does not show them to other users', async () => {
    expect(await linksFor(false)).toEqual(['Documents', 'Chat']);
  });
});
