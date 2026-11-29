import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CauldronChaosComponent } from './cauldron-chaos.component';
import { SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';
import { CauldronOrder, CauldronRoom, CauldronState, orderText, seatReads } from './cauldron-chaos.models';

function order(overrides: Partial<CauldronOrder> = {}): CauldronOrder {
    const issued = new Date();
    return {
        id: 'o1', controlId: 'c9', ownerId: 'bob', kind: 'Button', label: 'Sleepy Kettle', color: 'red', targetValue: 0,
        isPictureOrder: false, seconds: 10, issuedAt: issued.toISOString(), expiresAt: new Date(issued.getTime() + 10_000).toISOString(),
        ...overrides
    };
}

function setupState(): CauldronState {
    return {
        phase: 'Setup', preset: 'Mixed', level: 0, progress: 0, target: 0, stability: 10, maxStability: 10,
        completed: 0, missed: 0, levelsCleared: 0, boiledOver: false,
        seats: [
            { playerId: 'amy', readsText: true, hasChosen: false, controls: [] },
            { playerId: 'bob', readsText: false, hasChosen: true, controls: [] }
        ]
    };
}

function brewingState(): CauldronState {
    return {
        ...setupState(), phase: 'Brewing', level: 1, progress: 2, target: 6,
        seats: [
            {
                playerId: 'amy', readsText: true, hasChosen: true, order: order(),
                controls: [
                    { id: 'c1', kind: 'Button', label: 'Grumpy Newt', color: 'blue', value: 0 },
                    { id: 'c2', kind: 'Switch', label: 'Frosty Ladle', color: 'green', value: 0 },
                    { id: 'c3', kind: 'Dial', label: 'Wobbly Bellows', color: 'purple', value: 1 },
                    { id: 'c4', kind: 'Picture', label: 'Frog', emoji: '🐸', color: 'green', value: 0 }
                ]
            },
            {
                playerId: 'bob', readsText: false, hasChosen: true,
                order: order({ id: 'o2', controlId: 'c4', ownerId: 'amy', kind: 'Picture', label: 'Frog', emoji: '🐸', isPictureOrder: true }),
                controls: [{ id: 'c9', kind: 'Picture', label: 'Star', emoji: '⭐', color: 'yellow', value: 0 }]
            }
        ]
    };
}

describe('CauldronChaosComponent', () => {
    let fixture: ComponentFixture<CauldronChaosComponent>;
    let component: CauldronChaosComponent;
    let transport: jasmine.SpyObj<SignalRService>;
    let room: CauldronRoom;
    const el = (): HTMLElement => fixture.nativeElement;

    function render(): void {
        component.ngOnChanges();
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
    }

    function buttonWithText(text: string): HTMLButtonElement | undefined {
        return Array.from(el().querySelectorAll('button')).find(b => b.textContent?.includes(text));
    }

    beforeEach(async () => {
        transport = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'playAgain']);
        transport.playAgain.and.resolveTo();
        await TestBed.configureTestingModule({
            imports: [CauldronChaosComponent],
            providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
        }).compileComponents();
        fixture = TestBed.createComponent(CauldronChaosComponent);
        component = fixture.componentInstance;
        room = {
            state: 'Playing',
            players: [
                { connectionId: 'table', name: 'TV', isScreen: true, isHost: true },
                { connectionId: 'amy', name: 'Amy' }, { connectionId: 'bob', name: 'Bob' }
            ],
            gameData: setupState()
        };
        component.room = room;
        component.myConnectionId = 'amy';
        render();
    });

    afterEach(() => fixture.destroy());

    it('lets a Hand pick reading or pictures in a mixed game', () => {
        expect(el().textContent).toContain('Can you read the orders?');
        buttonWithText('Pictures')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('SET_READER', { reads: false });
        expect(el().querySelector('.start-btn')).toBeNull();
        expect(el().textContent).toContain('Waiting for the host');
    });

    it('tells Hands which preset the host chose instead of asking', () => {
        room.gameData!.preset = 'Pictures';
        render();
        expect(el().textContent).toContain('Everyone plays with pictures');
        component.chooseReading(true);
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('lets the Table choose a preset, see who reads, and start', () => {
        component.isScreen = true;
        component.myConnectionId = 'table';
        render();
        expect(el().querySelectorAll('.roster li').length).toBe(2);
        expect(el().querySelector('.roster-unsure')?.textContent).toContain('Amy');
        expect(el().querySelector('.roster-pictures')?.textContent).toContain('Bob');
        buttonWithText('Everyone reads')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('SET_PRESET', { preset: 'Readers' });
        buttonWithText('Start brewing')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('BEGIN', {});
        component.chooseReading(false);
        expect(transport.sendGameAction).toHaveBeenCalledTimes(2);
    });

    it('lets the host phone run setup when there is no Table, and needs two phones', () => {
        room.players = [{ connectionId: 'amy', name: 'Amy', isHost: true }];
        component.isHost = true;
        render();
        expect(component.canRunSetup).toBeTrue();
        expect(component.canBegin).toBeFalse();
        expect(el().textContent).toContain('needs at least 2 phones');
        component.begin();
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('shows a reader their order in words and sends their controls', () => {
        room.gameData = brewingState();
        render();
        expect(el().querySelector('.order-text')?.textContent).toContain('Tap the Sleepy Kettle');
        expect(el().querySelectorAll('.panel .ctl').length).toBe(4);
        buttonWithText('Grumpy Newt')!.click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('OPERATE', { controlId: 'c1' });
        (el().querySelector('.ctl-switch') as HTMLButtonElement).click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('OPERATE', { controlId: 'c2', value: 1 });
        const steps = el().querySelectorAll<HTMLButtonElement>('.dial-step');
        expect(steps.length).toBe(4);
        steps[3].click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('OPERATE', { controlId: 'c3', value: 3 });
        steps[1].click();
        expect(transport.sendGameAction).toHaveBeenCalledTimes(3);
        expect(component.progress).toBe('2 of 6 orders');
        expect(component.fill).toBe(33);
    });

    it('shows a picture player a big picture instead of words', () => {
        room.gameData = brewingState();
        component.myConnectionId = 'bob';
        render();
        expect(el().querySelector('.order-text')).toBeNull();
        expect(el().querySelector('.order-emoji')?.textContent).toContain('🐸');
        expect(el().querySelector('.panel.is-pictures')).not.toBeNull();
        (el().querySelector('.ctl-picture') as HTMLButtonElement).click();
        expect(transport.sendGameAction).toHaveBeenCalledWith('OPERATE', { controlId: 'c9' });
    });

    it('keeps the Table read-only and shows the cauldron', () => {
        room.gameData = brewingState();
        component.isScreen = true;
        component.myConnectionId = 'table';
        render();
        expect(el().querySelector('.pot')).not.toBeNull();
        expect(el().querySelector('.panel')).toBeNull();
        component.press(room.gameData!.seats[0].controls[0]);
        component.turn(room.gameData!.seats[0].controls[2], 2);
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('counts down locally and nudges the server once when an order runs out', () => {
        const state = brewingState();
        state.seats[0].order = order({ seconds: 1, expiresAt: new Date(Date.now() + 1).toISOString(), issuedAt: new Date().toISOString() });
        room.gameData = state;
        render();
        const due = state.seats[0].order!;
        expect(component.secondsLeft(due)).toBeLessThanOrEqual(1);
        spyOn(Date, 'now').and.returnValue(Date.parse(due.expiresAt) + 5_000);
        component.onTick();
        component.onTick();
        expect(component.secondsLeft(due)).toBe(0);
        expect(component.timeFraction(due)).toBe(0);
        expect(transport.sendGameAction).toHaveBeenCalledOnceWith('TICK', {});
    });

    it('waits for an order and shows the level-up break', () => {
        const state = brewingState();
        state.seats[0].order = null;
        room.gameData = state;
        render();
        expect(el().textContent).toContain('Stir and wait');
        state.phase = 'LevelUp';
        render();
        expect(el().querySelector('.level-up')?.textContent).toContain('Level 1 brewed');
        expect(component.status).toBe('Level 1 brewed!');
        expect(component.progress).toBe('');
    });

    it('celebrates or reports the boil-over, and the host can brew again', async () => {
        room.state = 'Finished';
        room.gameData = { ...brewingState(), phase: 'GameOver', levelsCleared: 3, completed: 1 };
        component.isHost = true;
        render();
        expect(el().querySelector('.finale h2')?.textContent).toContain('Potion complete');
        expect(el().textContent).toContain('3 levels');
        expect(el().textContent).toContain('1 order.');
        buttonWithText('Brew again')!.click();
        component.playAgain();
        expect(transport.playAgain).toHaveBeenCalledTimes(1);

        room.gameData = { ...room.gameData!, boiledOver: true, levelsCleared: 1 };
        render();
        expect(component.status).toContain('boiled over after 1 level');
        expect(el().textContent).toContain('Kaboom');
    });

    it('lets the host try again when brewing again fails', async () => {
        transport.playAgain.and.rejectWith(new Error('nope'));
        room.state = 'Finished';
        room.gameData = { ...brewingState(), phase: 'GameOver' };
        render();
        component.playAgain();
        expect(component.rematchPending).toBeTrue();
        // The component's 250 ms timer keeps the fixture from ever being stable, so wait one task for the rejection.
        await new Promise(resolve => setTimeout(resolve));
        expect(component.rematchPending).toBeFalse();
    });

    it('ignores presses while paused or before brewing', () => {
        room.gameData = brewingState();
        room.isPaused = true;
        render();
        component.press(room.gameData!.seats[0].controls[0]);
        room.isPaused = false;
        room.gameData!.phase = 'Setup';
        component.press(room.gameData!.seats[0].controls[0]);
        component.choosePreset('Readers');
        expect(transport.sendGameAction).not.toHaveBeenCalled();
    });

    it('shows a waiting line before the game data arrives', () => {
        room.gameData = undefined;
        render();
        expect(component.status).toContain('Lighting');
        expect(component.iRead).toBeTrue();
        expect(component.fill).toBe(0);
        expect(component.stabilityPercent).toBe(100);
    });
});

describe('Cauldron Chaos models', () => {
    it('words every kind of order', () => {
        expect(orderText(order())).toBe('Tap the Sleepy Kettle');
        expect(orderText(order({ kind: 'Switch', targetValue: 1 }))).toBe('Switch the Sleepy Kettle ON');
        expect(orderText(order({ kind: 'Switch', targetValue: 0 }))).toBe('Switch the Sleepy Kettle OFF');
        expect(orderText(order({ kind: 'Dial', targetValue: 2 }))).toBe('Turn the Sleepy Kettle to 2');
        expect(orderText(order({ kind: 'Picture', label: 'Frog', emoji: '🐸' }))).toBe('Tap the 🐸 Frog');
        expect(orderText(order({ kind: 'Picture', label: 'Frog', emoji: undefined }))).toBe('Tap the Frog');
    });

    it('lets the presets override each player', () => {
        const state = setupState();
        const reader = state.seats[0], kid = state.seats[1];
        expect(seatReads(state, reader)).toBeTrue();
        expect(seatReads(state, kid)).toBeFalse();
        expect(seatReads({ ...state, preset: 'Readers' }, kid)).toBeTrue();
        expect(seatReads({ ...state, preset: 'Pictures' }, reader)).toBeFalse();
    });
});
