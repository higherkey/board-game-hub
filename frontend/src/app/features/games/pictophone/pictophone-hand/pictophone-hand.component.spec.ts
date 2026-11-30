import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictophoneHandComponent } from './pictophone-hand.component';
import { SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { PictophoneState } from '../pictophone.models';
import { pictophoneRoom, pictophoneState, revealState } from '../pictophone.testing';

describe('PictophoneHandComponent', () => {
    let fixture: ComponentFixture<PictophoneHandComponent>;
    let signalR: Record<string, jasmine.Spy>;

    function show(state: PictophoneState, me = 'p2', screen = true): HTMLElement {
        fixture.componentRef.setInput('myConnectionId', me);
        fixture.componentRef.setInput('isHost', !screen && me === 'p1');
        fixture.componentRef.setInput('room', pictophoneRoom(state, screen));
        fixture.detectChanges();
        return fixture.nativeElement as HTMLElement;
    }

    beforeEach(async () => {
        signalR = {
            sendGameAction: jasmine.createSpy('sendGameAction'),
            submitPictophoneDraft: jasmine.createSpy('submitPictophoneDraft'),
            submitPictophonePage: jasmine.createSpy('submitPictophonePage'),
            starPictophonePage: jasmine.createSpy('starPictophonePage').and.resolveTo(),
            getPictophoneSuggestions: jasmine.createSpy('getPictophoneSuggestions').and.resolveTo(['A robot'])
        };
        await TestBed.configureTestingModule({
            imports: [PictophoneHandComponent],
            providers: [GameChromeService, { provide: SignalRService, useValue: signalR }]
        }).compileComponents();
        fixture = TestBed.createComponent(PictophoneHandComponent);
    });

    afterEach(() => fixture.destroy());

    it('shows the sentence to draw from the book in your hands', () => {
        const el = show(pictophoneState());
        expect(el.querySelector('app-pictophone-drawing')!.textContent).toContain('A shy volcano');
    });

    it('shows the drawing to guess, and a note when nothing was drawn', () => {
        const state = pictophoneState({ phase: 'Guessing', roundIndex: 2 });
        state.books[0].pages.push({ type: 'Drawing', content: '', authorId: 'p3', stars: [] });
        state.books[0].currentHolderId = 'p1';
        const el = show(state, 'p1');
        expect(el.querySelector('app-pictophone-input')!.textContent).toContain('Nothing was drawn');
    });

    it('remembers a page that is already in', () => {
        const el = show(pictophoneState({ phase: 'Prompting', roundIndex: 0, pendingNextPhase: ['p2'] }));
        expect(el.querySelector('app-pictophone-input')!.textContent).toContain('Waiting for everyone else');
    });

    it('sends a page and its drafts', () => {
        fixture.componentInstance.onDraftChanged('A ro');
        fixture.componentInstance.onSubmit('A robot');
        expect(signalR['submitPictophoneDraft']).toHaveBeenCalledWith('A ro');
        expect(signalR['submitPictophonePage']).toHaveBeenCalledWith('A robot');
    });

    it('tells a late joiner they will play next game', () => {
        const el = show(pictophoneState(), 'p9');
        expect(el.textContent).toContain('started without you');
    });

    it('stars a page beside the TV, but not your own', () => {
        let el = show(revealState(), 'p2');
        expect(el.querySelector('.pictophone-results.is-compact')).not.toBeNull();
        (el.querySelector('.btn-star') as HTMLButtonElement).click();
        expect(signalR['starPictophonePage']).toHaveBeenCalledWith('PICT', 0, 0);

        el = show(revealState(), 'p1');
        expect(el.querySelector('.btn-star')).toBeNull();
        expect(el.querySelector('.results-mine')!.textContent).toContain('Your page');
    });

    it('lets the host turn pages and fills the chrome when there is no TV', () => {
        const el = show(revealState(), 'p1', false);
        (el.querySelector('.reveal-next-btn') as HTMLButtonElement).click();
        expect(signalR['sendGameAction']).toHaveBeenCalledWith('REVEAL_NEXT', null);
        expect(TestBed.inject(GameChromeService).status()).toBe("Isaac's book");
    });
});
