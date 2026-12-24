import { ChangeDetectionStrategy, Component, computed, effect, input, signal } from '@angular/core';

/** Users who ask their system for less motion get the text at once. */
function prefersReducedMotion(): boolean {
  return typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
}

/**
 * Text that types itself out, for an answer that streams in: tokens arrive in bursts, and this
 * shows them a few characters per frame instead. The further behind it is, the faster it types,
 * so it never lags the stream by more than a moment. With animate off it shows the text at once.
 */
@Component({
  selector: 'ui-typed-text',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'whitespace-pre-wrap' },
  // Text and caret in elements of their own: whitespace between elements is dropped, so the
  // formatting of this template does not add spaces to a text that keeps its whitespace.
  template: `
    <span>{{ shown() }}</span>
    @if (typing()) {
      <span
        class="ml-0.5 inline-block h-4 w-1.5 translate-y-0.5 animate-pulse bg-ink-muted"
        aria-hidden="true"
      ></span>
    }
  `,
})
export class TypedText {
  readonly text = input.required<string>();
  /** Off for text that is already complete, such as a saved answer. */
  readonly animate = input(true);

  private readonly reducedMotion = prefersReducedMotion();
  /** How many characters are shown. */
  private readonly count = signal(0);

  protected readonly typing = computed(
    () => this.animate() && !this.reducedMotion && this.count() < this.text().length,
  );

  protected readonly shown = computed(() =>
    this.animate() && !this.reducedMotion ? this.text().slice(0, this.count()) : this.text(),
  );

  constructor() {
    // One step per frame while behind. Reading count here runs this again after each step
    // (typing alone would not: it stays true while typing, and an unchanged value notifies nobody).
    effect((onCleanup) => {
      const count = this.count();
      if (!this.typing()) {
        return;
      }
      const frame = requestAnimationFrame(() => {
        const behind = this.text().length - count;
        this.count.set(count + Math.ceil(behind / 8));
      });
      onCleanup(() => cancelAnimationFrame(frame));
    });
  }
}
