import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PDF_OPENER, PdfDocuments } from './pdf-documents';
import { fakePdf } from './viewer.testing';

describe('PdfDocuments', () => {
  let http: HttpTestingController;
  let opener: ReturnType<typeof vi.fn>;
  let pdf: ReturnType<typeof fakePdf>;
  let injector: EnvironmentInjector;
  let documents: PdfDocuments;

  beforeEach(() => {
    pdf = fakePdf();
    opener = vi.fn(() => Promise.resolve(pdf.document));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PDF_OPENER, useValue: opener },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    // As on the chat page: the documents live as long as their injector.
    injector = createEnvironmentInjector([PdfDocuments], TestBed.inject(EnvironmentInjector));
    documents = injector.get(PdfDocuments);
  });

  afterEach(() => http.verify());

  it('downloads a document once, and opens its bytes', async () => {
    const first = documents.open('d1');
    const again = documents.open('d1');
    const request = http.expectOne('/api/v1/documents/d1/file');
    const bytes = new ArrayBuffer(8);
    request.flush(bytes);

    expect(await first).toBe(pdf.document);
    expect(await again).toBe(pdf.document);
    expect(request.request.responseType).toBe('arraybuffer');
    expect(opener).toHaveBeenCalledExactlyOnceWith(bytes);
  });

  it('tries again after a failed download', async () => {
    const failed = documents.open('d1');
    http
      .expectOne('/api/v1/documents/d1/file')
      .flush(null, { status: 404, statusText: 'Not Found' });
    await expect(failed).rejects.toBeDefined();

    const retried = documents.open('d1');
    http.expectOne('/api/v1/documents/d1/file').flush(new ArrayBuffer(8));

    expect(await retried).toBe(pdf.document);
  });

  it('frees the documents when the chat page goes', async () => {
    const destroy = vi.spyOn(pdf.document, 'destroy');
    const opened = documents.open('d1');
    http.expectOne('/api/v1/documents/d1/file').flush(new ArrayBuffer(8));
    await opened;

    injector.destroy();

    await vi.waitFor(() => expect(destroy).toHaveBeenCalled());
  });
});
