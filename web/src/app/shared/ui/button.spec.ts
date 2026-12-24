import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Button } from './button';

@Component({
  imports: [Button],
  template: `<button uiButton variant="danger" [loading]="loading()">Delete</button>`,
})
class Host {
  readonly loading = signal(false);
}

describe('Button', () => {
  it('is a normal button with the variant style', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const button: HTMLButtonElement = fixture.nativeElement.querySelector('button');

    expect(button.disabled).toBe(false);
    expect(button.className).toContain('bg-red-600');
    expect(button.textContent?.trim()).toBe('Delete');
  });

  it('is disabled and busy while loading', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.loading.set(true);
    await fixture.whenStable();
    const button: HTMLButtonElement = fixture.nativeElement.querySelector('button');

    expect(button.disabled).toBe(true);
    expect(button.getAttribute('aria-busy')).toBe('true');
    expect(button.querySelector('ui-spinner')).not.toBeNull();
  });
});
