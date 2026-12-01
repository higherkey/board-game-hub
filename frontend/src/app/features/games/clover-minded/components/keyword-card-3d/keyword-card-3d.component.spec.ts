import { ComponentFixture, TestBed } from '@angular/core/testing';
import { KeywordCard3dComponent } from './keyword-card-3d.component';

describe('KeywordCard3dComponent', () => {
    let fixture: ComponentFixture<KeywordCard3dComponent>;
    let component: KeywordCard3dComponent;
    const card = { id: 'card-1', words: ['Sun', 'Moon', 'Star', 'Comet'] };

    const cardEl = () => fixture.nativeElement.querySelector('.card-3d') as HTMLElement;
    const faceEl = () => fixture.nativeElement.querySelector('.card-face') as HTMLElement;
    const word = (side: string) => (fixture.nativeElement.querySelector(`.word.${side}`) as HTMLElement).textContent?.trim();

    beforeEach(async () => {
        await TestBed.configureTestingModule({ imports: [KeywordCard3dComponent] }).compileComponents();
        fixture = TestBed.createComponent(KeywordCard3dComponent);
        component = fixture.componentInstance;
        fixture.componentRef.setInput('card', card);
        fixture.detectChanges();
    });

    it('shows the four words on their sides in order', () => {
        expect(word('top')).toBe('Sun');
        expect(word('right')).toBe('Moon');
        expect(word('bottom')).toBe('Star');
        expect(word('left')).toBe('Comet');
    });

    it('turns the face a quarter per rotation step', () => {
        expect(faceEl().style.transform).toBe('rotate(0deg)');
        fixture.componentRef.setInput('rotation', 3);
        fixture.detectChanges();
        expect(faceEl().style.transform).toBe('rotate(270deg)');
    });

    it('sizes the card from sizePx', () => {
        expect(cardEl().style.width).toBe('120px');
        fixture.componentRef.setInput('sizePx', 88);
        fixture.detectChanges();
        expect(cardEl().style.width).toBe('88px');
        expect(cardEl().style.height).toBe('88px');
    });

    it('reflects the interactive, dimmed and placed states as classes', () => {
        expect(cardEl().classList).not.toContain('interactive');
        fixture.componentRef.setInput('interactive', true);
        fixture.componentRef.setInput('dimmed', true);
        fixture.componentRef.setInput('placed', true);
        fixture.detectChanges();
        expect(cardEl().classList).toContain('interactive');
        expect(cardEl().classList).toContain('dimmed');
        expect(cardEl().classList).toContain('placed');
    });

    it('emits the card id when clicked only while interactive', () => {
        const selected: string[] = [];
        component.cardSelected.subscribe(id => selected.push(id));

        cardEl().click();
        expect(selected).toEqual([]);

        fixture.componentRef.setInput('interactive', true);
        fixture.detectChanges();
        cardEl().click();
        expect(selected).toEqual(['card-1']);
    });

    it('falls back to blank words when the card has none', () => {
        fixture.componentRef.setInput('card', { id: 'blank' } as any);
        fixture.detectChanges();
        expect(component.words).toEqual(['', '', '', '']);
        expect(word('top')).toBe('');
    });
});
