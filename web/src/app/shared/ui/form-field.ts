import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * Label, control and message, always laid out the same way. The label wraps the projected
 * control, so clicking the label focuses it and screen readers read the label with it.
 */
@Component({
  selector: 'ui-form-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <label class="block">
      <span class="mb-1 block text-sm font-medium text-ink">{{ label() }}</span>
      <ng-content />
    </label>
    @if (error()) {
      <p class="mt-1 text-sm text-red-600" role="alert">{{ error() }}</p>
    } @else if (hint()) {
      <p class="mt-1 text-sm text-ink-muted">{{ hint() }}</p>
    }
  `,
})
export class FormField {
  readonly label = input.required<string>();
  readonly hint = input<string>();
  readonly error = input<string | null>();
}
