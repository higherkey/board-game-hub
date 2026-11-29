import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NomDeCodeGameComponent } from './nom-de-code-game.component';
import { NomDeCodeCard, NomDeCodeState } from '../nom-de-code.models';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('NomDeCodeGameComponent', () => {
  let fixture: ComponentFixture<NomDeCodeGameComponent>;
  let component: NomDeCodeGameComponent;
  let transport: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;
  let state: NomDeCodeState;

  const players = [
    { connectionId: 'screen', name: 'Table', isScreen: true, isConnected: true },
    { connectionId: 'p1', name: 'Isaac', isScreen: false, isConnected: true },
    { connectionId: 'p2', name: 'Winter', isScreen: false, isConnected: true },
    { connectionId: 'p3', name: 'Ada', isScreen: false, isConnected: true },
    { connectionId: 'p4', name: 'Bo', isScreen: false, isConnected: true }
  ];

  const types: NomDeCodeCard['type'][] = ['Red', 'Blue', 'Neutral', 'Assassin', 'Red'];
  const grid = (): NomDeCodeCard[] => Array.from({ length: 25 }, (_, id) => ({
    id, word: `Word${id}`, type: types[id % types.length], isRevealed: false
  }));

  function show(patch: Partial<NomDeCodeState> = {}, room: Partial<Room> = {}): void {
    state = { ...state, ...patch };
    fixture.componentRef.setInput('room', { gameData: state, state: 'Playing', isPaused: false, players, ...room } as unknown as Room);
    fixture.detectChanges();
  }

  function as(id: string, host = false, table = false): void {
    fixture.componentRef.setInput('myConnectionId', id);
    fixture.componentRef.setInput('isHost', host);
    fixture.componentRef.setInput('isScreen', table);
    fixture.componentRef.setInput('isTable', table);
    fixture.componentRef.setInput('isHand', !table);
    fixture.detectChanges();
  }

  const el = (): HTMLElement => fixture.nativeElement;
  const buttons = (): HTMLButtonElement[] => Array.from(el().querySelectorAll('button'));
  const button = (text: string): HTMLButtonElement | undefined => buttons().find(b => b.textContent?.includes(text));
  const cards = (): HTMLButtonElement[] => Array.from(el().querySelectorAll('.card'));

  beforeEach(async () => {
    transport = jasmine.createSpyObj('SignalRService', ['submitGameAction']);
    transport.submitGameAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [NomDeCodeGameComponent], providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
    }).compileComponents();
    fixture = TestBed.createComponent(NomDeCodeGameComponent);
    component = fixture.componentInstance;
    chrome = TestBed.inject(GameChromeService);
    state = {
      phase: 'ClueGiving', playerOrder: ['p1', 'p2', 'p3', 'p4'],
      names: { p1: 'Isaac', p2: 'Winter', p3: 'Ada', p4: 'Bo' },
      teams: { p1: 'Red', p2: 'Red', p3: 'Blue', p4: 'Blue' },
      redSpymasterId: 'p1', blueSpymasterId: 'p3', startingTeam: 'Red', currentTeam: 'Red',
      grid: grid(), currentClue: null, guessesLeft: 0, guessesMade: 0, pointers: {},
      redTotal: 9, blueTotal: 8, redFound: 0, blueFound: 0, lastRevealedId: null, revealCount: 0, log: [],
      winner: null, winReason: null
    };
    as('p1');
    show();
  });

  it('registers its rules and publishes team progress', () => {
    expect(chrome.rules()).not.toBeNull();
    expect(chrome.progress()).toBe('Red 0/9 · Blue 0/8');
    expect(chrome.scores()?.map(s => s.name)).toEqual(['Red team', 'Blue team']);
    expect(chrome.scores()?.[0].active).toBeTrue();
  });

  describe('setup', () => {
    beforeEach(() => show({ phase: 'Setup', grid: [] }));

    it('lists both teams with their spymasters', () => {
      const teams = el().querySelectorAll('.team-card');
      expect(teams.length).toBe(2);
      expect(teams[0].textContent).toContain('Isaac');
      expect(teams[0].textContent).toContain('Spymaster');
      expect(teams[1].textContent).toContain('Ada');
    });

    it('lets a player switch teams or take the key', async () => {
      as('p2');
      button('Join Blue')!.click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('JOIN_TEAM', { team: 'Blue' });
      button("Be Red's spymaster")!.click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('BE_SPYMASTER', {});
    });

    it('only shows the host Start, and holds it back until the teams are ready', async () => {
      as('p2');
      expect(button('Start the game')).toBeUndefined();
      as('p1', true);
      expect(button('Start the game')!.disabled).toBeFalse();
      button('Start the game')!.click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('BEGIN', {});

      show({ teams: { p1: 'Red', p2: 'Red', p3: 'Blue', p4: 'Red' } });
      expect(button('Start the game')!.disabled).toBeTrue();
      expect(el().textContent).toContain('Blue needs at least 2 players');
    });
  });

  describe('clue giving', () => {
    it('shows the key and the clue box to the active spymaster', async () => {
      expect(el().querySelector('.grid.with-key')).not.toBeNull();
      expect(cards()[0].getAttribute('data-type')).toBe('Red');
      expect(chrome.status()).toBe('Your turn: give your team a clue');

      component.clueWord = 'Ocean';
      component.clueNumber = 2;
      fixture.detectChanges();
      await component.giveClue();
      expect(transport.submitGameAction).toHaveBeenCalledOnceWith('GIVE_CLUE', { word: 'Ocean', number: 2 });
    });

    it('refuses a clue that is on the board, or two words', async () => {
      component.clueWord = 'word3';
      expect(component.clueError).toBe('"Word3" is on the board');
      component.clueWord = 'deep sea';
      expect(component.clueError).toBe('One word only');
      await component.giveClue();
      expect(transport.submitGameAction).not.toHaveBeenCalled();
    });

    it('hides the key from agents and the Table', () => {
      as('p2');
      expect(el().querySelector('.grid.with-key')).toBeNull();
      expect(cards()[0].getAttribute('data-type')).toBeNull();
      expect(el().querySelector('.clue-form')).toBeNull();
      expect(el().textContent).toContain("Red's spymaster, Isaac, is thinking");

      as('screen', false, true);
      expect(el().querySelector('.grid.with-key')).toBeNull();
      expect(cards().every(c => c.disabled)).toBeTrue();
    });
  });

  describe('guessing', () => {
    beforeEach(() => {
      as('p2');
      show({ phase: 'Guessing', currentClue: { word: 'Ocean', number: 2, team: 'Red', giverId: 'p1' }, guessesLeft: 3 });
    });

    it('shows the clue to everyone', () => {
      expect(el().querySelector('.clue-word')?.textContent).toBe('Ocean');
      expect(el().textContent).toContain('3 guesses left');
    });

    it('points first, then guesses the pointed word', async () => {
      cards()[4].click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('POINT', { cardId: 4 });

      show({ pointers: { p2: 4 } });
      expect(cards()[4].classList).toContain('is-pointed');
      expect(cards()[4].querySelector('.pointers')?.textContent).toContain('W');
      button('Guess “Word4”')!.click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('GUESS', { cardId: 4 });
    });

    it('needs one guess before End turn', async () => {
      expect(button('End turn')!.disabled).toBeTrue();
      show({ guessesMade: 1 });
      button('End turn')!.click();
      await fixture.whenStable();
      expect(transport.submitGameAction).toHaveBeenCalledWith('END_TURN', {});
    });

    it('keeps the other team and the spymaster from guessing', () => {
      as('p3');
      expect(component.canGuess).toBeFalse();
      expect(el().querySelector('.guess-bar')).toBeNull();
      as('p1');
      expect(component.canGuess).toBeFalse();
      expect(el().textContent).toContain('No hints with your face');
    });

    it('lets a spymaster guess once their agents have all gone', () => {
      as('p1');
      show({}, { players: players.map(p => p.connectionId === 'p2' ? { ...p, isConnected: false } : p) } as unknown as Partial<Room>);
      expect(component.canGuess).toBeTrue();
    });
  });

  it('offers the key when a team\'s spymaster has dropped', () => {
    as('p2');
    show({}, { players: players.map(p => p.connectionId === 'p1' ? { ...p, isConnected: false } : p) } as unknown as Partial<Room>);
    expect(el().textContent).toContain('Red has no spymaster right now');
    expect(button('Take the key')).toBeDefined();
  });

  it('shows the winner and the whole key at the end', () => {
    as('p2');
    show({
      phase: 'GameOver', winner: 'Blue', winReason: 'Assassin', redFound: 3,
      grid: grid().map(c => ({ ...c, isRevealed: true, revealedBy: c.id === 3 ? 'Red' : null }))
    }, { state: 'Finished' } as unknown as Partial<Room>);
    expect(chrome.status()).toBe('Blue team wins!');
    expect(chrome.ended()).toBeTrue();
    expect(el().textContent).toContain('Red found the assassin, so Blue wins.');
    expect(cards()[3].getAttribute('data-type')).toBe('Assassin');
    expect(el().querySelector('.score.is-winner')?.textContent).toContain('Blue');
  });
});
