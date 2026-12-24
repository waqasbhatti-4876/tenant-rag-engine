import { Directive, input } from '@angular/core';

/** Styles a native <input> or <textarea>: <input uiInput [invalid]="…">. */
@Directive({
  selector: 'input[uiInput], textarea[uiInput]',
  host: {
    class:
      'block w-full rounded-control border bg-surface px-3 py-2 text-sm text-ink ' +
      'placeholder:text-ink-muted disabled:opacity-60',
    '[class.border-line]': '!invalid()',
    '[class.border-red-500]': 'invalid()',
    '[attr.aria-invalid]': 'invalid() || null',
  },
})
export class Input {
  readonly invalid = input(false);
}
