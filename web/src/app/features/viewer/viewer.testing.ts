import type { PdfDocument } from './pdf-documents';

/** How drawing a page goes: it finishes, never finishes (to see it cancelled), or fails. */
export type Drawing = 'done' | 'hangs' | 'fails';

/** A PDF of US Letter pages (612 × 792 points) that records which pages were drawn. */
export function fakePdf(numPages = 12, drawing: Drawing = 'done') {
  const drawn: number[] = [];
  const cancelled: number[] = [];
  const finish: Record<Drawing, () => Promise<void>> = {
    done: () => Promise.resolve(),
    hangs: () => new Promise<void>(() => undefined),
    fails: () => Promise.reject(new Error('A broken page.')),
  };
  const document: PdfDocument = {
    numPages,
    getPage: (pageNumber) =>
      Promise.resolve({
        width: 612,
        height: 792,
        render: () => {
          drawn.push(pageNumber);
          return { promise: finish[drawing](), cancel: () => cancelled.push(pageNumber) };
        },
      }),
    destroy: () => Promise.resolve(),
  };
  return { document, drawn, cancelled };
}
