import { DOCUMENT } from '@angular/common';
import { Injectable, computed, effect, inject, signal } from '@angular/core';

/** What the player chose. "system" follows the device's light or dark setting. */
export type ThemePreference = 'system' | 'light' | 'dark';
export type Theme = 'light' | 'dark';

/** Browser chrome colour per theme: the header navy in light, the night table in dark. */
const THEME_COLOR: Record<Theme, string> = { light: '#00285c', dark: '#091423' };

/**
 * Light or dark, per device. The choice is saved locally, never on the account: a TV in a bright living room and a
 * phone in bed want different answers. index.html applies the saved choice before the app boots, so the page never
 * flashes the wrong theme; this service keeps it current afterwards.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
    static readonly STORAGE_KEY = 'bgh_theme';

    private readonly document = inject(DOCUMENT);
    private readonly media = this.document.defaultView?.matchMedia?.('(prefers-color-scheme: dark)');
    private readonly systemDark = signal(this.media?.matches ?? false);

    readonly preference = signal<ThemePreference>(this.readPreference());
    readonly theme = computed<Theme>(() => {
        const pref = this.preference();
        return pref === 'system' ? (this.systemDark() ? 'dark' : 'light') : pref;
    });

    constructor() {
        this.media?.addEventListener?.('change', e => this.systemDark.set(e.matches));
        effect(() => this.apply(this.theme()));
    }

    setPreference(pref: ThemePreference): void {
        this.preference.set(pref);
        try {
            if (pref === 'system') localStorage.removeItem(ThemeService.STORAGE_KEY);
            else localStorage.setItem(ThemeService.STORAGE_KEY, pref);
        } catch {
            // Storage blocked: the choice still holds for this visit.
        }
    }

    private readPreference(): ThemePreference {
        try {
            const saved = localStorage.getItem(ThemeService.STORAGE_KEY);
            return saved === 'light' || saved === 'dark' ? saved : 'system';
        } catch {
            return 'system';
        }
    }

    private apply(theme: Theme): void {
        const root = this.document.documentElement;
        root.dataset['theme'] = theme;
        root.dataset['bsTheme'] = theme;
        root.style.colorScheme = theme;
        this.document.querySelector('meta[name="theme-color"]')?.setAttribute('content', THEME_COLOR[theme]);
    }
}
