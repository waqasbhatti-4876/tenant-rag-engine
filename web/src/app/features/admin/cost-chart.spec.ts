import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { DailyCost } from '../../core/api/api-types';
import { aUsageReport } from './admin.testing';
import { CostChart, niceScale } from './cost-chart';

describe('CostChart', () => {
  let fixture: ComponentFixture<CostChart>;
  let chart: HTMLElement;

  async function render(
    days: DailyCost[] = aUsageReport().days,
    from = '2026-03-09',
    to = '2026-03-11',
  ): Promise<void> {
    fixture = TestBed.createComponent(CostChart);
    fixture.componentRef.setInput('days', days);
    fixture.componentRef.setInput('from', from);
    fixture.componentRef.setInput('to', to);
    chart = fixture.nativeElement;
    await fixture.whenStable();
  }

  const columns = () => [...chart.querySelectorAll<HTMLElement>('[data-day]')];
  const parts = (column: HTMLElement) =>
    [...column.querySelectorAll<HTMLElement>('[data-part]')].map((part) => ({
      purpose: part.dataset['purpose'],
      grow: Number(part.style.flexGrow),
    }));
  const plot = () => chart.querySelector<HTMLElement>('[role="group"]')!;
  /** The tooltip's text, word by word (its lines are blocks, so textContent would run them together). */
  const tooltip = () => {
    const box = chart.querySelector('[role="status"]');
    return box
      ? [...box.querySelectorAll('*')]
          .filter((el) => el.children.length === 0 && el.textContent?.trim())
          .map((el) => el.textContent!.trim())
          .join(' ')
      : undefined;
  };

  async function key(name: string): Promise<void> {
    plot().dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true }));
    await fixture.whenStable();
  }

  it('has a column for every day, also the days without calls', async () => {
    await render();

    expect(columns()).toHaveLength(3);
    expect(parts(columns()[0])).toEqual([]); // 9 March: nothing
  });

  it('stacks each day by purpose in a fixed order, each part as big as its share', async () => {
    await render();

    // 11 March: 0.01 + 0.002 + 0.0001 = 0.0121. The shares add up to 100, so the bar is full.
    const shares = parts(columns()[2]);
    expect(shares.map((p) => p.purpose)).toEqual(['Answer', 'Route', 'EmbedIngest']);
    expect(shares[0].grow).toBeCloseTo((0.01 / 0.0121) * 100);
    expect(shares[1].grow).toBeCloseTo((0.002 / 0.0121) * 100);
    expect(shares.reduce((sum, p) => sum + p.grow, 0)).toBeCloseTo(100);
    // The highest day, 0.0121, under a round top of 0.015: three steps of 0.005.
    const bar = columns()[2].querySelector<HTMLElement>('[data-part]')!.parentElement!;
    expect(parseFloat(bar.style.height)).toBeCloseTo((0.0121 / 0.015) * 100);
    expect(chart.textContent).toContain('$0.015');
  });

  it('names the purposes shown in a legend, in the same order', async () => {
    // A purpose with no cost on these days has nothing to show: no legend entry, no column.
    await render([...aUsageReport().days, { day: '2026-03-10', purpose: 'Judge', costUsd: 0 }]);

    const legend = [...chart.querySelectorAll('[aria-label="Purposes"] li')].map((li) =>
      li.textContent?.trim(),
    );
    expect(legend).toEqual(['Answers', 'Question planning', 'Document embeddings']);
  });

  it('shows a day on hover, with every purpose of that day', async () => {
    await render();

    columns()[1].dispatchEvent(new PointerEvent('pointerenter'));
    await fixture.whenStable();

    expect(tooltip()).toBe('Mar 10 $0.005 $0.004 Answers $0.001 Question planning');
    expect(columns()[0].classList).toContain('opacity-40'); // the others step back

    plot().dispatchEvent(new PointerEvent('pointerleave'));
    await fixture.whenStable();
    expect(tooltip()).toBeUndefined();
  });

  it('reads the days with the keyboard: the last one first, then the arrow keys', async () => {
    await render();

    plot().dispatchEvent(new FocusEvent('focus'));
    await fixture.whenStable();
    expect(tooltip()).toContain('Mar 11');

    await key('ArrowLeft');
    expect(tooltip()).toContain('Mar 10');
    await key('Home');
    expect(tooltip()).toBe('Mar 9 $0.00');
    await key('ArrowLeft'); // stays on the first day
    expect(tooltip()).toContain('Mar 9');
    await key('End');
    expect(tooltip()).toContain('Mar 11');
  });

  it('has every figure in a table too', async () => {
    await render();

    const rows = [...chart.querySelectorAll('details tbody tr')].map((row) =>
      [...row.children].map((cell) => cell.textContent?.trim()),
    );
    expect(rows).toEqual([
      ['Mar 9', '$0.00', '$0.00', '$0.00', '$0.00'],
      ['Mar 10', '$0.004', '$0.001', '$0.00', '$0.005'],
      ['Mar 11', '$0.01', '$0.002', '$0.0001', '$0.012'],
    ]);
  });

  it('says so when there were no calls', async () => {
    await render([]);

    expect(chart.textContent).toContain('No AI calls on these days.');
    expect(columns()).toHaveLength(0);
  });

  it.each([
    [0.0121, 0.015, [0, 0.005, 0.01, 0.015]],
    [3.2, 4, [0, 1, 2, 3, 4]],
    [8, 8, [0, 2, 4, 6, 8]],
    [0.7, 0.8, [0, 0.2, 0.4, 0.6, 0.8]],
  ])('puts a round top over %s: %s', (max, top, ticks) => {
    expect(niceScale(max)).toEqual({ top, ticks });
  });
});
