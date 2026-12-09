import { TestBed } from '@angular/core/testing';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
    let systemDark: boolean;
    let listeners: ((e: { matches: boolean }) => void)[];
    let meta: HTMLMetaElement;
    const root = document.documentElement;

    function create(): ThemeService {
        const service = TestBed.inject(ThemeService);
        TestBed.tick();
        return service;
    }

    function deviceGoes(dark: boolean): void {
        systemDark = dark;
        listeners.forEach(l => l({ matches: dark }));
        TestBed.tick();
    }

    beforeEach(() => {
        systemDark = false;
        listeners = [];
        spyOn(window, 'matchMedia').and.callFake(() => ({
            get matches() { return systemDark; },
            addEventListener: (_: string, l: (e: { matches: boolean }) => void) => listeners.push(l),
        }) as unknown as MediaQueryList);
        localStorage.removeItem(ThemeService.STORAGE_KEY);
        meta = document.createElement('meta');
        meta.name = 'theme-color';
        document.head.appendChild(meta);
        TestBed.configureTestingModule({});
    });

    afterEach(() => {
        localStorage.removeItem(ThemeService.STORAGE_KEY);
        meta.remove();
        delete root.dataset['theme'];
        delete root.dataset['bsTheme'];
        root.style.colorScheme = '';
    });

    it('follows the device when nothing is saved', () => {
        systemDark = true;
        const service = create();
        expect(service.preference()).toBe('system');
        expect(service.theme()).toBe('dark');
        expect(root.dataset['theme']).toBe('dark');
    });

    it('tracks the device changing while on "system"', () => {
        const service = create();
        expect(service.theme()).toBe('light');
        deviceGoes(true);
        expect(service.theme()).toBe('dark');
        expect(root.dataset['theme']).toBe('dark');
    });

    it('keeps an explicit choice when the device changes', () => {
        localStorage.setItem(ThemeService.STORAGE_KEY, 'light');
        const service = create();
        deviceGoes(true);
        expect(service.theme()).toBe('light');
    });

    it('applies the theme to the page, Bootstrap and the browser chrome', () => {
        const service = create();
        service.setPreference('dark');
        TestBed.tick();
        expect(root.dataset['theme']).toBe('dark');
        expect(root.dataset['bsTheme']).toBe('dark');
        expect(root.style.colorScheme).toBe('dark');
        expect(meta.getAttribute('content')).toBe('#091423');

        service.setPreference('light');
        TestBed.tick();
        expect(root.dataset['bsTheme']).toBe('light');
        expect(meta.getAttribute('content')).toBe('#00285c');
    });

    it('saves light and dark, and forgets the choice for "system"', () => {
        const service = create();
        service.setPreference('dark');
        expect(localStorage.getItem(ThemeService.STORAGE_KEY)).toBe('dark');
        service.setPreference('system');
        expect(localStorage.getItem(ThemeService.STORAGE_KEY)).toBeNull();
    });

    it('ignores a saved value it does not know', () => {
        localStorage.setItem(ThemeService.STORAGE_KEY, 'sepia');
        expect(create().preference()).toBe('system');
    });
});
