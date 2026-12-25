import { HttpClient } from '@angular/common/http';
import { DestroyRef, inject, Injectable, InjectionToken } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** The part of pdf.js the viewer uses (a PDFDocumentProxy), so tests can stand in for it. */
export interface PdfDocument {
  readonly numPages: number;
  getPage(pageNumber: number): Promise<PdfPage>;
  /** Frees the document in pdf.js's worker. */
  destroy(): Promise<void>;
}

export interface PdfPage {
  /** The size in PDF points: the unit of the bounding boxes. */
  readonly width: number;
  readonly height: number;
  /** Draws the page on the canvas, at this many canvas pixels per point. */
  render(canvas: HTMLCanvasElement, scale: number): PdfRenderTask;
}

export interface PdfRenderTask {
  readonly promise: Promise<void>;
  cancel(): void;
}

/** Opens a PDF from its bytes. pdf.js is loaded on first use, in a chunk of its own. */
export const PDF_OPENER = new InjectionToken<(data: ArrayBuffer) => Promise<PdfDocument>>(
  'PDF_OPENER',
  { providedIn: 'root', factory: () => openWithPdfJs },
);

async function openWithPdfJs(data: ArrayBuffer): Promise<PdfDocument> {
  const pdfjs = await import('pdfjs-dist');
  // The worker parses the PDF off the main thread; angular.json copies it to the site root.
  pdfjs.GlobalWorkerOptions.workerSrc = '/pdf.worker.min.mjs';
  const task = pdfjs.getDocument({ data });
  const pdf = await task.promise;
  return {
    numPages: pdf.numPages,
    getPage: async (pageNumber) => {
      const page = await pdf.getPage(pageNumber);
      const { width, height } = page.getViewport({ scale: 1 });
      return {
        width,
        height,
        render: (canvas, scale) => page.render({ canvas, viewport: page.getViewport({ scale }) }),
      };
    },
    destroy: () => task.destroy(), // in pdf.js 6 the loading task frees the document
  };
}

/**
 * The documents the viewer has opened, each downloaded once (06 §5). Provided by the chat page:
 * leaving it, or signing out, frees them, and nothing is kept for the next user of this tab.
 */
@Injectable()
export class PdfDocuments {
  private readonly http = inject(HttpClient);
  private readonly openPdf = inject(PDF_OPENER);
  private readonly opened = new Map<string, Promise<PdfDocument>>();

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      for (const pdf of this.opened.values()) {
        pdf.then((document) => document.destroy()).catch(() => undefined);
      }
    });
  }

  open(documentId: string): Promise<PdfDocument> {
    let pdf = this.opened.get(documentId);
    if (pdf === undefined) {
      pdf = this.download(documentId);
      this.opened.set(documentId, pdf);
      pdf.catch(() => this.opened.delete(documentId)); // the next click tries again
    }
    return pdf;
  }

  private async download(documentId: string): Promise<PdfDocument> {
    // Through HttpClient, so the token is added and a 401 signs out, as for every request.
    const data = await firstValueFrom(
      this.http.get(`/api/v1/documents/${documentId}/file`, { responseType: 'arraybuffer' }),
    );
    return this.openPdf(data);
  }
}
