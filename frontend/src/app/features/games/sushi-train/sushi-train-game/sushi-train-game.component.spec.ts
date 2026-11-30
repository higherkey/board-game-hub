import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SushiTrainGameComponent } from './sushi-train-game.component';
import { SushiPlayerState, SushiTrainState, SushiType } from '../sushi-train.models';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('SushiTrainGameComponent', () => {
  let fixture: ComponentFixture<SushiTrainGameComponent>;
  let component: SushiTrainGameComponent;
  let transport: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;
  let state: SushiTrainState;

  const players = (patch: Record<string, object> = {}) => [
    { connectionId: 'screen', name: 'Table', isScreen: true, isConnected: true },
    { connectionId: 'p1', name: 'Isaac', isScreen: false, isConnected: true, ...patch['p1'] },
    { connectionId: 'p2', name: 'Winter', isScreen: false, isConnected: true, ...patch['p2'] },
    { connectionId: 'p3', name: 'Ada', isScreen: false, isConnected: true, ...patch['p3'] }
  ];

  const card = (id: string, type: SushiType, isNew = false) => ({ id, type, isNew });
  const seat = (id: string, name: string, patch: Partial<SushiPlayerState> = {}): SushiPlayerState => ({
    playerId: id, playerName: name, hand: [], tableau: [], puddings: [],
    selectedCardId: null, selectedCardId2: null, isUsingChopsticks: false, hasSelected: false,
    roundScore: 0, totalScore: 0, lastRoundLines: [], puddingScore: 0, ...patch
  });

  function show(patch: Partial<SushiTrainState> = {}, room: Partial<Room> = {}, playerPatch: Record<string, object> = {}): void {
    state = { ...state, ...patch };
    fixture.componentRef.setInput('room', { gameData: state, state: 'Playing', isPaused: false, players: players(playerPatch), ...room } as unknown as Room);
    fixture.detectChanges();
  }

  function as(id: string, table = false): void {
    fixture.componentRef.setInput('myConnectionId', id);
    fixture.componentRef.setInput('isScreen', table);
    fixture.componentRef.setInput('isTable', table);
    fixture.componentRef.setInput('isHand', !table);
    fixture.detectChanges();
  }

  const el = (): HTMLElement => fixture.nativeElement;
  const buttons = (): HTMLButtonElement[] => Array.from(el().querySelectorAll('button'));
  const button = (text: string): HTMLButtonElement | undefined => buttons().find(b => b.textContent?.includes(text));
  const dishes = (): HTMLButtonElement[] => Array.from(el().querySelectorAll('.hand .dish'));

  beforeEach(async () => {
    transport = jasmine.createSpyObj('SignalRService', ['submitGameAction']);
    transport.submitGameAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [SushiTrainGameComponent], providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
    }).compileComponents();
    fixture = TestBed.createComponent(SushiTrainGameComponent);
    component = fixture.componentInstance;
    chrome = TestBed.inject(GameChromeService);
    state = {
      round: 1, handSize: 9, isRoundOver: false, isGameOver: false, winnerIds: [],
      playerOrder: ['p1', 'p2', 'p3'],
      playerStates: {
        p1: seat('p1', 'Isaac', {
          hand: [card('a1', 'Tempura'), card('a2', 'NigiriSquid'), card('a3', 'Maki3')],
          tableau: [card('t1', 'Wasabi', true), card('t2', 'Chopsticks')],
          totalScore: 4
        }),
        p2: seat('p2', 'Winter', { hand: [card('b1', 'Dumpling'), card('b2', 'Dumpling'), card('b3', 'Pudding')], hasSelected: true, selectedCardId: 'b1' }),
        p3: seat('p3', 'Ada', { hand: [card('c1', 'Sashimi'), card('c2', 'Sashimi'), card('c3', 'Sashimi')], tableau: [card('t3', 'Maki1'), card('t4', 'Maki2')] })
      }
    };
  });

  it('shows my hand and sends a pick when I tap a dish', () => {
    as('p1');
    show();
    expect(dishes().length).toBe(3);
    dishes()[0].click();
    expect(transport.submitGameAction).toHaveBeenCalledWith('SUBMIT_SELECTION', { cardId: 'a1' });
  });

  it('marks nigiri that would land on my open Wasabi', () => {
    as('p1');
    show();
    const squid = dishes()[1];
    expect(squid.classList).toContain('boosted');
    expect(squid.getAttribute('aria-label')).toContain('tripled by your Wasabi');
    expect(squid.textContent).toContain('x3 on your Wasabi');
  });

  it('offers chopsticks when they are on my plate and sends the toggle', () => {
    as('p1');
    show();
    const chop = button('Use chopsticks');
    expect(chop).toBeTruthy();
    chop!.click();
    expect(transport.submitGameAction).toHaveBeenCalledWith('TOGGLE_CHOPSTICKS', {});
  });

  it('says who my hand passes to', () => {
    as('p3');
    show();
    expect(el().textContent).toContain('The rest goes to Isaac.');
  });

  it('shows the picked dish and lets me change it', () => {
    as('p2');
    show();
    const picked = dishes()[0];
    expect(picked.classList).toContain('picked');
    expect(component.status).toBe('Picked! Waiting for the others');
    expect(el().textContent).toContain('Tap another dish to change your mind.');
    picked.click();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
    dishes()[1].click();
    expect(transport.submitGameAction).toHaveBeenCalledWith('SUBMIT_SELECTION', { cardId: 'b2' });
  });

  it('shows every plate on the Table with who has picked, and no hands', () => {
    as('screen', true);
    show();
    expect(dishes().length).toBe(0);
    const plates = Array.from(el().querySelectorAll('.plates .plate'));
    expect(plates.length).toBe(3);
    expect(plates[1].textContent).toContain('Picked');
    expect(plates[0].textContent).toContain('Thinking');
    // Maki groups count rolls, not cards.
    expect(plates[2].querySelector('[aria-label="Maki, 3 rolls"]')).toBeTruthy();
    expect(component.status).toBe('Waiting for 2 diners');
  });

  it('keeps other plates off my phone when a Table is showing them, and shows them without one', () => {
    as('p1');
    show();
    expect(el().querySelectorAll('.plates .plate').length).toBe(0);
    show({}, { players: players().filter(p => !p.isScreen) } as unknown as Partial<Room>);
    expect(el().querySelectorAll('.plates .plate').length).toBe(2);
  });

  it('lets anyone pick for a diner who dropped off once everyone else has picked', () => {
    as('p1');
    state.playerStates['p1']!.hasSelected = true;
    state.playerStates['p1']!.selectedCardId = 'a1';
    show({}, {}, { p3: { isConnected: false } });
    const pickFor = button('Pick for Ada');
    expect(pickFor).toBeTruthy();
    pickFor!.click();
    expect(transport.submitGameAction).toHaveBeenCalledWith('PICK_FOR_AWAY', {});
  });

  it('does not offer to pick for someone who is just thinking', () => {
    as('p1');
    show();
    expect(button('Pick for')).toBeUndefined();
  });

  it('shows the round recap and starts the next round', () => {
    as('p1');
    state.playerStates['p1'] = seat('p1', 'Isaac', {
      roundScore: 11, totalScore: 11,
      lastRoundLines: [{ label: 'Tempura x2', points: 5 }, { label: 'Maki rolls (3)', points: 6 }],
      puddings: [card('pd', 'Pudding')]
    });
    show({ isRoundOver: true });
    expect(el().textContent).toContain('Tempura x2');
    expect(el().textContent).toContain('1 saved for the end');
    expect(component.status).toBe('Round 1 scores');
    button('Start round 2')!.click();
    expect(transport.submitGameAction).toHaveBeenCalledWith('NEXT_ROUND', {});
  });

  it('ranks the final scores and names the winner', () => {
    as('screen', true);
    state.playerStates['p1']!.totalScore = 30;
    state.playerStates['p2']!.totalScore = 41;
    state.playerStates['p2']!.puddingScore = 6;
    state.playerStates['p3']!.totalScore = 12;
    show({ isGameOver: true, isRoundOver: true, round: 3, winnerIds: ['p2'] });
    const names = Array.from(el().querySelectorAll('.rank-name')).map(n => n.textContent?.trim());
    expect(names).toEqual(['Winter', 'Isaac', 'Ada']);
    expect(component.status).toBe('Winter wins!');
    expect(chrome.ended()).toBeTrue();
    expect(button('Start round')).toBeUndefined();
  });

  it('publishes the round, plate and scores to the game bar', () => {
    as('p1');
    show();
    expect(chrome.progress()).toBe('Round 1 of 3 · Plate 7 of 9');
    expect(chrome.scores()?.map(s => s.score)).toEqual([4, 0, 0]);
    expect(chrome.scores()?.find(s => s.id === 'p1')?.isMe).toBeTrue();
    expect(chrome.rules()).toBeTruthy();
  });

  it('tells a late joiner they will get a seat next game', () => {
    as('newcomer');
    show();
    expect(el().textContent).toContain("You'll get a seat next game");
    expect(dishes().length).toBe(0);
  });

  it('ignores taps while the game is paused', () => {
    as('p1');
    show({}, { isPaused: true });
    dishes()[0].click();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });
});
