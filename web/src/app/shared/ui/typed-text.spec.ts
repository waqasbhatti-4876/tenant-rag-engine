import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TypedText } from './typed-text';

describe('TypedText', () => {
  let fixture: ComponentFixture<TypedText>;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['requestAnimationFrame', 'cancelAnimationFrame'] });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  function render(text: string, animate = true): void {
    fixture = TestBed.createComponent(TypedText);
    fixture.componentRef.setInput('text', text);
    fixture.componentRef.setInput('animate', animate);
    TestBed.tick();
  }

  /** Lets this many frames pass (about 16 ms each). */
  function frames(count: number): void {
    for (let i = 0; i < count; i++) {
      vi.advanceTimersByTime(16);
      TestBed.tick(); // runs the effects and renders, as the app does after each frame
    }
  }

  const shown = () => fixture.nativeElement.textContent as string;
  const caret = () => fixture.nativeElement.querySelector('[aria-hidden]');

  it('types the text out, with a caret until it is done', () => {
    render('Revenue was $5.2m.');
    expect(shown()).toBe('');
    expect(caret()).not.toBeNull();

    frames(3);
    expect(shown().length).toBeGreaterThan(0);
    expect(shown().length).toBeLessThan(18);
    expect('Revenue was $5.2m.'.startsWith(shown())).toBe(true);

    frames(60);
    expect(shown()).toBe('Revenue was $5.2m.');
    expect(caret()).toBeNull();
  });

  it('goes on from where it was when more text streams in', () => {
    render('Revenue ');
    frames(60);

    fixture.componentRef.setInput('text', 'Revenue was $5.2m.');
    TestBed.tick();
    expect(shown()).toBe('Revenue ');

    frames(60);
    expect(shown()).toBe('Revenue was $5.2m.');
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
    expect(caret()).toBeNull();
  });

  it('shows the text at once for users who ask for less motion', () => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('reduce') }));

    render('Revenue was $5.2m.');

    expect(shown()).toBe('Revenue was $5.2m.');
  });
});
