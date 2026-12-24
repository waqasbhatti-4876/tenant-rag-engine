import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** A thin progress bar for a value from 0 to 1, announced to screen readers as a percentage. */
@Component({
  selector: 'ui-progress',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'block h-1.5 w-full overflow-hidden rounded-full bg-line',
    role: 'progressbar',
    'aria-valuemin': '0',
    'aria-valuemax': '100',
    '[attr.aria-valuenow]': 'percent()',
    '[attr.aria-label]': 'label()',
  },
  template: `<div
    class="h-full bg-brand-600 transition-[width]"
    [style.width.%]="percent()"
  ></div>`,
})
export class Progress {
  readonly value = input.required<number>();
  readonly label = input<string>();

  protected readonly percent = computed(() =>
    Math.round(Math.min(1, Math.max(0, this.value())) * 100),
  );
}
