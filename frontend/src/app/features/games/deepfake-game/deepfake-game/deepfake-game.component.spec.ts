import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DeepfakeGameComponent } from './deepfake-game.component';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { DeepfakeState, addPoint, outcomeHeadline, pathToPoints, pointsToPath, voteTally } from '../deepfake.models';

function drawingState(overrides: Partial<DeepfakeState> = {}): DeepfakeState {
    return {
        category: 'Animals', prompt: 'Penguin', aiConnectionId: 'cal',
        playerOrder: ['amy', 'bob', 'cal'],
        names: { amy: 'Amy', bob: 'Bob', cal: 'Cal' },
        colors: { amy: '#e63946', bob: '#1d70b8', cal: '#2a9d8f' },
        strokes: [], totalRounds: 2, lap: 0, seatIndex: 0, currentTurnIndex: 0, currentDrawerId: 'amy',
        phase: 'Drawing', votes: {}, accusedId: '', aiCaught: false, aiWon: false, aiGuess: '', outcome: 'None',
        roundPoints: {},
        ...overrides
    };
}

describe('DeepfakeGameComponent', () => {
    let fixture: ComponentFixture<DeepfakeGameComponent>;
    let component: DeepfakeGameComponent;
    let transport: jasmine.SpyObj<SignalRService>;
    let room: Room;
    const el = (): HTMLElement => fixture.nativeElement;

    function render(): void {
        component.ngOnChanges();
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
    }

    function buttonWithText(text: string): HTMLButtonElement | undefined {
        return Array.from(el().querySelectorAll('button')).find(b => b.textContent?.includes(text));
    }

    function setState(overrides: Partial<DeepfakeState>): void {
        room.gameData = drawingState(overrides);
        render();
    }

    beforeEach(async () => {
        transport = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'playAgain', 'nextRound', 'getConnectionId']);
        transport.playAgain.and.resolveTo();
        transport.nextRound.and.resolveTo();
        await TestBed.configureTestingModule({
            imports: [DeepfakeGameComponent],
            providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
        }).compileComponents();
        fixture = TestBed.createComponent(DeepfakeGameComponent);
        component = fixture.componentInstance;
        room = {
            code: 'ABCD', state: 'Playing', roundNumber: 1,
            players: [
                { connectionId: 'table', name: 'TV', isScreen: true, isHost: true },
                { connectionId: 'amy', name: 'Amy' }, { connectionId: 'bob', name: 'Bob' }, { connectionId: 'cal', name: 'Cal' }
            ],
            gameData: drawingState()
        } as unknown as Room;
        component.room = room;
        component.myConnectionId = 'amy';
        render();
    });

    afterEach(() => fixture.destroy());

    it('keeps the secret card hidden until it is tapped', () => {
        const card = el().querySelector<HTMLButtonElement>('.secret-card')!;
        expect(card.textContent).toContain('Tap to see your secret card');
        expect(card.textContent).not.toContain('Penguin');
        card.click();
        fixture.detectChanges();
        expect(card.textContent).toContain('You are an artist');
        expect(card.textContent).toContain('Penguin');
    });

    it('shows the AI the category but never the word', () => {
        component.myConnectionId = 'cal';
        render();
        el().querySelector<HTMLButtonElement>('.secret-card')!.click();
        fixture.detectChanges();
        const card = el().querySelector('.secret-card')!.textContent!;
        expect(card).toContain('You are the AI');
        expect(card).toContain('Animals');
        expect(card).not.toContain('Penguin');
    });

    it('lets the artist whose turn it is draw and send one line', () => {
        expect(el().querySelector('.status')!.textContent).toContain('Your turn');
        component.draft = [];
        addPoint(component.draft, { x: 0.1, y: 0.1 });
        addPoint(component.draft, { x: 0.5, y: 0.6 });
        fixture.detectChanges();
        buttonWithText('Send line')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SUBMIT_STROKE', { pathData: '0.1000,0.1000;0.5000,0.6000' });
        expect(component.draft.length).toBe(0);
    });

    it('does not let anyone else draw', () => {
        component.myConnectionId = 'bob';
        render();
        expect(component.isMyTurn).toBeFalse();
        expect(el().querySelector('.status')!.textContent).toContain('Amy is drawing');
        component.draft = [{ x: 0, y: 0 }, { x: 1, y: 1 }];
        component.sendLine();
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('lets players vote for anyone but themselves', () => {
        setState({ phase: 'Voting', currentDrawerId: '' });
        const suspects = Array.from(el().querySelectorAll('.suspect')).map(b => b.textContent!.trim());
        expect(suspects).toEqual(['Bob', 'Cal']);
        buttonWithText('Cal')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SUBMIT_VOTE', { accusedId: 'cal' });
        component.vote('amy');
        expect(transport.sendGameAction).toHaveBeenCalledTimes(1);
    });

    it('gives only the caught AI a guess', () => {
        setState({ phase: 'Guessing', currentDrawerId: '', aiCaught: true });
        expect(el().querySelector('.guess')).toBeNull();
        component.myConnectionId = 'cal';
        render();
        component.aiGuess = '  penguin ';
        component.submitGuess();
        component.submitGuess();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SUBMIT_AI_GUESS', { guess: 'penguin' });
    });

    it('reveals the word, the AI and the points on the Table', () => {
        component.isScreen = true;
        component.myConnectionId = 'table';
        setState({
            phase: 'Results', outcome: 'Caught', aiCaught: true, aiGuess: 'Seal', currentDrawerId: '',
            votes: { amy: 'cal', bob: 'cal', cal: 'amy' }, roundPoints: { amy: 1, bob: 1 }
        });
        const results = el().querySelector('.results')!;
        expect(el().querySelector('.secret-card')).toBeNull();
        expect(results.textContent).toContain('The artists caught Cal!');
        expect(results.textContent).toContain('Penguin');
        expect(results.textContent).toContain('Seal');
        expect(results.querySelectorAll('.is-points').length).toBe(2);
    });

    it('lets the host skip an artist who dropped out', () => {
        (room.players[1] as { isConnected?: boolean }).isConnected = false;
        component.myConnectionId = 'bob';
        component.isHost = true;
        render();
        buttonWithText("Skip Amy's turn")!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SKIP', {});
    });

    it('lets the Table count votes using public voting progress', () => {
        (room.players[3] as { isConnected?: boolean }).isConnected = false;
        component.isScreen = true;
        component.myConnectionId = 'table';
        setState({ phase: 'Voting', currentDrawerId: '', votes: {}, votedIds: ['amy', 'bob'], aiConnectionId: '', prompt: '' });
        expect(component.votesIn).toBe(2);
        expect(el().querySelectorAll('.artists .tag').length).toBe(3);
        buttonWithText('Count the votes')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SKIP', {});
    });

    it('starts the next round, or a new game at the end', () => {
        component.handleNextRound();
        expect(transport.nextRound).toHaveBeenCalled();
    });

    it('sets the rules drawer', () => {
        const chrome = TestBed.inject(GameChromeService);
        expect(chrome.rules()).toBeTruthy();
    });
});

describe('deepfake models', () => {
    it('round-trips a stroke and clamps it to the canvas', () => {
        const path = pointsToPath([{ x: -1, y: 0.25 }, { x: 0.33333, y: 2 }]);
        expect(path).toBe('0.0000,0.2500;0.3333,1.0000');
        expect(pathToPoints(path)).toEqual([{ x: 0, y: 0.25 }, { x: 0.3333, y: 1 }]);
        expect(pathToPoints('')).toEqual([]);
    });

    it('drops points right on top of the last one', () => {
        const points = [{ x: 0.5, y: 0.5 }];
        expect(addPoint(points, { x: 0.5001, y: 0.5 })).toBeFalse();
        expect(addPoint(points, { x: 0.6, y: 0.5 })).toBeTrue();
    });

    it('counts votes and words the outcome', () => {
        const state = drawingState({ votes: { amy: 'cal', bob: 'cal', cal: 'bob' }, outcome: 'Escaped', accusedId: '' });
        expect(voteTally(state)[0]).toEqual({ id: 'cal', votes: 2 });
        expect(outcomeHeadline(state, 'Cal')).toContain('tied');
        expect(outcomeHeadline({ ...state, outcome: 'Guessed' }, 'Cal')).toContain('guessed the word');
    });
});
