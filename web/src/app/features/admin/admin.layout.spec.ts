import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AdminLayout } from './admin.layout';

@Component({ template: '<p>The usage page</p>' })
class UsageStub {}

@Component({ template: '<p>The evals page</p>' })
class EvalsStub {}

describe('AdminLayout', () => {
  async function open(url: string): Promise<HTMLElement> {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          {
            path: 'admin',
            component: AdminLayout,
            children: [
              { path: 'usage', component: UsageStub },
              { path: 'evals', component: EvalsStub },
            ],
          },
        ]),
      ],
    });
    const harness = await RouterTestingHarness.create(url);
    return harness.routeNativeElement!;
  }

  const tab = (page: HTMLElement, label: string) =>
    [...page.querySelectorAll('nav[aria-label="Admin"] a')].find(
      (a) => a.textContent?.trim() === label,
    )!;

  it('shows the page under tabs, the open one marked', async () => {
    const page = await open('/admin/evals');

    expect(page.textContent).toContain('The evals page');
    // The open tab is styled by aria-current (aria-[current=page]:…), so this is what marks it.
    expect(tab(page, 'Evals').getAttribute('aria-current')).toBe('page');
    expect(tab(page, 'Usage').getAttribute('aria-current')).toBeNull();
    expect(tab(page, 'Usage').getAttribute('href')).toBe('/admin/usage');
    expect(tab(page, 'Settings').getAttribute('href')).toBe('/admin/settings');
  });
});
