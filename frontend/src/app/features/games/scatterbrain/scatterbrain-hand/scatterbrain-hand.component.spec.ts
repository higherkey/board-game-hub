import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ScatterbrainHandComponent } from './scatterbrain-hand.component';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('ScatterbrainHandComponent', () => {
  let component: ScatterbrainHandComponent;
  let fixture: ComponentFixture<ScatterbrainHandComponent>;
  let signalRMock: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;

  function createRoom(overrides: Partial<Room> = {}, gameData: any = {}): Room {
    return {
      code: 'TEST',
      players: [
        { connectionId: 'p1', name: 'Ana', isHost: true, isReady: true, isScreen: false, score: 3 },
        { connectionId: 'p2', name: 'Ben', isHost: false, isReady: true, isScreen: false, score: 5 },
        { connectionId: 'tv', name: 'TV', isHost: false, isReady: true, isScreen: true, score: 0 }
      ],
      state: 'Playing',
      gameType: 'Scatterbrain',
      settings: { timerDurationSeconds: 60, letterMode: 0, totalRounds: 3 } as any,
      gameState: {},
      gameData: { phase: 'Writing', currentLetter: 'S', categories: ['City', 'Food', 'Animal'], ...gameData },
      playerAnswers: { p1: ['Seattle', 'Soup', ''] },
      roundNumber: 1,
      isPaused: false,
      nextGameVotes: {},
      roundScores: {},
      undoSettings: { allowVoting: true, hostOnly: false },
      currentVote: null,
      ...overrides
    };
  }

  function setRoom(room: Room) {
    const previous = component.room;
    component.room = room;
    component.ngOnChanges({ room: { previousValue: previous, currentValue: room, firstChange: false, isFirstChange: () => false } });
    fixture.detectChanges();
  }

  beforeEach(async () => {
    signalRMock = jasmine.createSpyObj('SignalRService', ['submitAnswers', 'sendGameAction']);

    await TestBed.configureTestingModule({
      imports: [ScatterbrainHandComponent],
      providers: [
        { provide: SignalRService, useValue: signalRMock },
        GameChromeService
      ]
    }).compileComponents();

    chrome = TestBed.inject(GameChromeService);
    fixture = TestBed.createComponent(ScatterbrainHandComponent);
    component = fixture.componentInstance;
    component.room = createRoom();
    component.myConnectionId = 'p1';
    component.isHost = true;
    fixture.detectChanges();
  });

  it('restores saved answers and publishes the rules, letter and round', () => {
    expect(component.answers).toEqual(['Seattle', 'Soup', '']);
    expect(component.saved).toBeTrue();
    expect(chrome.rules()).not.toBeNull();
    expect(chrome.status()).toBe('Letter S');
    expect(chrome.progress()).toBe('Round 1 of 3');
    expect(chrome.autoEndRound()).toBeTrue();
  });

  it('saves the sheet a moment after typing stops, and only when it changed', fakeAsync(() => {
    component.onAnswerChange(2, ' Snake ');
    component.onAnswerChange(2, ' Snake  ');
    tick(ScatterbrainHandComponent.SAVE_DELAY_MS);
    expect(signalRMock.submitAnswers).toHaveBeenCalledOnceWith(['Seattle', 'Soup', 'Snake']);

    component.submitAnswers();
    expect(signalRMock.submitAnswers).toHaveBeenCalledTimes(1);
  }));

  it('sends the sheet at the buzzer', () => {
    const room = createRoom({ roundEndTime: new Date(Date.now() - 100).toISOString() });
    setRoom(room);
    component.answers[2] = 'Snake';
    (component as any).watchClock();
    expect(signalRMock.submitAnswers).toHaveBeenCalledOnceWith(['Seattle', 'Soup', 'Snake']);
  });

  it('starts a fresh sheet on a new round', () => {
    setRoom(createRoom({ roundNumber: 2, playerAnswers: {} }, { currentLetter: 'B' }));
    expect(component.answers).toEqual(['', '', '']);
  });

  it('lets the host move on to checking', () => {
    component.startChecking();
    expect(signalRMock.sendGameAction).toHaveBeenCalledWith('NEXT_PHASE', {});
  });

  describe('while checking', () => {
    const results = {
      p1: [{ points: 1, mark: 'Unique' }, { points: 0, mark: 'Duplicate' }, { points: 0, mark: 'Empty' }],
      p2: [{ points: 0, mark: 'WrongLetter' }, { points: 0, mark: 'Duplicate' }, { points: 2, mark: 'Unique' }]
    };

    beforeEach(() => {
      setRoom(createRoom({ playerAnswers: { p1: ['Seattle', 'Soup', ''], p2: ['Boston', 'soup', 'Silver Snake'] } }, { phase: 'Validation', results }));
    });

    it('lists every writer but the Table for each category, with marks', () => {
      const rows = component.rows(2);
      expect(rows.map(r => r.name)).toEqual(['Ana', 'Ben']);
      expect(rows[1]).toEqual(jasmine.objectContaining({ answer: 'Silver Snake', mark: 'Unique', points: 2 }));
      expect(fixture.nativeElement.textContent).toContain('Wrong letter');
      expect(chrome.autoEndRound()).toBeFalse();
    });

    it("challenges someone else's answer but never your own or a blank", () => {
      const [mine, theirs] = component.rows(0);
      expect(component.canChallenge(mine)).toBeFalse();
      expect(component.canChallenge(theirs)).toBeTrue();
      expect(component.canChallenge(component.rows(2)[0])).toBeFalse();

      component.challengeWord(theirs, 0);
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('CHALLENGE_WORD', { targetPlayerId: 'p2', categoryIndex: 0 });
    });

    it('lets the host strike an answer and score the round', () => {
      component.toggleVeto(component.rows(0)[1], 0);
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('TOGGLE_VETO', { targetPlayerId: 'p2', categoryIndex: 0 });

      component.scoreRound();
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('NEXT_PHASE', {});
    });

    it('does not let a player strike answers', () => {
      component.isHost = false;
      component.toggleVeto(component.rows(0)[1], 0);
      component.scoreRound();
      expect(signalRMock.sendGameAction).not.toHaveBeenCalled();
    });

    it('shows the vote and records yours', () => {
      setRoom(createRoom({ playerAnswers: { p2: ['Boston'] } }, {
        phase: 'Validation', results,
        activeChallenge: { targetPlayerId: 'p2', categoryIndex: 0, challengerId: 'p1', votes: { p1: false } }
      }));
      expect(component.challengedAnswer).toBe('Boston');
      expect(component.hasVoted()).toBeTrue();
      expect(component.voteCount).toBe(1);
      expect(component.voterCount).toBe(2);
      expect(chrome.status()).toBe('Vote on "Boston"');

      component.myConnectionId = 'p2';
      expect(component.hasVoted()).toBeFalse();
      component.voteChallenge(true);
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('VOTE_WORD', { approve: true });

      component.closeVote();
      expect(signalRMock.sendGameAction).toHaveBeenCalledWith('RESOLVE_CHALLENGE', {});
    });

    it('holds scoring while a vote is open', () => {
      setRoom(createRoom({}, { phase: 1, results, activeChallenge: { targetPlayerId: 'p2', categoryIndex: 0, challengerId: 'p1', votes: {} } }));
      component.scoreRound();
      expect(signalRMock.sendGameAction).not.toHaveBeenCalled();
      const score = fixture.debugElement.queryAll(By.css('button')).find(b => b.nativeElement.textContent.includes('Score the round'));
      expect(score?.nativeElement.disabled).toBeTrue();
    });

    it('stops saving once writing is over', () => {
      component.answers[2] = 'Snail';
      component.submitAnswers();
      expect(signalRMock.submitAnswers).not.toHaveBeenCalled();
    });
  });

  it('shows your round score, place and answers on the results', () => {
    setRoom(createRoom({ roundScores: { p1: 4, p2: 1 } }, {
      phase: 'Result',
      results: { p1: [{ points: 4, mark: 'Unique' }, { points: 0, mark: 'Vetoed' }, { points: 0, mark: 'Empty' }] }
    }));
    expect(component.myRoundScore).toBe(4);
    expect(component.myPlace).toBe(2);
    expect(component.standings.map(s => s.name)).toEqual(['Ben', 'Ana']);
    expect(component.myRow(1)?.mark).toBe('Vetoed');
    expect(fixture.nativeElement.textContent).toContain('+4');
  });
});
