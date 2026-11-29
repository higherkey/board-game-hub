import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { GameStatus, statusInfo } from '../../game-status';

/**
 * A game's status as a coloured badge with its own icon, so it reads at a glance:
 * Live (green tick), Beta (blue flask), Under construction (striped amber, hammer)
 * and Coming soon (purple hourglass).
 */
@Component({
    selector: 'app-status-badge',
    standalone: true,
    template: `
        <span class="sb sb--{{ tone() }}" [class.sb--lg]="size() === 'lg'" [attr.title]="info().blurb">
            <svg class="sb-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                @switch (tone()) {
                    @case ('live') { <path d="M5 12.5 L10 17.5 L19 7" /> }
                    @case ('beta') { <path d="M9 3 H15 M10 3 V9 L5 19 A1.5 1.5 0 0 0 6.4 21 H17.6 A1.5 1.5 0 0 0 19 19 L14 9 V3 M7.5 15 H16.5" /> }
                    @case ('building') { <path d="M4 20 L13 11 M11 6 L15 2 L22 9 L18 13 Z" /> }
                    @default { <path d="M7 3 H17 M7 21 H17 M8 3 C8 9 16 9 16 12 C16 15 8 15 8 21 M16 3 C16 9 8 9 8 12 C8 15 16 15 16 21" /> }
                }
            </svg>
            <span class="sb-label">{{ info().label }}</span>
        </span>
    `,
    styleUrls: ['./status-badge.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatusBadgeComponent {
    readonly status = input.required<GameStatus | string>();
    readonly size = input<'sm' | 'lg'>('sm');

    protected readonly info = computed(() => statusInfo(this.status()));
    protected readonly tone = computed(() => {
        switch (this.status()) {
            case 'Deployed': return 'live';
            case 'Testing': return 'beta';
            case 'InDevelopment': return 'building';
            default: return 'soon';
        }
    });
}
