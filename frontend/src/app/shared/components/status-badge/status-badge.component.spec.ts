import { ComponentFixture, TestBed } from '@angular/core/testing';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
    let fixture: ComponentFixture<StatusBadgeComponent>;

    const render = (status: string, size?: 'sm' | 'lg') => {
        fixture = TestBed.createComponent(StatusBadgeComponent);
        fixture.componentRef.setInput('status', status);
        if (size) fixture.componentRef.setInput('size', size);
        fixture.detectChanges();
        return fixture.nativeElement.querySelector('.sb') as HTMLElement;
    };

    it('shows each status with its own label, colour and icon', () => {
        const seen = [['Deployed', 'Live', 'sb--live'], ['Testing', 'Beta', 'sb--beta'],
            ['InDevelopment', 'Under construction', 'sb--building'], ['Backlog', 'Coming soon', 'sb--soon']]
            .map(([status, label, tone]) => {
                const badge = render(status);
                expect(badge.querySelector('svg path')).not.toBeNull();
                return [badge.textContent?.trim(), badge.classList.contains(tone)];
            });
        expect(seen).toEqual([['Live', true], ['Beta', true], ['Under construction', true], ['Coming soon', true]]);
    });

    it('explains the label on hover and can be drawn large', () => {
        const badge = render('InDevelopment', 'lg');
        expect(badge.getAttribute('title')).toContain('rough edges');
        expect(badge.classList).toContain('sb--lg');
    });
});
