import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AnimalSoundsGameComponent } from './animal-sounds-game.component';
import { SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { AnimalCard, AnimalSoundsRoom, AnimalSoundsState, barnPercent } from '../animal-sounds.models';

const cow: AnimalCard = { id: 'cow', name: 'Cow', emoji: '🐮' };
const others: AnimalCard[] = ['horse', 'zebra', 'ox', 'sheep', 'goat', 'pig', 'dog', 'cat']
    .map(id => ({ id, name: id[0].toUpperCase() + id.slice(1), emoji: '🐾' }));

function newState(overrides: Partial<AnimalSoundsState> = {}): AnimalSoundsState {
    return {
        phase: 'Performing', turnOrder: ['nm', 'kid', 'gran'], turnIndex: 0, totalTurns: 6, noisemakerId: 'nm',
        animal: cow, twist: null, swapUsed: false, levels: { kid: 'Little' },
        options: { kid: [cow, ...others.slice(0, 3)], gran: [cow, ...others] }, guesses: {},
        lastCorrect: [], lastPoints: {}, barnCount: 3, barnGoal: 8, barnFull: false, barn: ['🐮', '🐮', '🐮'],
        ...overrides
    };
}

describe('AnimalSoundsGameComponent', () => {
    let fixture: ComponentFixture<AnimalSoundsGameComponent>;
    let component: AnimalSoundsGameComponent;
    let transport: jasmine.SpyObj<SignalRService>;
    let chrome: GameChromeService;

    function show(me: string, state: AnimalSoundsState, extra: Partial<AnimalSoundsGameComponent> = {}): void {
        const room: AnimalSoundsRoom = {
            state: 'Playing', gameData: state,
            players: [
                { connectionId: 'tv', name: 'TV', isScreen: true },
                { connectionId: 'nm', name: 'Dana', score: 2 },
                { connectionId: 'kid', name: 'Milo', score: 1 },
                { connectionId: 'gran', name: 'Gran', score: 0 }
            ]
        };
        component.room = room;
        component.myConnectionId = me;
        component.isScreen = me === 'tv';
        Object.assign(component, extra);
        component.ngOnChanges();
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
    }

    const el = (): HTMLElement => fixture.nativeElement;

    beforeEach(async () => {
        transport = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'playAgain']);
        transport.playAgain.and.resolveTo();
        await TestBed.configureTestingModule({
            imports: [AnimalSoundsGameComponent],
            providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
        }).compileComponents();
        fixture = TestBed.createComponent(AnimalSoundsGameComponent);
        component = fixture.componentInstance;
        chrome = TestBed.inject(GameChromeService);
    });

    it('gives a Little player four big pictures with no words and sends their tap', () => {
        show('kid', newState());
        const picks = el().querySelectorAll<HTMLButtonElement>('.grid.is-little .pick');
        expect(picks.length).toBe(4);
        expect(el().querySelector('.pick-name')).toBeNull();
        el().querySelector<HTMLButtonElement>('[aria-label="Cow"]')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('GUESS', { animalId: 'cow' });
    });

    it('gives a Big player nine labelled pictures and locks them after a tap', () => {
        show('gran', newState({ guesses: { gran: 'horse' } }));
        expect(el().querySelectorAll('.grid .pick').length).toBe(9);
        expect(el().querySelectorAll('.pick-name').length).toBe(9);
        expect(el().querySelector('.pick.is-picked')?.getAttribute('aria-label')).toBe('Horse');
        component.guess(cow);
        expect(transport.sendGameAction).not.toHaveBeenCalled();
        expect(el().textContent).toContain('Locked in!');
    });

    it('switches a player’s picture size', () => {
        show('gran', newState());
        el().querySelector<HTMLButtonElement>('.level-btn')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SET_LEVEL', { level: 'Little' });
    });

    it('shows the noisemaker the secret animal and the twist, with swap and reveal', () => {
        show('nm', newState({ twist: { id: 'whisper', text: 'Whisper it', emoji: '🤫' } }));
        expect(el().querySelector('.secret .animal-name')?.textContent).toContain('Cow');
        expect(el().querySelector('.twist')?.textContent).toContain('Whisper it');
        expect(el().querySelector('.grid')).toBeNull();
        expect(chrome.status()).toBe('Your turn to make the noise!');

        const buttons = Array.from(el().querySelectorAll<HTMLButtonElement>('.turn-actions button'));
        buttons.find(b => b.textContent?.includes('Swap'))!.click();
        buttons.find(b => b.textContent?.includes('Reveal'))!.click();
        expect(transport.sendGameAction.calls.allArgs()).toEqual([['SWAP', {}], ['REVEAL', {}]]);
    });

    it('hides the swap once someone has tapped', () => {
        show('nm', newState({ guesses: { kid: 'cow' } }));
        expect(component.canSwap).toBeFalse();
        expect(el().textContent).not.toContain('Swap');
    });

    it('never shows the secret animal on the Table', () => {
        show('tv', newState());
        expect(el().querySelector('.secret')).toBeNull();
        expect(el().querySelector('.grid')).toBeNull();
        expect(el().querySelector('.level-picker')).toBeNull();
        expect(el().querySelector('.stage-title')?.textContent).toContain('Dana is making a noise!');
        expect(el().querySelectorAll('.barn-animals span').length).toBe(3);
    });

    it('keeps reveal and next from a guesser who is not the host', () => {
        show('kid', newState());
        expect(el().querySelector('.turn-actions')).toBeNull();
        component.reveal();
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('shows who got it at the reveal and lets the Table move on', () => {
        show('tv', newState({ phase: 'Reveal', lastCorrect: ['kid'], lastPoints: { kid: 1, nm: 1 } }));
        expect(el().textContent).toContain('It was a Cow!');
        expect(el().textContent).toContain('Got it: Milo');
        el().querySelector<HTMLButtonElement>('.turn-actions button')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('NEXT', {});
    });

    it('tells a player they got it and labels the last turn Finish', () => {
        show('kid', newState({ phase: 'Reveal', turnIndex: 5, lastCorrect: ['kid'], lastPoints: { kid: 1 } }), { isHost: true });
        expect(el().textContent).toContain('You got it! +1');
        expect(el().querySelector('.turn-actions button')?.textContent).toContain('Finish');
    });

    it('celebrates a full barn at the end and offers the host a rematch', () => {
        show('nm', newState({ phase: 'GameOver', barnCount: 8, barnFull: true }), { isHost: true });
        expect(chrome.status()).toBe('The barn is full! Everyone wins!');
        expect(chrome.ended()).toBeTrue();
        el().querySelector<HTMLButtonElement>('.turn-actions button')!.click();
        expect(transport.playAgain).toHaveBeenCalled();
    });

    it('publishes progress and marks the noisemaker in the scores', () => {
        show('gran', newState({ turnIndex: 1 }));
        expect(chrome.progress()).toBe('Animal 2 of 6');
        expect(chrome.scores()?.find(e => e.active)?.name).toBe('Dana');
        expect(chrome.scores()?.some(e => e.name === 'TV')).toBeFalse();
    });

    it('works out how full the barn is', () => {
        expect(barnPercent(newState())).toBe(38);
        expect(barnPercent(newState({ barnCount: 20 }))).toBe(100);
        expect(barnPercent(undefined)).toBe(0);
    });
});
