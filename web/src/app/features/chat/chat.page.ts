import { ChangeDetectionStrategy, Component } from '@angular/core';
import { Card } from '../../shared/ui';

@Component({
  selector: 'app-chat-page',
  imports: [Card],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Chat</h1>
    <ui-card>
      <p class="text-ink-muted">Questions and streamed answers come in a later step.</p>
    </ui-card>
  `,
})
export class ChatPage {}
