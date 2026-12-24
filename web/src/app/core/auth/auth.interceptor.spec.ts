import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let token: string | null;
  const signOut = vi.fn();

  beforeEach(() => {
    token = 'token-alice';
    signOut.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { accessToken: () => token, signOut } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
  });

  afterEach(() => http.verify());

  it('sends the token to our API', () => {
    void firstValueFrom(client.get('/api/v1/documents'));

    const request = http.expectOne('/api/v1/documents');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token-alice');
    request.flush({});
  });

  it('never sends the token anywhere else', () => {
    void firstValueFrom(client.get('https://cdn.example.com/font.woff2'));

    const request = http.expectOne('https://cdn.example.com/font.woff2');
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush({});
  });

  it('sends no header when nobody is signed in', () => {
    token = null;
    void firstValueFrom(client.post('/api/v1/auth/login', {}));

    const request = http.expectOne('/api/v1/auth/login');
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush({});
  });

  it('signs out when the API says the token is no longer valid', async () => {
    const call = firstValueFrom(client.get('/api/v1/documents'));

    http.expectOne('/api/v1/documents').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(call).rejects.toMatchObject({ status: 401 });
    expect(signOut).toHaveBeenCalledOnce();
  });

  it('leaves a wrong password to the login page', async () => {
    token = null;
    const call = firstValueFrom(client.post('/api/v1/auth/login', {}));

    http.expectOne('/api/v1/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(call).rejects.toMatchObject({ status: 401 });
    expect(signOut).not.toHaveBeenCalled();
  });
});
