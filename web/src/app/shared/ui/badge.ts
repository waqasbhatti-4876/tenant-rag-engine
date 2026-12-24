import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type BadgeTone = 'neutral' | 'info' | 'success' | 'error';

const tones: Record<BadgeTone, string> = {
  neutral: 'bg-canvas text-ink-muted ring-line',
  info: 'bg-brand-50 text-brand-700 ring-brand-100',
  success: 'bg-green-50 text-green-800 ring-green-200',
  error: 'bg-red-50 text-red-800 ring-red-200',
};

/** A small rounded label, such as a document's status: <ui-badge tone="success">Ready</ui-badge>. */
@Component({
  selector: 'ui-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class]': 'classes()' },
  template: `<ng-content />`,
})
export class Badge {
  readonly tone = input<BadgeTone>('neutral');

  protected readonly classes = computed(
    () =>
      'inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-xs font-medium ring-1 ring-inset ' +
      tones[this.tone()],
  );
}
