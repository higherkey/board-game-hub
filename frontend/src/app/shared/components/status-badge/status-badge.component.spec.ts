import { ComponentFixture, TestBed } from '@angular/core/testing';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
    let fixture: ComponentFixture<StatusBadgeComponent>;

    const render = (status: string) => {
        fixture = TestBed.createComponent(StatusBadgeComponent);
        fixture.componentRef.setInput('status', status);
        fixture.detectChanges();
        return fixture.nativeElement.querySelector('.sb') as HTMLElement;
    };

    it('keeps Beta compact while preserving the other status labels and icons', () => {
        const statuses = [
            ['Deployed', 'Live', 'sb--live'],
            ['Testing', 'Beta', 'sb--beta'],
            ['InDevelopment', 'Under construction', 'sb--building'],
            ['Backlog', 'Coming soon', 'sb--soon']
        ];
        for (const [status, label, tone] of statuses) {
            const badge = render(status);
            expect(badge.textContent?.trim()).toBe(label);
            expect(badge.classList.contains(tone)).toBeTrue();
            expect(!!badge.querySelector('svg path')).toBe(status !== 'Testing');
        }
    });

    it('explains the label on hover', () => {
        expect(render('Testing').getAttribute('title')).toContain('Ready to play');
    });
});
