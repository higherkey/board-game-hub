import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FourInARowGameComponent } from './four-in-a-row-game.component';
import { SignalRService } from '../../../../services/signalr.service';
import { FourInARowRoom } from '../four-in-a-row.models';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('FourInARowGameComponent', () => {
    let fixture: ComponentFixture<FourInARowGameComponent>;
    let component: FourInARowGameComponent;
    let transport: jasmine.SpyObj<SignalRService>;
    let room: FourInARowRoom;

    function render(): void {
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
    }

    beforeEach(async () => {
        transport = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'playAgain']);
        transport.playAgain.and.resolveTo();
        await TestBed.configureTestingModule({
            imports: [FourInARowGameComponent],
            providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
        }).compileComponents();
        fixture = TestBed.createComponent(FourInARowGameComponent);
        component = fixture.componentInstance;
        room = {
            state: 'Playing', players: [{ connectionId: 'red', name: 'Alice' }, { connectionId: 'yellow', name: 'Bob' }],
            gameData: { phase: 'Playing', currentPlayerId: 'red', winnerId: '', playerOrder: ['red', 'yellow'],
                grid: Array.from({ length: 7 }, () => Array(6).fill(0)), moveCount: 0, winningCells: [], lastMove: null }
        };
        component.room = room;
        component.myConnectionId = 'red';
        render();
    });

    it('renders a real 42-cell board and sends an accessible column choice', () => {
        expect(fixture.nativeElement.querySelectorAll('[role="cell"]').length).toBe(42);
        const button = fixture.nativeElement.querySelector('[aria-label="Drop in column 3"]');
        button.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('DROP', { column: 2 });
        expect(component.status).toBe('Alice’s turn');
    });

    it('lets a host Hand play but keeps a non-host Table read-only', () => {
        component.isHost = true;
        render();
        expect(fixture.nativeElement.querySelectorAll('.drop-controls button').length).toBe(7);
        component.isHost = false;
        component.isScreen = true;
        render();
        expect(fixture.nativeElement.querySelector('.drop-controls')).toBeNull();
        component.drop(2);
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    function controlsDisabled(): boolean {
        const buttons: HTMLButtonElement[] = Array.from(fixture.nativeElement.querySelectorAll('.drop-controls button'));
        return buttons.length === 7 && buttons.every(button => button.disabled);
    }

    it('keeps controls in place but disabled for waiting, paused, and finished players', () => {
        room.gameData!.currentPlayerId = 'yellow';
        render();
        expect(controlsDisabled()).toBeTrue();
        expect(fixture.nativeElement.querySelector('.turn-hint').textContent).toContain('Bob is choosing a column.');
        component.drop(1);
        room.gameData!.currentPlayerId = 'red';
        room.isPaused = true;
        render();
        expect(component.status).toContain('paused');
        expect(controlsDisabled()).toBeTrue();
        component.drop(1);
        room.isPaused = false;
        room.state = 'Finished';
        room.gameData!.phase = 'GameOver';
        room.gameData!.winnerId = 'yellow';
        render();
        expect(component.status).toContain('Bob wins!');
        component.drop(1);
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('disables full columns and labels tokens and the winning line without relying on color', () => {
        room.gameData!.grid[0] = [1, 2, 1, 2, 1, 2];
        room.gameData!.winningCells = [{ column: 0, row: 0 }];
        render();
        expect(fixture.nativeElement.querySelector('[aria-label="Drop in column 1"]').disabled).toBeTrue();
        expect(fixture.nativeElement.querySelector('[aria-label="Row 1, column 1: Red, winning line"]')).not.toBeNull();
        expect(fixture.nativeElement.querySelector('.token').textContent.trim()).toBe('');
    });

    it('publishes status, colours and rules, and leaves the header to the room', () => {
        fixture.componentRef.setInput('room', { ...room });
        fixture.detectChanges();
        const chrome = TestBed.inject(GameChromeService);
        expect(chrome.status()).toBe('Alice’s turn');
        expect(chrome.scores()).toEqual([
            { id: 'red', name: 'Alice', score: 'Red', active: true, isMe: true },
            { id: 'yellow', name: 'Bob', score: 'Yellow', active: false, isMe: false }
        ]);
        expect(chrome.rules()).not.toBeNull();
        const el: HTMLElement = fixture.nativeElement;
        for (const sel of ['header', 'h2', '.status', '.players', '.end-hint']) expect(el.querySelector(sel)).withContext(sel).toBeNull();
        room.gameData!.phase = 'GameOver';
        expect(component.status).toContain('Draw!');
    });

    it('puts the column buttons under the board, in thumb reach', () => {
        const board = fixture.nativeElement.querySelector('.board');
        const controls = fixture.nativeElement.querySelector('.drop-controls');
        expect(board.compareDocumentPosition(controls) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    it('drops when a column itself is tapped, only on your move', () => {
        const target = fixture.nativeElement.querySelector('.column-target[data-column="4"]');
        expect(target.getAttribute('tabindex')).toBe('-1');
        expect(target.closest('[aria-hidden="true"]')).not.toBeNull();
        target.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('DROP', { column: 4 });
        transport.sendGameAction.calls.reset();
        room.gameData!.currentPlayerId = 'yellow';
        render();
        expect(fixture.nativeElement.querySelector('.column-target')).toBeNull();
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('rings every winning disc and steps the rest back', () => {
        room.gameData!.grid[0] = [0, 0, 1, 1, 1, 1];
        room.gameData!.grid[1] = [0, 0, 0, 0, 0, 2];
        room.gameData!.winningCells = [2, 3, 4, 5].map(row => ({ column: 0, row }));
        render();
        expect(fixture.nativeElement.querySelector('.board.decided')).not.toBeNull();
        expect(fixture.nativeElement.querySelectorAll('.winning .token').length).toBe(4);
    });

    it('offers either seated player the rematch and sends it once', async () => {
        room.state = 'Finished';
        room.gameData!.phase = 'GameOver';
        room.gameData!.winnerId = 'yellow';
        component.isHost = false;
        render();
        const button: HTMLButtonElement = fixture.nativeElement.querySelector('.hand-actions button');
        expect(button.textContent).toContain('Play again');
        expect(fixture.nativeElement.querySelector('.turn-hint').textContent).toContain('Bob wins this one.');
        button.click();
        button.click();
        expect(transport.playAgain).toHaveBeenCalledTimes(1);
    });

    it('says when a player has left and lets the other claim the win after the grace period', () => {
        jasmine.clock().install();
        try {
            jasmine.clock().mockDate(new Date('2026-11-29T12:00:00Z'));
            room.players[1] = { ...room.players[1], isConnected: false, disconnectedAt: '2026-11-29T11:59:50Z' };
            fixture.componentRef.setInput('room', { ...room });
            fixture.detectChanges();
            expect(component.status).toBe('Bob left. Waiting for them to rejoin.');
            expect(fixture.nativeElement.querySelector('.claim-wait').textContent).toContain('20s');
            jasmine.clock().tick(21_000);
            fixture.detectChanges();
            fixture.nativeElement.querySelector('.hand-actions button').click();
            expect(transport.sendGameAction).toHaveBeenCalledOnceWith('CLAIM_WIN', {});
        } finally {
            fixture.destroy();
            jasmine.clock().uninstall();
        }
    });

    it('keeps a running tally across rematches', () => {
        room.gameData!.matchNumber = 3;
        room.gameData!.draws = 1;
        room.players[0].score = 1;
        fixture.componentRef.setInput('room', { ...room });
        fixture.detectChanges();
        const chrome = TestBed.inject(GameChromeService);
        expect(chrome.progress()).toBe('Match 3 · 1 draw');
        expect(chrome.scores()!.map(entry => entry.score)).toEqual(['Red · 1 win', 'Yellow · 0 wins']);
    });
});
