import { ChangeDetectionStrategy, Component } from '@angular/core';

/** A white panel with a border: the container for forms, lists and empty states. */
@Component({
  selector: 'ui-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block rounded-card border border-line bg-surface p-6 shadow-sm' },
  template: `<ng-content />`,
})
export class Card {}
