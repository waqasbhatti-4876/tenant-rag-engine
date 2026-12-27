import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { ApiKeysStatus } from '../../core/api/api-types';
import { aKeysStatus } from './admin.testing';
import { SettingsPage } from './settings.page';

const KEYS = '/api/v1/admin/api-keys';

describe('SettingsPage', () => {
  let fixture: ComponentFixture<SettingsPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  async function render(status: ApiKeysStatus = aKeysStatus()): Promise<void> {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SettingsPage);
    page = fixture.nativeElement;
    (await nextRequest('GET', KEYS)).flush(status);
    await fixture.whenStable();
  }

  /** Not after whenStable(): the page is busy until the request comes. */
  async function nextRequest(method: string, url: string): Promise<TestRequest> {
    TestBed.tick();
    return vi.waitFor(() => http.expectOne((r) => r.url === url && r.method === method));
  }

  const text = (element: Element | null) => element?.textContent?.replace(/\s+/g, ' ').trim();
  const card = (index: number) => page.querySelectorAll('app-api-key-card')[index];
  const button = (index: number, label: string) =>
    [...card(index).querySelectorAll('button')].find((b) => text(b) === label);
  /** Waits for the card's message: it comes a moment after the Api's answer. */
  const message = (index: number) =>
    vi.waitFor(() => {
      TestBed.tick();
      const alert = card(index).querySelector('ui-alert');
      expect(alert).not.toBeNull();
      return { text: text(alert), role: alert!.getAttribute('role') };
    });
  const field = (index: number) => card(index).querySelector('input')!;

  async function type(index: number, key: string): Promise<void> {
    field(index).value = key;
    field(index).dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  it('shows for each provider whose key is used', async () => {
    await render();

    expect(text(card(0).querySelector('ui-badge'))).toBe('Your key');
    expect(text(card(0).querySelector('[data-line="source"]'))).toContain(
      'Ends in 1234, saved Dec',
    );
    expect(text(card(1).querySelector('ui-badge'))).toBe('Shared key');
    // Only the team's own key can be tested or removed.
    expect(button(0, 'Test')).toBeDefined();
    expect(button(1, 'Test')).toBeUndefined();
    expect(button(1, 'Remove')).toBeUndefined();
  });

  it('says that nothing works without any key', async () => {
    await render(
      aKeysStatus({
        keys: [{ provider: 'OpenAi', source: 'None', lastFour: null, updatedAt: null }],
      }),
    );

    expect(text(card(0).querySelector('ui-badge'))).toBe('No key');
    expect(text(card(0).querySelector('[data-line="source"]'))).toContain('Questions do not work');
  });

  it('saves a key, forgets what was typed and shows the new status', async () => {
    await render();
    expect(field(1).type).toBe('password');
    expect(button(1, 'Save')!.disabled).toBe(true);
    await type(1, '  sk-my-own-openai-key-5678  ');

    button(1, 'Save')!.click();
    const request = await nextRequest('PUT', `${KEYS}/openai`);
    expect(request.request.body).toEqual({ key: 'sk-my-own-openai-key-5678' });
    request.flush(null);
    const status = aKeysStatus();
    status.keys[1] = { ...status.keys[1], source: 'Own', lastFour: '5678' };
    status.keys[1].updatedAt = '2026-12-28T10:00:00Z';
    (await nextRequest('GET', KEYS)).flush(status);
    await fixture.whenStable();

    expect(field(1).value).toBe('');
    expect(text(card(1).querySelector('[data-line="source"]'))).toContain('Ends in 5678');
    expect((await message(1)).text).toContain('Saved.');
  });

  it('keeps a refused key in the field and shows why the Api refused it', async () => {
    await render();
    await type(1, 'sk-a-wrong-key-0123456789');

    button(1, 'Save')!.click();
    (await nextRequest('PUT', `${KEYS}/openai`)).flush(
      { title: 'The provider did not accept this key', detail: 'Check it.', code: 'key_rejected' },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(await message(1)).toEqual({
      text: 'The provider did not accept this key. Check it.',
      role: 'alert',
    });
    expect(field(1).value).toBe('sk-a-wrong-key-0123456789');
  });

  it('tests the saved key, one action at a time', async () => {
    await render();

    button(0, 'Test')!.click();
    const request = await nextRequest('POST', `${KEYS}/anthropic/test`);
    await fixture.whenStable();
    expect(button(0, 'Remove')!.disabled).toBe(true);
    request.flush(null);
    await fixture.whenStable();

    expect((await message(0)).text).toBe('The key works.');
    expect(button(0, 'Remove')!.disabled).toBe(false);
  });

  it('removes the key only after a confirmation', async () => {
    await render();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    button(0, 'Remove')!.click();
    http.expectNone(`${KEYS}/anthropic`);

    confirm.mockReturnValue(true);
    button(0, 'Remove')!.click();
    (await nextRequest('DELETE', `${KEYS}/anthropic`)).flush(null);
    const status = aKeysStatus();
    status.keys[0] = { ...status.keys[0], source: 'Shared', lastFour: null, updatedAt: null };
    (await nextRequest('GET', KEYS)).flush(status);
    await fixture.whenStable();

    expect(text(card(0).querySelector('ui-badge'))).toBe('Shared key');
    expect((await message(0)).text).toBe('Removed.');
  });

  it('loads again when another admin removed the key meanwhile', async () => {
    await render();

    button(0, 'Test')!.click();
    (await nextRequest('POST', `${KEYS}/anthropic/test`)).flush(
      { title: 'Your team has no such key', code: 'no_key' },
      { status: 404, statusText: 'Not Found' },
    );
    (await nextRequest('GET', KEYS)).flush(aKeysStatus());
    await fixture.whenStable();

    expect((await message(0)).text).toBe('Your team has no such key');
  });

  it('explains why keys cannot be saved without a master key', async () => {
    await render(aKeysStatus({ canSave: false }));

    expect(text(page.querySelector('ui-alert'))).toContain('TENANT_KEYS_MASTER_KEY');
    expect(field(1).disabled).toBe(true);
    await type(1, 'sk-my-own-openai-key-5678');
    expect(button(1, 'Save')!.disabled).toBe(true);
  });

  it('offers to try again when the keys cannot be loaded', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SettingsPage);
    page = fixture.nativeElement;
    (await nextRequest('GET', KEYS)).flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();

    [...page.querySelectorAll('button')].find((b) => text(b) === 'Try again')!.click();
    (await nextRequest('GET', KEYS)).flush(aKeysStatus());
    await fixture.whenStable();

    expect(page.querySelectorAll('app-api-key-card').length).toBe(2);
  });
});
