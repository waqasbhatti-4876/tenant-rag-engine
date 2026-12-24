import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** A spinning ring. Decorative: the element that is busy sets aria-busy. */
@Component({
  selector: 'ui-spinner',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-block', 'aria-hidden': 'true' },
  template: `<svg
    class="animate-spin"
    [class]="size() === 'sm' ? 'size-4' : 'size-6'"
    viewBox="0 0 24 24"
    fill="none"
  >
    <circle class="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" stroke-width="4" />
    <path class="opacity-75" fill="currentColor" d="M4 12a8 8 0 0 1 8-8v4a4 4 0 0 0-4 4H4z" />
  </svg>`,
})
export class Spinner {
  readonly size = input<'sm' | 'md'>('md');
}
