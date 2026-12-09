import { ChangeDetectionStrategy, Component, Input, inject } from '@angular/core';
import { ThemePreference, ThemeService } from '../../../core/services/theme.service';

interface ThemeOption { value: ThemePreference; label: string; icon: string; }

/**
 * Light, dark, or whatever the device uses. Three plain choices side by side rather than a toggle, because "follow my
 * device" is a real answer and a two-state switch cannot say it.
 */
@Component({
    selector: 'app-theme-switch',
    standalone: true,
    template: `
        <div class="theme-switch" [class.is-compact]="compact" role="radiogroup" [attr.aria-label]="label">
            @for (opt of options; track opt.value) {
                <button type="button" class="theme-opt" role="radio"
                    [attr.aria-checked]="theme.preference() === opt.value"
                    [attr.aria-label]="compact ? opt.label : null"
                    [attr.title]="compact ? opt.label : null"
                    (click)="theme.setPreference(opt.value)">
                    <i class="bi {{ opt.icon }}" aria-hidden="true"></i>
                    @if (!compact) { <span>{{ opt.label }}</span> }
                </button>
            }
        </div>
    `,
    styleUrls: ['./theme-switch.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class ThemeSwitchComponent {
    /** Icons only, for the header. */
    @Input() compact = false;
    @Input() label = 'Theme';

    protected readonly theme = inject(ThemeService);
    protected readonly options: ThemeOption[] = [
        { value: 'light', label: 'Light', icon: 'bi-sun' },
        { value: 'dark', label: 'Dark', icon: 'bi-moon-stars' },
        { value: 'system', label: 'Device', icon: 'bi-circle-half' },
    ];
}
