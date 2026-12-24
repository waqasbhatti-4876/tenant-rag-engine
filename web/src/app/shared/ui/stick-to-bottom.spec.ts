import { ChangeDetectionStrategy, Component, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { StickToBottom } from './stick-to-bottom';

@Component({
  imports: [StickToBottom],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div uiStickToBottom><p>Content</p></div>`,
})
class Host {
  readonly stick = viewChild.required(StickToBottom);
}

describe('StickToBottom', () => {
  /** What the fake ResizeObserver was told to watch, and how to say it grew. */
  let watched: Element[];
  let grow: () => void;
  let box: HTMLElement;
  let host: Host;

  beforeEach(async () => {
    watched = [];
    vi.stubGlobal(
      'ResizeObserver',
      class {
        constructor(callback: () => void) {
          grow = callback;
        }
        observe(element: Element) {
          watched.push(element);
        }
        disconnect() {}
      },
    );
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    host = fixture.componentInstance;
    box = fixture.nativeElement.querySelector('[uiStickToBottom]');
    // jsdom has no layout: a box 100 px high, its content 1000 px.
    Object.defineProperty(box, 'clientHeight', { value: 100 });
    Object.defineProperty(box, 'scrollHeight', { value: 1000, configurable: true });
  });

  afterEach(() => vi.unstubAllGlobals());

  function scrollTo(top: number): void {
    box.scrollTop = top;
    box.dispatchEvent(new Event('scroll'));
  }

  it('watches the content, and follows it as it grows', () => {
    grow();

    expect(watched.map((e) => e.tagName)).toEqual(['P']);
    expect(box.scrollTop).toBe(1000);
  });

  it('stops following when the user scrolls up to read, and follows again at the bottom', () => {
    scrollTo(300);
    grow();
    expect(box.scrollTop).toBe(300);

    scrollTo(880); // 1000 - 880 - 100 = 20 px from the bottom: near enough
    Object.defineProperty(box, 'scrollHeight', { value: 1500 });
    grow();
    expect(box.scrollTop).toBe(1500);
  });

  it('goes to the bottom and follows again when asked to', () => {
    scrollTo(300);

    host.stick().toBottom();
    grow();

    expect(box.scrollTop).toBe(1000);
  });
});
