import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { DocumentPage } from '../../core/api/api-types';
import { DocumentsStore, MAX_UPLOAD_BYTES } from './documents.store';
import { aDocument, nextListRequest, pageOf } from './documents.testing';
import { RealtimeService } from '../../core/realtime/realtime.service';
import { fakeRealtime } from '../../core/realtime/realtime.testing';

const pdf = (name = 'report.pdf', size = 1000) =>
  new File([new Uint8Array(size)], name, { type: 'application/pdf' });

describe('DocumentsStore', () => {
  let http: HttpTestingController;
  let store: DocumentsStore;
  let realtime: ReturnType<typeof fakeRealtime>;

  beforeEach(() => {
    realtime = fakeRealtime();
    TestBed.configureTestingModule({
      providers: [
        DocumentsStore,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RealtimeService, useValue: realtime.service },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(DocumentsStore);
  });

  afterEach(() => http.verify());

  /** Answers the next list request, which must ask for this page. */
  async function answerList(page: number, result: DocumentPage): Promise<void> {
    const request = await nextListRequest(http);
    expect(request.request.params.get('page')).toBe(String(page));
    request.flush(result);
  }

  it('loads a page of documents', async () => {
    const done = store.load(1);
    await answerList(1, pageOf([aDocument()], 45));
    await done;

    expect(store.documents()).toEqual([aDocument()]);
    expect(store.total()).toBe(45);
    expect(store.lastPage()).toBe(3);
  });

  it('goes back a page when the last document of a later page is gone', async () => {
    const done = store.load(3);
    await answerList(3, pageOf([], 40));
    await answerList(2, pageOf([aDocument()], 40));
    await done;

    expect(store.page()).toBe(2);
  });

  it('refuses a file that is not a PDF, or too large, without sending it', async () => {
    await store.upload([
      new File(['x'], 'notes.txt', { type: 'text/plain' }),
      pdf('huge.pdf', MAX_UPLOAD_BYTES + 1),
    ]);

    expect(store.uploads().map((u) => u.error)).toEqual([
      'This file is not a PDF.',
      'This file is larger than 50 MB.',
    ]);
    http.expectNone('/api/v1/documents');
  });

  it('shows the progress of an upload, then the new document', async () => {
    const done = store.upload([pdf()]);

    const request = http.expectOne((r) => r.method === 'POST');
    expect((request.request.body as FormData).get('file')).toBeInstanceOf(File);
    request.event({ type: HttpEventType.UploadProgress, loaded: 250, total: 1000 });
    expect(store.uploads()[0].progress).toBe(0.25);

    request.flush({ id: 'd1', status: 'Uploaded' }, { status: 202, statusText: 'Accepted' });
    await answerList(1, pageOf([aDocument({ status: 'Uploaded' })]));
    await done;

    expect(store.uploads()).toEqual([]);
    expect(store.documents()[0].status).toBe('Uploaded');
  });

  it.each([
    [409, 'This file was already uploaded.'],
    [413, 'This file is larger than 50 MB.'],
    [415, 'This file is not a PDF.'],
    [500, 'The upload failed. Please try again.'],
  ])('keeps a refused upload with the reason (%i) until dismissed', async (status, message) => {
    const done = store.upload([pdf()]);
    http.expectOne((r) => r.method === 'POST').flush(null, { status, statusText: 'Refused' });
    await done;

    expect(store.uploads()[0].error).toBe(message);

    store.dismiss(store.uploads()[0].key);
    expect(store.uploads()).toEqual([]);
  });

  it('retries a failed document, then shows the list again', async () => {
    const done = store.retry('d1');
    http.expectOne({ method: 'POST', url: '/api/v1/documents/d1/retry' }).flush(null);
    await answerList(1, pageOf([aDocument({ status: 'Uploaded' })]));
    await done;

    expect(store.documents()[0].status).toBe('Uploaded');
  });

  it('deletes a document, and says so when that fails', async () => {
    const done = store.remove('d1');
    http
      .expectOne({ method: 'DELETE', url: '/api/v1/documents/d1' })
      .flush(null, { status: 500, statusText: 'Error' });
    await answerList(1, pageOf([aDocument()]));
    await done;

    expect(store.error()).toBe('The document could not be deleted.');
  });

  describe('live status', () => {
    beforeEach(async () => {
      const done = store.load(1);
      await answerList(1, pageOf([aDocument({ id: 'd1', status: 'Chunking', pageCount: 12 })]));
      await done;
    });

    it('updates a row in place, with the embedding progress', () => {
      realtime.statuses.next({ documentId: 'd1', status: 'Embedding', progress: 0.4, error: null });

      expect(store.documents()[0].status).toBe('Embedding');
      expect(store.progress().get('d1')).toBe(0.4);
      http.expectNone('/api/v1/documents');
    });

    it('shows why a document failed, without its old progress', () => {
      realtime.statuses.next({ documentId: 'd1', status: 'Embedding', progress: 0.4, error: null });
      realtime.statuses.next({
        documentId: 'd1',
        status: 'Failed',
        progress: null,
        error: 'Bad PDF.',
      });

      expect(store.documents()[0]).toMatchObject({ status: 'Failed', error: 'Bad PDF.' });
      expect(store.progress().has('d1')).toBe(false);
    });

    it('loads the page again when a document is ready, for its page count', async () => {
      realtime.statuses.next({ documentId: 'd1', status: 'Ready', progress: 1, error: null });

      await answerList(1, pageOf([aDocument({ id: 'd1' })]));
      expect(store.progress().has('d1')).toBe(false);
    });

    it('loads the page again for a document uploaded elsewhere', async () => {
      realtime.statuses.next({
        documentId: 'new',
        status: 'Uploaded',
        progress: null,
        error: null,
      });

      await answerList(1, pageOf([aDocument({ id: 'new' }), aDocument({ id: 'd1' })]));
    });

    it('loads the page again after a reconnect, as events may have been missed', async () => {
      realtime.reconnects.next();

      await answerList(1, pageOf([aDocument({ id: 'd1' })]));
    });
  });
});
