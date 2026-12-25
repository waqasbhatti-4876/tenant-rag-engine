import {
  daysBetween,
  formatDay,
  lastDays,
  percent,
  purposeOrder,
  purposes,
  tokens,
  usd,
} from './usage-format';

describe('usage formats', () => {
  it.each([
    [0, '$0.00'],
    [12.345, '$12.35'],
    [0.25, '$0.25'],
    [0.1, '$0.10'],
    [0.0171, '$0.017'],
    [0.0085, '$0.0085'],
    [0.0001, '$0.0001'],
    [0.0000016, '<$0.0001'],
  ])('shows %s dollars as %s', (value, text) => {
    expect(usd(value)).toBe(text);
  });

  it('rounds a share down, so 79.9% of the budget does not read as 80%', () => {
    expect([percent(0.799), percent(0.8), percent(0.29), percent(1.04)]).toEqual([
      '79%',
      '80%',
      '29%',
      '104%',
    ]);
  });

  it('shortens token counts', () => {
    expect([tokens(900), tokens(1800), tokens(2_400_000)]).toEqual(['900', '1.8K', '2.4M']);
  });

  it('counts days in UTC, across a month end, both ends included', () => {
    expect(daysBetween('2026-02-27', '2026-03-02')).toEqual([
      '2026-02-27',
      '2026-02-28',
      '2026-03-01',
      '2026-03-02',
    ]);
    expect(formatDay('2026-03-01')).toBe('Mar 1');
  });

  it('takes the last days by the UTC date, as the Api does', () => {
    // 23:30 on 31 March in UTC is already 1 April east of UTC: the report still ends on 31 March.
    const now = new Date('2026-03-31T23:30:00Z');

    expect(lastDays(7, now)).toEqual({ from: '2026-03-25', to: '2026-03-31' });
  });

  it('has a colour for every purpose, each its own', () => {
    expect(purposeOrder).toEqual([
      'Answer',
      'Route',
      'EmbedQuery',
      'EmbedIngest',
      'Rewrite',
      'Judge',
      'RerankLlm',
    ]);
    expect(new Set(purposeOrder.map((p) => purposes[p].colour)).size).toBe(purposeOrder.length);
  });
});
