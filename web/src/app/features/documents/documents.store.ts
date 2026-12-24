import { HttpClient, HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, lastValueFrom, Observable, tap } from 'rxjs';
import type { DocumentPage, DocumentSummary } from '../../core/api/api-types';
import { DocumentStatusMessage, RealtimeService } from '../../core/realtime/realtime.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

/** The Api's limit (03 §3), checked here too so a 300 MB file is not sent only to be refused. */
export const MAX_UPLOAD_BYTES = 50 * 1024 * 1024;
export const PAGE_SIZE = 20;

/** A file on its way up, or one that was refused (then it stays, with the reason, until dismissed). */
export interface Upload {
  key: number;
  fileName: string;
  /** 0 to 1. */
  progress: number;
  error: string | null;
}

/**
 * The documents page's state (06 §1): one page of the tenant's documents and the uploads, kept
 * up to date by the status events of the tenant (05 §6.3).
 */
@Injectable()
export class DocumentsStore {
  private readonly http = inject(HttpClient);
  private readonly realtime = inject(RealtimeService);
  private nextKey = 0;

  readonly documents = signal<DocumentSummary[]>([]);
  readonly total = signal(0);
  readonly page = signal(1);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly uploads = signal<Upload[]>([]);
  /** Embedding progress (0 to 1) by document id, from the status events. */
  readonly progress = signal<ReadonlyMap<string, number>>(new Map());

  readonly lastPage = computed(() => Math.max(1, Math.ceil(this.total() / PAGE_SIZE)));

  constructor() {
    // takeUntilDestroyed: the page provides this store, so it ends when the page closes.
    this.realtime.documentStatus$.pipe(takeUntilDestroyed()).subscribe((m) => this.apply(m));
    this.realtime.reconnected$.pipe(takeUntilDestroyed()).subscribe(() => void this.load());
  }

  async load(page = this.page()): Promise<void> {
    this.loading.set(true);
    try {
      const result = await firstValueFrom(
        this.http.get<DocumentPage>('/api/v1/documents', {
          params: { page, pageSize: PAGE_SIZE },
        }),
      );

      // The last document of a later page was deleted: show the page before it.
      if (result.items.length === 0 && page > 1) {
        await this.load(page - 1);
        return;
      }

      this.documents.set(result.items);
      this.total.set(result.total);
      this.page.set(page);
      this.error.set(null);
    } catch {
      this.error.set('The documents could not be loaded. Try again.');
    } finally {
      this.loading.set(false);
    }
  }

  /** One file after the other: each may be 50 MB. The list reloads after each accepted file. */
  async upload(files: readonly File[]): Promise<void> {
    const queued = files.map((file) => ({ file, key: this.nextKey++ }));
    this.uploads.update((list) => [
      ...list,
      ...queued.map(({ file, key }) => ({
        key,
        fileName: file.name,
        progress: 0,
        error: refusedLocally(file),
      })),
    ]);

    for (const { file, key } of queued) {
      if (refusedLocally(file) === null) {
        await this.uploadOne(file, key);
      }
    }
  }

  dismiss(key: number): void {
    this.uploads.update((list) => list.filter((u) => u.key !== key));
  }

  async retry(id: string): Promise<void> {
    await this.change(
      this.http.post(`/api/v1/documents/${id}/retry`, null),
      'The document could not be retried.',
    );
  }

  async remove(id: string): Promise<void> {
    await this.change(
      this.http.delete(`/api/v1/documents/${id}`),
      'The document could not be deleted.',
    );
  }

  private async uploadOne(file: File, key: number): Promise<void> {
    const body = new FormData();
    body.append('file', file, file.name);
    try {
      await lastValueFrom(
        this.http.post('/api/v1/documents', body, { reportProgress: true, observe: 'events' }).pipe(
          tap((event) => {
            if (event.type === HttpEventType.UploadProgress && event.total) {
              this.updateUpload(key, { progress: event.loaded / event.total });
            }
          }),
        ),
      );
      this.dismiss(key);
      await this.load(1); // newest first: the new document is on page 1
    } catch (error) {
      this.updateUpload(key, { error: uploadMessage(error) });
    }
  }

  /** A retry or delete, then the list again (also after a failure: someone else may have acted). */
  private async change(request: Observable<unknown>, failed: string): Promise<void> {
    try {
      await firstValueFrom(request);
      await this.load();
    } catch {
      await this.load();
      this.error.set(failed);
    }
  }
  /** One status event: updated in place, or the page loads again when the row needs more. */
  private apply(message: DocumentStatusMessage): void {
    this.progress.update((progress) => {
      const next = new Map(progress);
      if (message.status === 'Embedding' && message.progress !== null) {
        next.set(message.documentId, message.progress);
      } else {
        next.delete(message.documentId);
      }
      return next;
    });

    // Not on this page (uploaded in another tab), or Ready (now with its page count and time).
    const known = this.documents().some((d) => d.id === message.documentId);
    if (!known || message.status === 'Ready') {
      void this.load();
      return;
    }

    this.documents.update((list) =>
      list.map((d) =>
        d.id === message.documentId ? { ...d, status: message.status, error: message.error } : d,
      ),
    );
  }

  private updateUpload(key: number, change: Partial<Upload>): void {
    this.uploads.update((list) => list.map((u) => (u.key === key ? { ...u, ...change } : u)));
  }
}

function refusedLocally(file: File): string | null {
  if (!file.name.toLowerCase().endsWith('.pdf') && file.type !== 'application/pdf') {
    return 'This file is not a PDF.';
  }

  return file.size > MAX_UPLOAD_BYTES ? 'This file is larger than 50 MB.' : null;
}

function uploadMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.status) {
      case 409:
        return 'This file was already uploaded.';
      case 413:
        return 'This file is larger than 50 MB.';
      case 415:
        return 'This file is not a PDF.';
      case 0:
        return 'The server cannot be reached. Check your connection.';
    }
  }

  return 'The upload failed. Please try again.';
}
