import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictophoneGameComponent } from './pictophone-game.component';
import { SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { PictophoneState } from '../pictophone.models';
import { pictophoneRoom, pictophoneState, revealState } from '../pictophone.testing';

describe('PictophoneGameComponent', () => {
    let fixture: ComponentFixture<PictophoneGameComponent>;
    let signalR: { sendGameAction: jasmine.Spy };

    function show(state: PictophoneState, endsAt?: string): HTMLElement {
        fixture.componentRef.setInput('room', pictophoneRoom(state, true, endsAt));
        fixture.detectChanges();
        return fixture.nativeElement as HTMLElement;
    }

    beforeEach(async () => {
        signalR = { sendGameAction: jasmine.createSpy('sendGameAction') };
        await TestBed.configureTestingModule({
            imports: [PictophoneGameComponent],
            providers: [GameChromeService, { provide: SignalRService, useValue: signalR }]
        }).compileComponents();
        fixture = TestBed.createComponent(PictophoneGameComponent);
        fixture.componentRef.setInput('myConnectionId', 'tv');
        fixture.componentRef.setInput('isHost', true);
    });

    afterEach(() => fixture.destroy());

    it('shows who has handed in their page and fills the room chrome', () => {
        const el = show(pictophoneState({ pendingNextPhase: ['p2'] }));
        expect(el.querySelector('.table-title')!.textContent).toContain('Draw it');
        expect(el.querySelector('.table-count')!.textContent).toContain('1 of 3 handed in');
        expect(el.querySelectorAll('.table-seats .is-done').length).toBe(1);
        const chrome = TestBed.inject(GameChromeService);
        expect(chrome.status()).toBe('Draw it');
        expect(chrome.progress()).toBe('Page 2 of 3');
        expect(chrome.rules()).not.toBeNull();
    });

    it('lets the host move on without the rest', () => {
        const el = show(pictophoneState());
        (el.querySelector('.table-waiting button') as HTMLButtonElement).click();
        expect(signalR.sendGameAction).toHaveBeenCalledWith('FORCE_NEXT_PHASE', null);
    });

    it('asks the server to hand in pages once the time and its grace are up', () => {
        show(pictophoneState(), new Date(Date.now() - 10_000).toISOString());
        fixture.componentInstance.tick();
        expect(signalR.sendGameAction).toHaveBeenCalledWith('TICK', null);
    });

    it('shows the book on the TV with its author and no star button', () => {
        const el = show(revealState({ showcasePageIndex: 1 }));
        expect(el.querySelector('.results-title')!.textContent).toContain("Isaac's book");
        expect(el.querySelector('.results-author')!.textContent).toContain('Drawn by Grandma');
        expect(el.querySelector('.btn-star')).toBeNull();
        (el.querySelector('.reveal-next-btn') as HTMLButtonElement).click();
        expect(signalR.sendGameAction).toHaveBeenCalledWith('REVEAL_NEXT', null);
    });

    it('finishes from the last page and shows the favourite page', () => {
        let el = show(revealState({ showcaseBookIndex: 2, showcasePageIndex: 2 }));
        const finish = Array.from(el.querySelectorAll('button')).find(b => b.textContent!.includes('Show final scores'))!;
        finish.click();
        expect(signalR.sendGameAction).toHaveBeenCalledWith('FINISH', null);

        const over = revealState({ phase: 'GameOver', scores: { p1: 0, p2: 1, p3: 0 } });
        over.books[0].pages[1].stars = ['p3'];
        el = show(over);
        expect(el.querySelector('.table-favourite-label')!.textContent).toContain('by Grandma');
        expect(TestBed.inject(GameChromeService).ended()).toBeTrue();
    });
});
