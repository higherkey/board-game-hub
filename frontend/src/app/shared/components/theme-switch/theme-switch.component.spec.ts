import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ThemeService } from '../../../core/services/theme.service';
import { ThemeSwitchComponent } from './theme-switch.component';

describe('ThemeSwitchComponent', () => {
    let fixture: ComponentFixture<ThemeSwitchComponent>;
    let service: ThemeService;

    const radios = () => Array.from(fixture.nativeElement.querySelectorAll('[role="radio"]')) as HTMLButtonElement[];
    const checked = () => radios().find(r => r.getAttribute('aria-checked') === 'true');

    beforeEach(() => {
        localStorage.removeItem(ThemeService.STORAGE_KEY);
        TestBed.configureTestingModule({ imports: [ThemeSwitchComponent] });
        fixture = TestBed.createComponent(ThemeSwitchComponent);
        service = TestBed.inject(ThemeService);
        fixture.detectChanges();
    });

    afterEach(() => {
        localStorage.removeItem(ThemeService.STORAGE_KEY);
        delete document.documentElement.dataset['theme'];
        delete document.documentElement.dataset['bsTheme'];
        document.documentElement.style.colorScheme = '';
    });

    it('offers Light, Dark and Device as one labelled radio group', () => {
        const group = fixture.nativeElement.querySelector('[role="radiogroup"]');
        expect(group.getAttribute('aria-label')).toBe('Theme');
        expect(radios().map(r => r.textContent?.trim())).toEqual(['Light', 'Dark', 'Device']);
        expect(checked()?.textContent?.trim()).toBe('Device');
    });

    it('sets the preference when an option is chosen', () => {
        radios()[1].click();
        fixture.detectChanges();
        expect(service.preference()).toBe('dark');
        expect(checked()?.textContent?.trim()).toBe('Dark');
    });

    it('names each icon-only option when compact', () => {
        fixture.componentRef.setInput('compact', true);
        fixture.detectChanges();
        expect(radios().map(r => r.getAttribute('aria-label'))).toEqual(['Light', 'Dark', 'Device']);
        expect(radios().every(r => !r.textContent?.trim())).toBeTrue();
    });
});
