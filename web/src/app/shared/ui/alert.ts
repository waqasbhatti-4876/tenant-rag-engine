import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type AlertTone = 'info' | 'success' | 'warning' | 'error';

const tones: Record<AlertTone, string> = {
  info: 'border-brand-100 bg-brand-50 text-brand-700',
  success: 'border-green-200 bg-green-50 text-green-800',
  warning: 'border-amber-200 bg-amber-50 text-amber-900',
  error: 'border-red-200 bg-red-50 text-red-800',
};

/** A message box. Errors are announced at once (role="alert"), the others politely. */
@Component({
  selector: 'ui-alert',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class]': 'classes()',
    '[attr.role]': "tone() === 'error' ? 'alert' : 'status'",
  },
  template: `<ng-content />`,
})
export class Alert {
  readonly tone = input<AlertTone>('info');

  protected readonly classes = computed(
    () => `block rounded-control border px-4 py-3 text-sm ${tones[this.tone()]}`,
  );
}
