import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { typewriter } from './typewriter';

/** The smallest user of typewriter(): the text so far, and a caret while typing. */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span>{{ typed.shown() }}</span>
    @if (typed.typing()) {
      <i></i>
    }`,
})
class Host {
  readonly text = input.required<string>();
  readonly animate = input(true);
  readonly typed = typewriter(this.text, this.animate);
}

describe('typewriter', () => {
  let fixture: ComponentFixture<Host>;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['requestAnimationFrame', 'cancelAnimationFrame'] });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  function render(text: string, animate = true): void {
    fixture = TestBed.createComponent(Host);
    fixture.componentRef.setInput('text', text);
    fixture.componentRef.setInput('animate', animate);
    TestBed.tick();
  }

  function setText(text: string): void {
    fixture.componentRef.setInput('text', text);
    TestBed.tick();
  }

  /** Lets this many frames pass (about 16 ms each). */
  function frames(count: number): void {
    for (let i = 0; i < count; i++) {
      vi.advanceTimersByTime(16);
      TestBed.tick(); // runs the effects and renders, as the app does after each frame
    }
  }

  const shown = () => fixture.nativeElement.querySelector('span').textContent as string;
  const typing = () => fixture.nativeElement.querySelector('i') !== null;

  it('types the text out, and says when it is done', () => {
    render('Revenue was $5.2m.');
    expect(shown()).toBe('');
    expect(typing()).toBe(true);

    frames(3);
    expect(shown().length).toBeGreaterThan(0);
    expect(shown().length).toBeLessThan(18);
    expect('Revenue was $5.2m.'.startsWith(shown())).toBe(true);

    frames(60);
    expect(shown()).toBe('Revenue was $5.2m.');
    expect(typing()).toBe(false);
  });

  it('goes on from where it was when more text streams in', () => {
    render('Revenue ');
    frames(60);

    setText('Revenue was $5.2m.');
    expect(shown()).toBe('Revenue ');

    frames(60);
    expect(shown()).toBe('Revenue was $5.2m.');
  });

  it('starts over when the text starts over, as after a retry', () => {
    render('Revenue was');
    frames(60);

    setText('');
    setText('Rent rose.');
    frames(1);

    expect(shown().length).toBeLessThan('Rent rose.'.length);
    frames(60);
    expect(shown()).toBe('Rent rose.');
  });

  it('catches up fast when far behind, in under a second', () => {
    const long = 'x'.repeat(2000);
    render(long);

    frames(60);

    expect(shown()).toBe(long);
  });

  it('shows a complete text at once', () => {
    render('Saved answer.', false);

    expect(shown()).toBe('Saved answer.');
    expect(typing()).toBe(false);
  });

  it('shows the text at once for users who ask for less motion', () => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('reduce') }));

    render('Revenue was $5.2m.');

    expect(shown()).toBe('Revenue was $5.2m.');
  });
});
