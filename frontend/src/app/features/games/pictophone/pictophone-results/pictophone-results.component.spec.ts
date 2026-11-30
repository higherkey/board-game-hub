import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictophoneResultsComponent } from './pictophone-results.component';
import { revealState } from '../pictophone.testing';

describe('PictophoneResultsComponent', () => {
    let fixture: ComponentFixture<PictophoneResultsComponent>;
    let component: PictophoneResultsComponent;

    beforeEach(async () => {
        await TestBed.configureTestingModule({ imports: [PictophoneResultsComponent] }).compileComponents();
        fixture = TestBed.createComponent(PictophoneResultsComponent);
        component = fixture.componentInstance;
    });

    it('shows a blank drawing as a note', () => {
        const state = revealState({ showcasePageIndex: 1 });
        state.books[0].pages[1].content = '';
        component.state = state;
        fixture.detectChanges();
        expect((fixture.nativeElement as HTMLElement).textContent).toContain('Nothing was drawn');
    });

    it('toggles a star on the page that is showing', () => {
        const emitted: unknown[] = [];
        component.starPage.subscribe(e => emitted.push(e));
        component.state = revealState({ showcaseBookIndex: 1, showcasePageIndex: 2 });
        component.myConnectionId = 'p3';
        fixture.detectChanges();
        component.toggleStar();
        expect(emitted).toEqual([{ bookIndex: 1, pageIndex: 2 }]);
    });

    it('offers Back, Next and Finish only to the host', () => {
        component.state = revealState();
        fixture.detectChanges();
        expect((fixture.nativeElement as HTMLElement).textContent).toContain('The host turns the pages');
        component.isHost = true;
        fixture.detectChanges();
        const back = (fixture.nativeElement as HTMLElement).querySelector('.results-controls button') as HTMLButtonElement;
        expect(back.disabled).toBeTrue();
    });
});
