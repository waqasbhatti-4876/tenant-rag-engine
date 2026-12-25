import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type ProgressTone = 'brand' | 'warning' | 'error';

/** The bar and its track: a lighter step of the same colour, so the state reads across the bar. */
const tones: Record<ProgressTone, { track: string; bar: string }> = {
  brand: { track: 'bg-line', bar: 'bg-brand-600' },
  warning: { track: 'bg-amber-100', bar: 'bg-amber-500' },
  error: { track: 'bg-red-100', bar: 'bg-red-600' },
};

/** A thin progress bar for a value from 0 to 1, announced to screen readers as a percentage. */
@Component({
  selector: 'ui-progress',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class]': '"block h-1.5 w-full overflow-hidden rounded-full " + colours().track',
    role: 'progressbar',
    'aria-valuemin': '0',
    'aria-valuemax': '100',
    '[attr.aria-valuenow]': 'percent()',
    '[attr.aria-label]': 'label()',
  },
  template: `<div
    class="h-full transition-[width]"
    [class]="colours().bar"
    [style.width.%]="percent()"
  ></div>`,
})
export class Progress {
  readonly value = input.required<number>();
  readonly label = input<string>();
  readonly tone = input<ProgressTone>('brand');

  protected readonly colours = computed(() => tones[this.tone()]);

  protected readonly percent = computed(() =>
    Math.round(Math.min(1, Math.max(0, this.value())) * 100),
  );
}
