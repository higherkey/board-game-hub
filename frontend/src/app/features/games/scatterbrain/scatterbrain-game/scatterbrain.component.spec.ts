import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { ScatterbrainComponent } from './scatterbrain.component';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('ScatterbrainComponent (Table)', () => {
  let component: ScatterbrainComponent;
  let fixture: ComponentFixture<ScatterbrainComponent>;
  let signalRMock: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;

  function createRoom(gameData: any = {}, overrides: Partial<Room> = {}): Room {
    return {
      code: 'TEST',
      players: [
        { connectionId: 'tv', name: 'TV', isHost: true, isReady: true, isScreen: true, score: 0 },
        { connectionId: 'p1', name: 'Ana', isHost: false, isReady: true, isScreen: false, score: 2 },
        { connectionId: 'p2', name: 'Ben', isHost: false, isReady: true, isScreen: false, score: 0 }
      ],
      state: 'Playing',
      gameType: 'Scatterbrain',
      settings: { timerDurationSeconds: 60, letterMode: 0, totalRounds: 3 } as any,
      gameState: {},
      gameData: { phase: 'Writing', currentLetter: 'B', categories: ['Animal', 'Food'], ...gameData },
      playerAnswers: { p1: ['Bear', ''], p2: ['Bison', 'Bread'] },
      roundNumber: 2,
      isPaused: false,
      nextGameVotes: {},
      roundScores: {},
      undoSettings: { allowVoting: true, hostOnly: false },
      currentVote: null,
      ...overrides
    };
  }

  function setRoom(room: Room) {
    component.room = room;
    component.ngOnChanges();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    signalRMock = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'pauseGame', 'resumeGame']);
    await TestBed.configureTestingModule({
      imports: [ScatterbrainComponent],
      providers: [{ provide: SignalRService, useValue: signalRMock }, GameChromeService]
    }).compileComponents();

    chrome = TestBed.inject(GameChromeService);
    fixture = TestBed.createComponent(ScatterbrainComponent);
    component = fixture.componentInstance;
    component.room = createRoom();
    component.myConnectionId = 'tv';
    component.isHost = true;
    component.isScreen = true;
    fixture.detectChanges();
  });

  it('shows the letter, the categories and how far each writer has got', () => {
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Animal');
    expect(component.players.map(p => p.name)).toEqual(['Ana', 'Ben']);
    expect(component.filled('p1')).toBe(1);
    expect(component.filled('p2')).toBe(2);
    expect(chrome.status()).toBe('Letter B');
    expect(chrome.progress()).toBe('Round 2 of 3');
    expect(chrome.rules()).not.toBeNull();
  });

  it('lets a host on the Table end writing', () => {
    component.endWriting();
    expect(signalRMock.sendGameAction).toHaveBeenCalledWith('NEXT_PHASE', {});
  });

  it('shows how many Hands have sent their final sheet', () => {
    setRoom(createRoom({ finalizedHands: ['p1'] }));
    expect(component.submittedCount).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('1 / 2 submitted');
  });

  it('nudges the server once the grace is over', fakeAsync(() => {
    const table = TestBed.createComponent(ScatterbrainComponent);
    table.componentInstance.room = createRoom({}, { roundEndTime: new Date(Date.now() - 60_000).toISOString() });
    table.componentInstance.myConnectionId = 'tv';
    table.detectChanges();
    tick(600);
    expect(signalRMock.sendGameAction).toHaveBeenCalledWith('TICK', {});
    table.destroy();
  }));

  it('counts connected Hands for challenge progress and excludes the Table', () => {
    const seated = { name: 'Player', score: 0, isHost: false, isReady: true, isScreen: false };
    setRoom(createRoom({ phase: 'Validation', results: {}, activeChallenge: { targetPlayerId: 'p1', categoryIndex: 0, challengerId: 'p2', votes: { p1: true } } }, {
      players: [
        { ...seated, connectionId: 'p1', isConnected: true },
        { ...seated, connectionId: 'p2', isConnected: true },
        { ...seated, connectionId: 'away', isConnected: false },
        { ...seated, connectionId: 'table', isConnected: true, isScreen: true }
      ] as any
    }));
    expect(component.totalVoters).toBe(2);
    expect(component.votePercentage).toBe(50);
  });

  describe('while checking', () => {
    const results = {
      p1: [{ points: 0, mark: 'Vetoed' }, { points: 0, mark: 'Empty' }],
      p2: [{ points: 1, mark: 'Unique' }, { points: 1, mark: 'Unique' }]
    };

    beforeEach(() => setRoom(createRoom({ phase: 'Validation', results })));

    it('lays out every answer with its mark', () => {
      expect(component.cell(0, 'p1')?.mark).toBe('Vetoed');
      expect(component.cellClass(component.cell(0, 'p1'))).toBe('sb-out');
      expect(component.cellClass(component.cell(0, 'p2'))).toBe('sb-unique');
      expect(fixture.nativeElement.textContent).toContain('Thrown out');
    });

    it('strikes answers for the host but skips blanks', () => {
      component.toggleVeto('p2', 1);
      component.toggleVeto('p1', 1);
      expect(signalRMock.sendGameAction).toHaveBeenCalledOnceWith('TOGGLE_VETO', { targetPlayerId: 'p2', categoryIndex: 1 });
    });

    it('tallies an open vote and lets the host close it', () => {
      setRoom(createRoom({ phase: 'Validation', results, activeChallenge: { targetPlayerId: 'p2', categoryIndex: 1, challengerId: 'p1', votes: { p1: false, p2: true } } }));
      expect(component.challengedAnswer).toBe('Bread');
      expect(component.keepVotes).toBe(1);
      expect(component.rejectVotes).toBe(1);
      expect(component.totalVoters).toBe(2);
      expect(component.votePercentage).toBe(100);

      component.scoreRound();
      expect(signalRMock.sendGameAction).not.toHaveBeenCalled();
      component.toggleVeto('p2', 1);
      expect(signalRMock.sendGameAction).not.toHaveBeenCalled();

      component.closeVote();
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('RESOLVE_CHALLENGE', {});
    });

    it('scores the round', () => {
      component.scoreRound();
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('NEXT_PHASE', {});
    });

    it('does nothing for a Table that is not the host', () => {
      component.isHost = false;
      component.toggleVeto('p2', 0);
      component.scoreRound();
      component.closeVote();
      expect(signalRMock.sendGameAction).not.toHaveBeenCalled();
    });
  });

  it('ranks the standings on the results', () => {
    setRoom(createRoom({ phase: 'Result', results: {} }, { roundScores: { p1: 1, p2: 3 }, players: [
      { connectionId: 'tv', name: 'TV', isHost: true, isReady: true, isScreen: true, score: 0 },
      { connectionId: 'p1', name: 'Ana', isHost: false, isReady: true, isScreen: false, score: 3 },
      { connectionId: 'p2', name: 'Ben', isHost: false, isReady: true, isScreen: false, score: 3 }
    ] }));
    expect(component.standings.map(s => s.name)).toEqual(['Ben', 'Ana']);
    expect(fixture.nativeElement.textContent).toContain('Round 2 results');
    expect(chrome.status()).toBe('Round results');
  });
});
