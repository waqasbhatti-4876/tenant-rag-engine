import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AnswerText } from './answer-text';
import { aCitation } from './chat.testing';

describe('AnswerText', () => {
  let fixture: ComponentFixture<AnswerText>;

  async function render(text: string, animate: boolean): Promise<void> {
    fixture = TestBed.createComponent(AnswerText);
    fixture.componentRef.setInput('text', text);
    fixture.componentRef.setInput('citations', [aCitation()]);
    fixture.componentRef.setInput('animate', animate);
    await fixture.whenStable();
  }

  const element = () => fixture.nativeElement as HTMLElement;

  it('shows a saved answer at once, as Markdown with its chips', async () => {
    await render('Revenue was **$5.2m** [1].', false);

    expect(element().querySelector('strong')?.textContent).toBe('$5.2m');
    expect(element().querySelector('button[data-cite="1"]')).not.toBeNull();
    expect(element().querySelector('[data-caret]')).toBeNull();
  });

  it('shows a caret at the end of the text while typing', async () => {
    vi.useFakeTimers({ toFake: ['requestAnimationFrame', 'cancelAnimationFrame'] });
    await render('Revenue was $5.2m.', true);
    vi.advanceTimersByTime(48); // three frames: some of the text is shown
    TestBed.tick();
    vi.useRealTimers();

    // The caret sits inside the last paragraph, not on a line of its own.
    expect(element().querySelector('p > [data-caret]')).not.toBeNull();
  });

  it('says which source was clicked', async () => {
    await render('Revenue was $5.2m [1].', false);
    const cited: number[] = [];
    fixture.componentInstance.cite.subscribe((n) => cited.push(n));

    element().querySelector<HTMLButtonElement>('button[data-cite]')!.click();
    element()
      .querySelector('strong, p')!
      .dispatchEvent(new MouseEvent('click', { bubbles: true }));

    expect(cited).toEqual([1]);
  });
});
