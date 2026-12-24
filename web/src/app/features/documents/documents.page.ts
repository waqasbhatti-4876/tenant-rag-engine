import { ChangeDetectionStrategy, Component } from '@angular/core';
import { Card } from '../../shared/ui';

@Component({
  selector: 'app-documents-page',
  imports: [Card],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Documents</h1>
    <ui-card>
      <p class="text-ink-muted">The document list and upload come in the next step.</p>
    </ui-card>
  `,
})
export class DocumentsPage {}
