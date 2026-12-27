import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import type { AiProvider, DemoAccounts } from '../../core/api/api-types';
import { AuthService } from '../../core/auth/auth.service';
import { LoginPage, safeReturnUrl } from './login.page';

const demoTenants: DemoAccounts['accounts'] = [
  { tenantSlug: 'northwind', label: 'Northwind (Real Estate)' },
  { tenantSlug: 'contoso', label: 'Contoso (Finance)' },
];

describe('LoginPage', () => {
  let fixture: ComponentFixture<LoginPage>;
  let page: HTMLElement;
  const signIn = vi.fn();
  const signInAsDemo = vi.fn();

  /** Opens the page; the Api offers these demo tenants, or misses these keys. */
  async function render(accounts = demoTenants, missingKeys: AiProvider[] = []): Promise<void> {
    signIn.mockReset();
    signInAsDemo.mockReset();
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { signIn, signInAsDemo, demoAccounts: () => of({ accounts, missingKeys }) },
        },
      ],
    });
    fixture = TestBed.createComponent(LoginPage);
    page = fixture.nativeElement;
    await fixture.whenStable();
  }

  async function submit(email = 'alice@acme.test', password = 'secret'): Promise<void> {
    type(page.querySelector('input[type=email]')!, email);
    type(page.querySelector('input[type=password]')!, password);
    page.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  function type(input: HTMLInputElement, value: string): void {
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  function demoButtons(): HTMLButtonElement[] {
    return [...page.querySelectorAll<HTMLButtonElement>('section button')];
  }

  const alert = () => page.querySelector('[role=alert]')?.textContent?.trim();

  it('signs in and goes to the page the user came from', async () => {
    await render();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture.componentRef.setInput('returnUrl', '/chat');
    signIn.mockResolvedValue(undefined);

    await submit();

    expect(signIn).toHaveBeenCalledWith('alice@acme.test', 'secret');
    expect(navigate).toHaveBeenCalledWith('/chat');
  });

  it.each([
    [401, 'Invalid email or password.'],
    [404, 'This demo is not available right now.'],
    [429, 'Too many attempts. Wait a minute, then try again.'],
    [0, 'The server cannot be reached. Check your connection.'],
    [500, 'Something went wrong. Please try again.'],
  ])('shows a clear message when the API answers %i', async (status, message) => {
    await render();
    signIn.mockRejectedValue(new HttpErrorResponse({ status }));

    await submit();

    expect(alert()).toBe(message);
  });

  it('does not call the API with an empty form', async () => {
    await render();

    await submit('', '');

    expect(signIn).not.toHaveBeenCalled();
    expect(alert()).toContain('Enter your email');
  });

  it('offers one demo button per tenant', async () => {
    await render();

    expect(demoButtons().map((b) => b.textContent?.trim())).toEqual([
      'Enter as Northwind (Real Estate)',
      'Enter as Contoso (Finance)',
    ]);
  });

  it('shows no demo buttons when the demo is off', async () => {
    await render([]);

    expect(page.querySelector('section')).toBeNull();
    expect(page.textContent).not.toContain('API key');
  });

  it.each<[AiProvider[], string]>([
    [['OpenAi'], 'has to set OPENAI_API_KEY in .env,'],
    [['Anthropic', 'OpenAi'], 'has to set ANTHROPIC_API_KEY and OPENAI_API_KEY in .env,'],
  ])('says which keys the demo still needs (%s)', async (missing, message) => {
    await render([], missing);

    expect(demoButtons()).toEqual([]);
    const status = page.querySelector('[role=status]')?.textContent?.replace(/\s+/g, ' ');
    expect(status).toContain(message);
  });

  it('enters the demo as the chosen tenant, with every button disabled meanwhile', async () => {
    await render();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    let finish!: () => void;
    signInAsDemo.mockReturnValue(new Promise<void>((resolve) => (finish = resolve)));

    demoButtons()[1].click();
    await fixture.whenStable();

    expect(signInAsDemo).toHaveBeenCalledWith('contoso');
    expect(demoButtons()[1].getAttribute('aria-busy')).toBe('true');
    expect(demoButtons()[0].getAttribute('aria-busy')).toBeNull();
    expect([...page.querySelectorAll('button')].every((b) => b.disabled)).toBe(true);

    finish();

    await vi.waitFor(() => expect(demoButtons()[0].disabled).toBe(false));
    expect(navigate).toHaveBeenCalledWith('/');
  });

  it.each([
    [undefined, '/'],
    ['/chat', '/chat'],
    ['//evil.example', '/'],
    ['https://evil.example', '/'],
  ])('only returns to pages of this app (%s)', (url, expected) => {
    expect(safeReturnUrl(url)).toBe(expected);
  });
});
