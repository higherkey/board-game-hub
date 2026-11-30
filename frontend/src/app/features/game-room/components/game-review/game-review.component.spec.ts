import { ComponentFixture, TestBed } from '@angular/core/testing';
import { GameReviewComponent } from './game-review.component';
import { Player, Room, SignalRService } from '../../../../services/signalr.service';

const player = (connectionId: string, name: string, score: number, extra: Partial<Player> = {}): Player => ({
    connectionId, name, score, isHost: false, isReady: true, isScreen: false, ...extra,
});

const players = [
    player('a', 'Ada', 3, { isHost: true }),
    player('b', 'Ben', 7),
    player('c', 'Cy', 5),
    player('screen', 'Table', 0, { isScreen: true }),
];

const makeRoom = (overrides: Partial<Room> & { playerAnswers?: Record<string, string[]> } = {}): Room => ({
    code: 'TEST',
    players,
    state: 'Finished',
    resultPhase: 'RoundResults',
    settings: { timerDurationSeconds: 60, letterMode: 0 },
    gameType: 'Scatterbrain',
    gameState: { categories: ['Fruit', 'Animal', 'City'] },
    gameData: {},
    roundNumber: 1,
    isPaused: false,
    roundScores: { a: 1, b: 2 },
    nextGameVotes: {},
    currentVote: null,
    undoSettings: { allowVoting: true, hostOnly: false },
    playerAnswers: {
        a: ['Apple', 'Cat', ''],
        b: [' apple ', 'Dog', 'Paris'],
        c: ['Banana', 'cat'],
        screen: ['ignored', 'ignored', 'ignored'],
    },
    ...overrides,
} as Room);

describe('GameReviewComponent', () => {
    let component: GameReviewComponent;
    let fixture: ComponentFixture<GameReviewComponent>;
    let signalr: jasmine.SpyObj<SignalRService>;

    const render = (room: Room, isHost = false) => {
        fixture.componentRef.setInput('room', room);
        fixture.componentRef.setInput('isHost', isHost);
        fixture.detectChanges();
    };

    const page = (): HTMLElement => fixture.nativeElement as HTMLElement;
    const answer = (category: number, playerId: string) =>
        component.reviews[category].answers.find(a => a.playerId === playerId)!;

    beforeEach(async () => {
        signalr = jasmine.createSpyObj<SignalRService>('SignalRService', ['nextRound', 'playAgain']);
        signalr.nextRound.and.resolveTo();
        signalr.playAgain.and.resolveTo();

        await TestBed.configureTestingModule({
            imports: [GameReviewComponent],
            providers: [{ provide: SignalRService, useValue: signalr }],
        }).compileComponents();

        fixture = TestBed.createComponent(GameReviewComponent);
        component = fixture.componentInstance;
    });

    it('builds one review per category with an answer from each hand, not the Table', () => {
        render(makeRoom());

        expect(component.reviews.map(r => r.category)).toEqual(['Fruit', 'Animal', 'City']);
        for (const review of component.reviews) {
            expect(review.answers.map(a => a.playerId)).toEqual(['a', 'b', 'c']);
        }
    });

    it('scores unique answers and zeroes duplicates, ignoring case and spaces', () => {
        render(makeRoom());

        expect(answer(0, 'a')).toEqual(jasmine.objectContaining({ text: 'Apple', isValid: false, points: 0 }));
        expect(answer(0, 'b')).toEqual(jasmine.objectContaining({ isValid: false, points: 0 }));
        expect(answer(0, 'c')).toEqual(jasmine.objectContaining({ text: 'Banana', isValid: true, points: 1 }));
        expect(answer(1, 'a').isValid).toBeFalse();
        expect(answer(1, 'c').isValid).toBeFalse();
        expect(answer(1, 'b')).toEqual(jasmine.objectContaining({ text: 'Dog', isValid: true, points: 1 }));
    });

    it('treats a blank or missing answer as no points', () => {
        render(makeRoom());

        expect(answer(2, 'a')).toEqual(jasmine.objectContaining({ text: '', isValid: false, points: 0 }));
        expect(answer(2, 'c')).toEqual(jasmine.objectContaining({ text: '', isValid: false, points: 0 }));
        expect(answer(2, 'b').isValid).toBeTrue();
        expect(page().textContent).toContain('(No Answer)');
    });

    it('copes with a room that has no answers yet', () => {
        render(makeRoom({ playerAnswers: undefined }));

        expect(component.reviews.length).toBe(3);
        expect(component.reviews.every(r => r.answers.every(a => a.text === '' && a.points === 0))).toBeTrue();
    });

    it('shows no reviews when the game has no categories', () => {
        render(makeRoom({ gameState: {} }));

        expect(component.reviews).toEqual([]);
        expect(page().querySelectorAll('.accordion-item').length).toBe(0);
    });

    it('lists hands by total score with each round score', () => {
        render(makeRoom());

        expect(component.sortedPlayers.map(p => p.name)).toEqual(['Ben', 'Cy', 'Ada']);
        const rows = Array.from(page().querySelectorAll('tbody tr')).map(r =>
            Array.from(r.querySelectorAll('td')).map(td => td.textContent!.replace(/\s+/g, ' ').trim()));
        expect(rows).toEqual([['Ben', '+2', '7'], ['Cy', '+0', '5'], ['Ada HOST', '+1', '3']]);
    });

    it('keeps the score table in step when the room changes', () => {
        render(makeRoom());
        render(makeRoom({ players: [player('a', 'Ada', 9, { isHost: true }), player('b', 'Ben', 7)] }));

        expect(component.sortedPlayers.map(p => p.name)).toEqual(['Ada', 'Ben']);
    });

    it('hides the host controls from other players', () => {
        render(makeRoom());

        expect(page().querySelector('.card-header button')).toBeNull();
        expect(page().querySelector('.alert-info')).toBeNull();
    });

    it('lets the host start the next round', () => {
        render(makeRoom(), true);
        const next = page().querySelector<HTMLButtonElement>('.card-header button')!;

        expect(next.textContent).toContain('Next Round');
        next.click();

        expect(signalr.nextRound).toHaveBeenCalledTimes(1);
        expect(signalr.playAgain).not.toHaveBeenCalled();
    });

    it('offers Play Again once the game is over', () => {
        render(makeRoom({ resultPhase: 'GameOver' }), true);
        const again = page().querySelector<HTMLButtonElement>('.card-header button')!;

        expect(component.isGameOver).toBeTrue();
        expect(again.textContent).toContain('Play Again');
        again.click();

        expect(signalr.playAgain).toHaveBeenCalledTimes(1);
        expect(signalr.nextRound).not.toHaveBeenCalled();
    });
});
