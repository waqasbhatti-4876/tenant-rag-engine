import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { Mock } from 'vitest';
import type { SavedCitation } from '../../core/api/api-types';
import { aCitation } from '../chat/chat.testing';
import { PDF_OPENER, PdfDocuments } from './pdf-documents';
import { PdfViewer } from './pdf-viewer';
import { type Drawing, fakePdf } from './viewer.testing';

describe('PdfViewer', () => {
  let fixture: ComponentFixture<PdfViewer>;
  let http: HttpTestingController;
  let pdf: ReturnType<typeof fakePdf>;
  let scrolled: Mock<Element['scrollIntoView']>;

  beforeEach(() => {
    scrolled = vi.fn<Element['scrollIntoView']>();
    Element.prototype.scrollIntoView = scrolled; // jsdom has no layout
  });

  afterEach(() => http.verify());

  async function render(
    citation: SavedCitation = aCitation(),
    numPages = 12,
    drawing: Drawing = 'done',
  ): Promise<void> {
    pdf = fakePdf(numPages, drawing);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        PdfDocuments,
        { provide: PDF_OPENER, useValue: () => Promise.resolve(pdf.document) },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PdfViewer);
    fixture.componentRef.setInput('citation', citation);
    await download(citation.documentId!);
    await vi.waitFor(() => expect(label()).toContain(' of '));
  }

  /**
   * Answers the viewer's download. Not after whenStable(): the page is not stable while the
   * document loads, so that would wait for ever.
   */
  async function download(documentId: string, fail = false): Promise<void> {
    TestBed.tick();
    const request = await vi.waitFor(() => http.expectOne(`/api/v1/documents/${documentId}/file`));
    if (fail) {
      request.flush(null, { status: 404, statusText: 'Not Found' });
    } else {
      request.flush(new ArrayBuffer(8));
    }
  }

  const element = () => fixture.nativeElement as HTMLElement;
  const label = () => element().querySelector('[aria-live]')?.textContent?.trim();
  const highlights = () => [...element().querySelectorAll<HTMLElement>('[data-highlight]')];
  const button = (name: string) =>
    element().querySelector<HTMLButtonElement>(`button[aria-label="${name}"]`)!;

  async function click(name: string): Promise<void> {
    button(name).click();
    await fixture.whenStable();
  }

  it('opens the cited page, with the cited passage highlighted where it is', async () => {
    await render();

    expect(label()).toBe('Page 4 of 12');
    expect(element().querySelector('h2')?.textContent?.trim()).toBe('report.pdf');
    await vi.waitFor(() => expect(highlights()).toHaveLength(1));
    // The box { x: 72, y: 400, width: 450, height: 90 } on a page of 612 × 792 points:
    const box = highlights()[0].style;
    expect(parseFloat(box.left)).toBeCloseTo((72 / 612) * 100);
    expect(parseFloat(box.top)).toBeCloseTo((400 / 792) * 100);
    expect(parseFloat(box.width)).toBeCloseTo((450 / 612) * 100);
    expect(parseFloat(box.height)).toBeCloseTo((90 / 792) * 100);
    expect(pdf.drawn).toEqual([4]);
  });

  it('scrolls the highlight into view', async () => {
    await render();

    await vi.waitFor(() => expect(scrolled).toHaveBeenCalled());
    expect(scrolled.mock.contexts[0]).toBe(highlights()[0]);
  });

  it('pages through the document; a highlight shows on its own page only', async () => {
    await render(
      aCitation({
        boundingBoxes: [
          { page: 4, x: 72, y: 700, width: 450, height: 60 },
          { page: 5, x: 72, y: 40, width: 450, height: 30 }, // the passage goes on
        ],
      }),
    );

    await click('Next page');
    expect(label()).toBe('Page 5 of 12');
    await vi.waitFor(() => expect(pdf.drawn).toEqual([4, 5]));
    await vi.waitFor(() => expect(highlights()).toHaveLength(1));
    expect(parseFloat(highlights()[0].style.top)).toBeCloseTo((40 / 792) * 100);

    await click('Previous page');
    await click('Previous page');
    expect(label()).toBe('Page 3 of 12');
    await vi.waitFor(() => expect(pdf.drawn).toEqual([4, 5, 4, 3]));
    expect(highlights()).toHaveLength(0);
  });

  it('cannot page before the first page or after the last', async () => {
    await render(aCitation({ page: 1, boundingBoxes: [] }), 1);

    expect(button('Previous page').disabled).toBe(true);
    expect(button('Next page').disabled).toBe(true);
  });

  it('goes to the page of another citation, and downloads each document once', async () => {
    await render();

    fixture.componentRef.setInput('citation', aCitation({ n: 2, page: 9, boundingBoxes: [] }));
    await fixture.whenStable();
    expect(label()).toBe('Page 9 of 12');
    http.expectNone('/api/v1/documents/d1/file');

    fixture.componentRef.setInput('citation', aCitation({ documentId: 'd2', page: 2 }));
    await download('d2');
    await vi.waitFor(() => expect(label()).toBe('Page 2 of 12'));
  });

  it('stops drawing a page when another one is asked for', async () => {
    await render(aCitation(), 12, 'hangs');
    await vi.waitFor(() => expect(pdf.drawn).toEqual([4]));

    await click('Next page');

    await vi.waitFor(() => expect(pdf.drawn).toEqual([4, 5]));
    expect(pdf.cancelled).toEqual([4]);
  });

  it('says so when a page cannot be drawn', async () => {
    await render(aCitation(), 12, 'fails');

    await vi.waitFor(() => expect(element().textContent).toContain('Could not open the document'));
  });

  it('says so when the document cannot be opened', async () => {
    pdf = fakePdf();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        PdfDocuments,
        { provide: PDF_OPENER, useValue: () => Promise.resolve(pdf.document) },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PdfViewer);
    fixture.componentRef.setInput('citation', aCitation());

    await download('d1', true);

    await vi.waitFor(() => expect(element().textContent).toContain('Could not open the document'));
  });

  it('closes with its button and with Escape, which works at once', async () => {
    await render();
    let closed = 0;
    fixture.componentInstance.closed.subscribe(() => closed++);

    await click('Close the document');
    expect(document.activeElement).toBe(button('Close the document')); // focus moved in on open
    document.activeElement!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );

    expect(closed).toBe(2);
  });
});
