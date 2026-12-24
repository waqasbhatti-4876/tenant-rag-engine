import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  input,
  output,
} from '@angular/core';
import type { SavedCitation } from '../../core/api/api-types';
import { typewriter } from '../../shared/ui';
import { renderAnswer } from './answer-markdown';

/**
 * An answer as Markdown, with its citation chips. One streamed in types itself out (with a caret);
 * a saved one shows at once. Clicking a chip emits the source's number.
 */
@Component({
  selector: 'app-answer-text',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'answer block text-ink', '(click)': 'onClick($event)' },
  template: '',
})
export class AnswerText {
  readonly text = input.required<string>();
  readonly citations = input<readonly SavedCitation[]>([]);
  /** Off for an answer that is already complete, such as a saved one. */
  readonly animate = input(true);
  readonly cite = output<number>();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly typed = typewriter(this.text, this.animate);

  constructor() {
    // Rendered by hand, not with [innerHTML]: the HTML is already sanitized (answer-markdown.ts),
    // and the chips are buttons, which Angular's own sanitizer would remove.
    afterRenderEffect(() => {
      const content = renderAnswer(this.typed.shown(), this.citations());
      if (this.typed.typing()) {
        lastBlock(content).append(caret());
      }
      this.host.replaceChildren(content);
    });
  }

  protected onClick(event: MouseEvent): void {
    const chip = (event.target as Element).closest<HTMLElement>('button[data-cite]');
    if (chip) {
      this.cite.emit(Number(chip.dataset['cite']));
    }
  }
}

/** Where the caret goes: the end of the last paragraph or list item, not on a line of its own. */
function lastBlock(content: DocumentFragment): ParentNode {
  let block: ParentNode = content;
  while (block.lastElementChild && !block.lastElementChild.matches('button, code, br')) {
    block = block.lastElementChild;
  }
  return block;
}

function caret(): HTMLSpanElement {
  const span = document.createElement('span');
  span.setAttribute('aria-hidden', 'true');
  span.dataset['caret'] = '';
  span.className = 'ml-0.5 inline-block h-4 w-1.5 translate-y-0.5 animate-pulse bg-ink-muted';
  return span;
}
