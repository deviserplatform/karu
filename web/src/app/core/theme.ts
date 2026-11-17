import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';

/**
 * Light/dark/system mode (design D3 of add-backoffice-shell).
 *
 * The preference (`light`, `dark` or `system`) lives in localStorage under {@link THEME_KEY}; the resolved mode is
 * written to `<html data-theme>` and `style.colorScheme`. The same resolution is done by the synchronous script in
 * index.html before any CSS or application code runs; keep both in step (the e2e mode tests compare them).
 */
export type ThemeChoice = 'light' | 'dark' | 'system';
export type ThemeMode = 'light' | 'dark';

declare global {
  interface Window {
    /** Preference resolved by the synchronous index.html bootstrap for this document. */
    __karuThemeChoice?: ThemeChoice;
  }
}

export const THEME_KEY = 'karu.theme';
export const THEME_CHOICES: readonly ThemeChoice[] = ['light', 'dark', 'system'];
const DARK_QUERY = '(prefers-color-scheme: dark)';

/** Reads a localStorage key; `null` when absent or when storage is unavailable or throws. */
export function storageGet(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

/** Writes a localStorage key; `false` when storage is unavailable or throws (state then lives in memory only). */
export function storageSet(key: string, value: string): boolean {
  try {
    window.localStorage.setItem(key, value);
    return true;
  } catch {
    return false;
  }
}

/** A stored value as a preference: anything but `light` and `dark` means `system`. */
export function parseChoice(value: unknown): ThemeChoice {
  return value === 'light' || value === 'dark' ? value : 'system';
}

/** The effective mode of a preference given the OS preference. */
export function resolveMode(choice: ThemeChoice, systemDark: boolean): ThemeMode {
  return choice === 'system' ? (systemDark ? 'dark' : 'light') : choice;
}

function osPrefersDark(): boolean {
  try {
    return window.matchMedia(DARK_QUERY).matches;
  } catch {
    return false;
  }
}

/** Sets `data-theme` and `color-scheme` of the document element to the same mode. */
export function applyMode(mode: ThemeMode): void {
  const root = document.documentElement;
  root.dataset['theme'] = mode;
  root.style.colorScheme = mode;
}

/**
 * Interactive mode state. Starts from the stored preference exactly as the bootstrap script did, persists the
 * preference (not the resolved mode), follows the OS only while the preference is `system`, keeps working in memory
 * when storage cannot be written, and removes its media listener with its injector.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  /** The chosen preference. */
  readonly choice = signal<ThemeChoice>(parseChoice(window.__karuThemeChoice ?? storageGet(THEME_KEY)));
  private readonly systemDark = signal(osPrefersDark());
  /** The effective mode, always `light` or `dark`. */
  readonly mode = computed<ThemeMode>(() => resolveMode(this.choice(), this.systemDark()));

  private query: MediaQueryList | null = null;
  private readonly onChange = (e: MediaQueryListEvent) => {
    this.systemDark.set(e.matches);
    this.apply();
  };

  constructor() {
    try {
      this.query = window.matchMedia(DARK_QUERY);
      this.systemDark.set(this.query.matches);
      this.query.addEventListener('change', this.onChange);
    } catch {
      this.query = null;
    }
    this.apply();
    inject(DestroyRef).onDestroy(() => this.dispose());
  }

  /** Chooses a preference: applies it now and persists it when storage allows. */
  select(choice: ThemeChoice): void {
    this.choice.set(choice);
    storageSet(THEME_KEY, choice);
    this.apply();
  }

  /** Removes the OS listener; called with the injector's destruction. */
  dispose(): void {
    this.query?.removeEventListener('change', this.onChange);
    this.query = null;
  }

  private apply(): void {
    applyMode(this.mode());
  }
}
