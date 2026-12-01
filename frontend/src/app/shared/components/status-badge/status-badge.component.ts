import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { GameStatus, statusInfo } from '../../game-status';

@Component({
    selector: 'app-status-badge',
    standalone: true,
    template: `
        <span class="sb sb--{{ tone() }}" [attr.title]="info().blurb">
            @if (tone() !== 'beta') {
                <svg class="sb-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                    @switch (tone()) {
                        @case ('live') { <path d="M5 12.5 L10 17.5 L19 7" /> }
                        @case ('building') { <path d="M4 20 L13 11 M11 6 L15 2 L22 9 L18 13 Z" /> }
                        @default { <path d="M7 3 H17 M7 21 H17 M8 3 C8 9 16 9 16 12 C16 15 8 15 8 21 M16 3 C16 9 8 9 8 12 C8 15 16 15 16 21" /> }
                    }
                </svg>
            }
            <span class="sb-label">{{ info().label }}</span>
        </span>
    `,
    styleUrls: ['./status-badge.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatusBadgeComponent {
    readonly status = input.required<GameStatus | string>();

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
