import { afterNextRender, DestroyRef, Directive, ElementRef, inject } from '@angular/core';

/** Closer to the bottom than this (in pixels) counts as at the bottom. */
const NEAR = 40;

/**
 * For a scrolling box whose content grows, like a chat (06 §4): new content scrolls into view,
 * unless the user has scrolled up to read. Back at the bottom, it follows again.
 */
@Directive({
  selector: '[uiStickToBottom]',
  exportAs: 'uiStickToBottom',
  host: { '(scroll)': 'onScroll()' },
})
export class StickToBottom {
  private readonly box = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private following = true;

  constructor() {
    // The box keeps its size: it is the content inside that grows, so that is what is watched.
    const observer =
      typeof ResizeObserver === 'undefined'
        ? null
        : new ResizeObserver(() => {
            if (this.following) {
              this.box.scrollTop = this.box.scrollHeight;
            }
          });
    afterNextRender(() => {
      for (const child of Array.from(this.box.children)) {
        observer?.observe(child);
      }
    });
    inject(DestroyRef).onDestroy(() => observer?.disconnect());
  }

  /** To the newest content, and follow it again: after the user sends a question. */
  toBottom(): void {
    this.following = true;
    this.box.scrollTop = this.box.scrollHeight;
  }

  protected onScroll(): void {
    const { scrollTop, scrollHeight, clientHeight } = this.box;
    this.following = scrollHeight - scrollTop - clientHeight < NEAR;
  }
}
