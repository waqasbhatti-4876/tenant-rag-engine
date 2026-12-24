import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { LoginPage, safeReturnUrl } from './login.page';

describe('LoginPage', () => {
  let fixture: ComponentFixture<LoginPage>;
  let page: HTMLElement;
  const signIn = vi.fn();

  beforeEach(async () => {
    signIn.mockReset();
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideRouter([]), { provide: AuthService, useValue: { signIn } }],
    });
    fixture = TestBed.createComponent(LoginPage);
    page = fixture.nativeElement;
    await fixture.whenStable();
  });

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

  it('signs in and goes to the page the user came from', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture.componentRef.setInput('returnUrl', '/chat');
    signIn.mockResolvedValue(undefined);

    await submit();

    expect(signIn).toHaveBeenCalledWith('alice@acme.test', 'secret');
    expect(navigate).toHaveBeenCalledWith('/chat');
  });

  it.each([
    [401, 'Invalid email or password.'],
    [429, 'Too many attempts. Wait a minute, then try again.'],
    [0, 'The server cannot be reached. Check your connection.'],
    [500, 'Something went wrong. Please try again.'],
  ])('shows a clear message when the API answers %i', async (status, message) => {
    signIn.mockRejectedValue(new HttpErrorResponse({ status }));

    await submit();

    expect(page.querySelector('[role=alert]')?.textContent?.trim()).toBe(message);
  });

  it('does not call the API with an empty form', async () => {
    await submit('', '');

    expect(signIn).not.toHaveBeenCalled();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Enter your email');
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
