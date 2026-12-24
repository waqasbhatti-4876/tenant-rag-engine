import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { DocumentSummary } from '../../core/api/api-types';
import { AuthService } from '../../core/auth/auth.service';
import { DocumentsPage, formatSize } from './documents.page';
import { aDocument, nextListRequest, pageOf } from './documents.testing';
import { fakeRealtime } from '../../core/realtime/realtime.testing';
import { ConnectionState, RealtimeService } from '../../core/realtime/realtime.service';

describe('DocumentsPage', () => {
  let fixture: ComponentFixture<DocumentsPage>;
  let http: HttpTestingController;
  let page: HTMLElement;
  let realtime: ReturnType<typeof fakeRealtime>;

  async function render(
    documents: DocumentSummary[],
    { admin = true, connection = 'live' as ConnectionState } = {},
  ): Promise<void> {
    realtime = fakeRealtime(connection);
    TestBed.configureTestingModule({
      imports: [DocumentsPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { isAdmin: signal(admin) } },
        { provide: RealtimeService, useValue: realtime.service },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(DocumentsPage);
    page = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/v1/documents').flush(pageOf(documents));
    await fixture.whenStable();
  }

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const rows = () => [...page.querySelectorAll('tbody tr')];
  const buttons = (row: Element) =>
    [...row.querySelectorAll('button')].map((b) => b.textContent?.trim());

  it('lists the documents with their status', async () => {
    await render([
      aDocument({ id: 'a', fileName: 'ready.pdf' }),
      aDocument({ id: 'b', fileName: 'busy.pdf', status: 'Embedding', pageCount: null }),
      aDocument({ id: 'c', fileName: 'broken.pdf', status: 'Failed', error: 'Parser was down.' }),
    ]);

    // Name, status, pages, size: the first element of a cell (the name, the chip) or its text.
    const cells = rows().map((row) =>
      [...row.querySelectorAll('td')]
        .slice(0, 4)
        .map((td) => (td.firstElementChild ?? td).textContent?.trim()),
    );
    expect(cells).toEqual([
      ['ready.pdf', 'Ready', '12', '2.3 MB'],
      ['busy.pdf', 'Embedding', '–', '2.3 MB'],
      ['broken.pdf', 'Failed', '12', '2.3 MB'],
    ]);
    expect(rows()[2].textContent).toContain('Parser was down.');
  });

  it('offers retry for failed documents only, and delete for all, to admins', async () => {
    await render([aDocument({ id: 'a' }), aDocument({ id: 'b', status: 'Failed', error: 'x' })]);

    expect(buttons(rows()[0])).toEqual(['Delete']);
    expect(buttons(rows()[1])).toEqual(['Retry', 'Delete']);
  });

  it('shows normal users no actions', async () => {
    await render([aDocument({ status: 'Failed', error: 'x' })], { admin: false });

    expect(buttons(rows()[0])).toEqual([]);
  });

  it('deletes only after the user confirms', async () => {
    await render([aDocument({ id: 'a' })]);
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const deleteButton = page.querySelector<HTMLButtonElement>('[aria-label="Delete report.pdf"]')!;

    deleteButton.click();
    http.expectNone({ method: 'DELETE' });

    confirm.mockReturnValue(true);
    deleteButton.click();
    http.expectOne({ method: 'DELETE', url: '/api/v1/documents/a' }).flush(null);
    (await nextListRequest(http)).flush(pageOf([]));
  });

  it('uploads the PDFs dropped on the page', async () => {
    await render([]);
    const drop = new Event('drop', { cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', {
      value: { files: [new File(['%PDF-'], 'new.pdf', { type: 'application/pdf' })] },
    });

    page.querySelector('.border-dashed')!.dispatchEvent(drop);

    expect(drop.defaultPrevented).toBe(true);
    const upload = http.expectOne({ method: 'POST', url: '/api/v1/documents' });
    expect(((upload.request.body as FormData).get('file') as File).name).toBe('new.pdf');
    upload.flush({ id: 'n', status: 'Uploaded' });
    (await nextListRequest(http)).flush(pageOf([]));
  });

  it('shows a live list, and a Refresh button only without live updates', async () => {
    await render([], { connection: 'live' });
    expect(page.textContent).toContain('Live');
    expect(page.textContent).not.toContain('Refresh');

    TestBed.resetTestingModule();
    await render([], { connection: 'offline' });
    expect(page.textContent).toContain('Refresh');
  });

  it('shows the embedding progress under the chip', async () => {
    await render([aDocument({ id: 'a', status: 'Chunking' })]);

    realtime.statuses.next({ documentId: 'a', status: 'Embedding', progress: 0, error: null });
    await fixture.whenStable();

    const bar = rows()[0].querySelector('ui-progress');
    expect(bar?.getAttribute('aria-valuenow')).toBe('0');
    expect(rows()[0].textContent).toContain('Embedding');
  });

  it('says so when there are no documents yet', async () => {
    await render([]);

    expect(page.textContent).toContain('No documents yet.');
  });

  it.each([
    [500, '1 KB'],
    [2_400_000, '2.3 MB'],
  ])('shows %i bytes as %s', (bytes, text) => {
    expect(formatSize(bytes)).toBe(text);
  });
});
