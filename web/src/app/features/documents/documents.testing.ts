import type { HttpTestingController, TestRequest } from '@angular/common/http/testing';
import type { DocumentPage, DocumentSummary } from '../../core/api/api-types';

// Test data and helpers for the documents specs (not a spec itself, so its tests don't run twice).

export function aDocument(change: Partial<DocumentSummary> = {}): DocumentSummary {
  return {
    id: 'd1',
    fileName: 'report.pdf',
    status: 'Ready',
    pageCount: 12,
    sizeBytes: 2_400_000,
    error: null,
    createdAt: '2026-12-24T10:15:00Z',
    readyAt: '2026-12-24T10:16:00Z',
    ...change,
  };
}

export const pageOf = (items: DocumentSummary[], total = items.length): DocumentPage => ({
  items,
  total,
});

/** Waits for the next list request (it is sent after an await) and returns it. */
export async function nextListRequest(http: HttpTestingController): Promise<TestRequest> {
  let request: TestRequest | undefined;
  await vi.waitFor(() => {
    const pending = http.match((r) => r.method === 'GET' && r.url === '/api/v1/documents');
    expect(pending).toHaveLength(1);
    request = pending[0];
  });
  return request!;
}
