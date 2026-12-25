import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  output,
  resource,
  signal,
  viewChild,
} from '@angular/core';
import type { SavedCitation } from '../../core/api/api-types';
import { Alert, Button, Spinner } from '../../shared/ui';
import { type PdfDocument, PdfDocuments, type PdfPage, type PdfRenderTask } from './pdf-documents';

/** One drawing of a page; stopped when a newer page or document replaces it. */
interface Run {
  stopped: boolean;
  task?: PdfRenderTask;
}

/** A highlight in percent of the page, so it stays in place at every size (06 §5). */
interface Highlight {
  left: number;
  top: number;
  width: number;
  height: number;
}

/**
 * The cited page of a document, with the cited passages highlighted (06 §5). One page at a time,
 * as wide as the panel; the user can page through the rest.
 */
@Component({
  selector: 'app-pdf-viewer',
  imports: [Alert, Button, Spinner],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'flex min-h-0 flex-col bg-surface',
    role: 'region',
    '[attr.aria-label]': '"Source: " + citation().fileName',
    '(keydown.escape)': 'closed.emit()',
  },
  template: `
    <header class="flex items-center gap-1 border-b border-line px-3 py-2">
      <h2 class="min-w-0 flex-1 truncate text-sm font-medium" [title]="citation().fileName">
        {{ citation().fileName }}
      </h2>
      <button
        uiButton
        variant="ghost"
        size="sm"
        aria-label="Previous page"
        [disabled]="page() <= 1"
        (click)="page.set(page() - 1)"
      >
        ‹
      </button>
      <span class="text-sm tabular-nums text-ink-muted" aria-live="polite">{{ pageLabel() }}</span>
      <button
        uiButton
        variant="ghost"
        size="sm"
        aria-label="Next page"
        [disabled]="onLastPage()"
        (click)="page.set(page() + 1)"
      >
        ›
      </button>
      <button
        #close
        uiButton
        variant="ghost"
        size="sm"
        aria-label="Close the document"
        (click)="closed.emit()"
      >
        ✕
      </button>
    </header>

    <div class="min-h-0 flex-1 overflow-auto bg-canvas p-3">
      @if (failed()) {
        <ui-alert tone="error">Could not open the document. It may have been deleted.</ui-alert>
      } @else {
        @if (pdf.isLoading()) {
          <div class="flex justify-center py-8"><ui-spinner /></div>
        }
        <div class="relative shadow-sm" [class.invisible]="pdf.isLoading()">
          <canvas #canvas class="block h-auto w-full bg-white"></canvas>
          @for (box of highlights(); track $index) {
            <div
              data-highlight
              class="pointer-events-none absolute rounded-sm bg-highlight/25 ring-1 ring-highlight animate-cite-flash motion-reduce:animate-none"
              [style.left.%]="box.left"
              [style.top.%]="box.top"
              [style.width.%]="box.width"
              [style.height.%]="box.height"
            ></div>
          }
        </div>
      }
    </div>
  `,
})
export class PdfViewer {
  /** What to show: its document, its page and its boxes. Not a removed source (no document). */
  readonly citation = input.required<SavedCitation>();
  readonly closed = output<void>();

  private readonly documents = inject(PdfDocuments);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly canvas = viewChild<ElementRef<HTMLCanvasElement>>('canvas');
  private readonly closeButton = viewChild.required('close', { read: ElementRef });

  protected readonly pdf = resource({
    params: () => this.citation().documentId ?? undefined,
    loader: ({ params }) => this.documents.open(params),
  });

  /** The page shown: the cited one, until the user pages on. A new citation goes to its page. */
  protected readonly page = linkedSignal(() => this.citation().page);
  protected readonly pageCount = computed(() =>
    this.pdf.hasValue() ? this.pdf.value().numPages : null,
  );
  protected readonly onLastPage = computed(() => this.page() >= (this.pageCount() ?? 0));
  protected readonly pageLabel = computed(() => {
    const count = this.pageCount();
    return count === null ? `Page ${this.page()}` : `Page ${this.page()} of ${count}`;
  });

  /** The shown page's size in points, once it is loaded. */
  private readonly pageSize = signal<{ width: number; height: number } | null>(null);
  private readonly renderFailed = linkedSignal({ source: this.citation, computation: () => false });
  protected readonly failed = computed(() => this.pdf.error() !== undefined || this.renderFailed());

  /** The boxes on the shown page (a passage can go on over the next page). */
  protected readonly highlights = computed<Highlight[]>(() => {
    const size = this.pageSize();
    if (size === null) {
      return [];
    }
    return this.citation()
      .boundingBoxes.filter((box) => box.page === this.page())
      .map((box) => ({
        left: (box.x / size.width) * 100,
        top: (box.y / size.height) * 100,
        width: (box.width / size.width) * 100,
        height: (box.height / size.height) * 100,
      }));
  });

  constructor() {
    // Focus moves into the panel, so Escape closes it at once (06 §9).
    afterNextRender(() => this.closeButton().nativeElement.focus());

    effect((onCleanup) => {
      const canvas = this.canvas()?.nativeElement;
      const pageNumber = this.page();
      if (!this.pdf.hasValue() || canvas === undefined) {
        return;
      }
      const run: Run = { stopped: false };
      onCleanup(() => {
        run.stopped = true;
        run.task?.cancel(); // a newer page or document replaces this one
      });
      this.pageSize.set(null);
      void this.show(this.pdf.value(), pageNumber, canvas, run);
    });
  }

  private async show(
    pdf: PdfDocument,
    pageNumber: number,
    canvas: HTMLCanvasElement,
    run: Run,
  ): Promise<void> {
    try {
      const page = await pdf.getPage(pageNumber);
      if (run.stopped) {
        return;
      }
      run.task = this.draw(page, canvas);
      await run.task.promise;
      if (!run.stopped) {
        this.showHighlight();
      }
    } catch {
      if (!run.stopped) {
        this.renderFailed.set(true);
      }
    }
  }

  private draw(page: PdfPage, canvas: HTMLCanvasElement): PdfRenderTask {
    this.pageSize.set({ width: page.width, height: page.height });
    // As many canvas pixels as the page has on this screen: sharp, and no bigger than needed.
    const shown = canvas.clientWidth || page.width;
    const scale = (shown / page.width) * devicePixelRatio;
    canvas.width = Math.floor(page.width * scale);
    canvas.height = Math.floor(page.height * scale);
    return page.render(canvas, scale);
  }

  /** The first highlight into view, once it is on the page. */
  private showHighlight(): void {
    afterNextRender(
      () => this.host.querySelector('[data-highlight]')?.scrollIntoView({ block: 'center' }),
      { injector: this.injector },
    );
  }
}
