import { computed, effect, signal, type Signal } from '@angular/core';

/** Users who ask their system for less motion get the text at once. */
function prefersReducedMotion(): boolean {
  return typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
}

export interface Typewriter {
  /** The part of the text shown so far. */
  shown: Signal<string>;
  /** True while some of the text is still to come. */
  typing: Signal<boolean>;
}

/**
 * Types a text out, for an answer that streams in: tokens arrive in bursts, and this shows them a
 * few characters per frame instead. The further behind it is, the faster it types (an eighth of
 * the rest per frame), so it never lags the stream by more than a moment. With animate false, or
 * for users who ask for less motion, the whole text shows at once.
 * Call it where effect() may be called: in a constructor or a field initializer.
 */
export function typewriter(text: Signal<string>, animate: Signal<boolean>): Typewriter {
  const reducedMotion = prefersReducedMotion();
  const on = computed(() => animate() && !reducedMotion);
  /** How many characters are shown. */
  const count = signal(0);

  const typing = computed(() => on() && count() < text().length);
  const shown = computed(() => (on() ? text().slice(0, count()) : text()));

  // One step per frame while behind. Reading count here runs this again after each step
  // (typing alone would not: it stays true while typing, and an unchanged value notifies nobody).
  effect((onCleanup) => {
    const current = count();
    // The text never shrinks while it streams: a shorter one is a new answer (a retry).
    if (current > text().length) {
      count.set(0);
      return;
    }
    if (!typing()) {
      return;
    }
    const frame = requestAnimationFrame(() => {
      const behind = text().length - current;
      count.set(current + Math.ceil(behind / 8));
    });
    onCleanup(() => cancelAnimationFrame(frame));
  });

  return { shown, typing };
}
