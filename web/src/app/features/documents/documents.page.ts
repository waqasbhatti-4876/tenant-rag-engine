import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import type { DocumentStatus, DocumentSummary } from '../../core/api/api-types';
import { AuthService } from '../../core/auth/auth.service';
import { Alert, Badge, type BadgeTone, Button, Card, Progress } from '../../shared/ui';
import { DocumentsStore, PAGE_SIZE } from './documents.store';
import { RealtimeService } from '../../core/realtime/realtime.service';

/** The chip for each status (03 §2). Everything before Ready is still being processed. */
export const statusChips: Record<DocumentStatus, { label: string; tone: BadgeTone }> = {
  Uploaded: { label: 'Queued', tone: 'info' },
  Parsing: { label: 'Parsing', tone: 'info' },
  Chunking: { label: 'Chunking', tone: 'info' },
  Embedding: { label: 'Embedding', tone: 'info' },
  Ready: { label: 'Ready', tone: 'success' },
  Failed: { label: 'Failed', tone: 'error' },
};

export function formatSize(bytes: number): string {
  return bytes < 1024 * 1024
    ? `${Math.max(1, Math.round(bytes / 1024))} KB`
    : `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

@Component({
  selector: 'app-documents-page',
  imports: [DatePipe, Alert, Badge, Button, Card, Progress],
  providers: [DocumentsStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mb-4 flex items-center gap-3">
      <h1 class="text-2xl font-semibold">Documents</h1>
      <div class="ml-auto flex items-center gap-2 text-sm text-ink-muted" aria-live="polite">
        @switch (connection()) {
          @case ('live') {
            <span class="size-2 rounded-full bg-green-500" aria-hidden="true"></span>
            Live
          }
          @case ('reconnecting') {
            <span class="size-2 rounded-full bg-amber-500" aria-hidden="true"></span>
            Reconnecting…
          }
          @default {
            <!-- No live updates: the list only changes when loaded again. -->
            <button
              uiButton
              variant="ghost"
              size="sm"
              [loading]="store.loading()"
              (click)="store.load()"
            >
              Refresh
            </button>
          }
        }
      </div>
      <button uiButton size="sm" (click)="picker.click()">Upload PDFs</button>
      <input
        #picker
        type="file"
        accept="application/pdf,.pdf"
        multiple
        class="hidden"
        (change)="pick(picker)"
      />
    </div>

    <div
      class="mb-4 rounded-card border-2 border-dashed p-6 text-center text-sm text-ink-muted transition-colors"
      [class]="dragging() ? 'border-brand-500 bg-brand-50' : 'border-line'"
      (dragover)="dragOver($event)"
      (dragleave)="dragging.set(false)"
      (drop)="drop($event)"
    >
      Drop PDF files here, up to 50 MB each.
    </div>

    @for (upload of store.uploads(); track upload.key) {
      <div
        class="mb-2 flex items-center gap-3 rounded-control border border-line bg-surface px-4 py-2"
      >
        <span class="w-64 truncate text-sm">{{ upload.fileName }}</span>
        @if (upload.error) {
          <span class="flex-1 text-sm text-red-700" role="alert">{{ upload.error }}</span>
          <button uiButton variant="ghost" size="sm" (click)="store.dismiss(upload.key)">
            Dismiss
          </button>
        } @else {
          <ui-progress
            class="flex-1"
            [value]="upload.progress"
            [label]="'Uploading ' + upload.fileName"
          />
        }
      </div>
    }

    @if (store.error()) {
      <ui-alert tone="error" class="mb-4">{{ store.error() }}</ui-alert>
    }

    <ui-card class="relative overflow-x-auto p-0!">
      @if (store.documents().length === 0) {
        <p class="p-6 text-ink-muted">
          {{ store.loading() ? 'Loading…' : 'No documents yet. Upload a PDF to get started.' }}
        </p>
      } @else {
        <table class="w-full text-left text-sm">
          <thead class="border-b border-line text-ink-muted">
            <tr>
              <th scope="col" class="min-w-56 px-4 py-3 font-medium">Name</th>
              <th scope="col" class="px-4 py-3 font-medium">Status</th>
              <th scope="col" class="px-4 py-3 font-medium">Pages</th>
              <th scope="col" class="px-4 py-3 font-medium">Size</th>
              <th scope="col" class="px-4 py-3 font-medium">Uploaded</th>
              @if (isAdmin()) {
                <th scope="col" class="px-4 py-3"><span class="sr-only">Actions</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @for (document of store.documents(); track document.id) {
              <tr class="border-b border-line last:border-0">
                <td class="px-4 py-3">
                  <div class="font-medium text-ink">{{ document.fileName }}</div>
                  @if (document.error) {
                    <div class="mt-0.5 text-red-700">{{ document.error }}</div>
                  }
                </td>
                <td class="px-4 py-3">
                  <ui-badge [tone]="chip(document).tone">{{ chip(document).label }}</ui-badge>
                  @let progress = store.progress().get(document.id);
                  @if (progress !== undefined) {
                    <ui-progress
                      class="mt-1.5 w-24"
                      [value]="progress"
                      [label]="'Embedding ' + document.fileName"
                    />
                  }
                </td>
                <td class="px-4 py-3">{{ document.pageCount ?? '–' }}</td>
                <td class="px-4 py-3">{{ size(document.sizeBytes) }}</td>
                <td class="px-4 py-3">{{ document.createdAt | date: 'd MMM y, HH:mm' }}</td>
                @if (isAdmin()) {
                  <td class="px-4 py-3 text-right whitespace-nowrap">
                    @if (document.status === 'Failed') {
                      <button
                        uiButton
                        variant="secondary"
                        size="sm"
                        (click)="store.retry(document.id)"
                      >
                        Retry
                      </button>
                    }
                    <button
                      uiButton
                      variant="ghost"
                      size="sm"
                      [attr.aria-label]="'Delete ' + document.fileName"
                      (click)="confirmDelete(document)"
                    >
                      Delete
                    </button>
                  </td>
                }
              </tr>
            }
          </tbody>
        </table>
      }
    </ui-card>

    @if (store.lastPage() > 1) {
      <nav class="mt-4 flex items-center justify-end gap-3 text-sm" aria-label="Pages">
        <span class="text-ink-muted">{{ range() }}</span>
        <button
          uiButton
          variant="secondary"
          size="sm"
          [disabled]="store.page() === 1"
          (click)="store.load(store.page() - 1)"
        >
          Previous
        </button>
        <button
          uiButton
          variant="secondary"
          size="sm"
          [disabled]="store.page() === store.lastPage()"
          (click)="store.load(store.page() + 1)"
        >
          Next
        </button>
      </nav>
    }
  `,
})
export class DocumentsPage {
  protected readonly store = inject(DocumentsStore);
  protected readonly isAdmin = inject(AuthService).isAdmin;
  protected readonly connection = inject(RealtimeService).state;
  protected readonly dragging = signal(false);

  constructor() {
    void this.store.load(1);
  }

  protected chip(document: DocumentSummary) {
    return statusChips[document.status];
  }

  protected size(bytes: number): string {
    return formatSize(bytes);
  }

  protected range(): string {
    const first = (this.store.page() - 1) * PAGE_SIZE + 1;
    const last = Math.min(this.store.page() * PAGE_SIZE, this.store.total());
    return `${first}–${last} of ${this.store.total()}`;
  }

  protected pick(picker: HTMLInputElement): void {
    void this.store.upload([...(picker.files ?? [])]);
    picker.value = ''; // the same file can be picked again after a failure
  }

  protected dragOver(event: DragEvent): void {
    event.preventDefault(); // without this, the browser opens the dropped PDF itself
    this.dragging.set(true);
  }

  protected drop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    const files = [...(event.dataTransfer?.files ?? [])];
    if (files.length > 0) {
      void this.store.upload(files);
    }
  }

  protected confirmDelete(document: DocumentSummary): void {
    const message =
      `Delete "${document.fileName}"? Its passages leave search at once; ` +
      'answers that cited it keep their text.';
    if (confirm(message)) {
      void this.store.remove(document.id);
    }
  }
}
