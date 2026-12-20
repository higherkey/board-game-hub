import { TestBed } from '@angular/core/testing';
import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { Room, SignalRService } from './signalr.service';
import { AuthService } from './auth.service';
import { ToastService } from '../shared/services/toast.service';
import { LoggerService } from '../core/services/logger.service';

/** Covers the thin hub wrappers, host checks, active-room storage and game history mapping (#95). */
describe('SignalRService hub calls', () => {
  let service: SignalRService;
  let hub: any;

  const room = (overrides: Partial<Room> = {}): Room => ({ code: 'ROOM1', players: [], ...overrides } as Room);

  beforeEach(() => {
    localStorage.removeItem('my_active_rooms');
    hub = jasmine.createSpyObj('HubConnection', ['start', 'invoke', 'on', 'stop', 'off', 'onreconnected', 'onreconnecting', 'onclose']);
    hub.state = HubConnectionState.Connected;
    hub.start.and.resolveTo();
    hub.invoke.and.resolveTo();

    const builder = jasmine.createSpyObj('HubConnectionBuilder', ['withUrl', 'withAutomaticReconnect', 'build']);
    builder.withUrl.and.returnValue(builder);
    builder.withAutomaticReconnect.and.returnValue(builder);
    builder.build.and.returnValue(hub);
    spyOn(HubConnectionBuilder.prototype, 'withUrl').and.returnValue(builder);
    spyOn(HubConnectionBuilder.prototype, 'withAutomaticReconnect').and.returnValue(builder);
    spyOn(HubConnectionBuilder.prototype, 'build').and.returnValue(hub);

    TestBed.configureTestingModule({
      providers: [
        SignalRService,
        { provide: AuthService, useValue: { getGuestId: () => 'guest-uuid' } },
        { provide: ToastService, useValue: jasmine.createSpyObj('ToastService', ['showInfo', 'showError']) },
        { provide: LoggerService, useValue: jasmine.createSpyObj('LoggerService', ['debug', 'info', 'warn', 'error']) },
      ],
    });
    service = TestBed.inject(SignalRService);
  });

  afterEach(() => localStorage.removeItem('my_active_rooms'));

  describe('calls for the current room', () => {
    beforeEach(() => service.currentRoomSubject.next(room()));

    const cases: [string, (s: SignalRService) => unknown, unknown[]][] = [
      ['SubmitAction', s => s.submitGameAction('ROLL', { die: 1 }), ['ROOM1', 'ROLL', { die: 1 }]],
      ['SubmitAction', s => s.sendGameAction('TICK', {}), ['ROOM1', 'TICK', {}]],
      ['SubmitAction', s => s.submitGuess('apple'), ['ROOM1', 'SUBMIT_GUESS', { guess: 'apple', isPass: false }]],
      ['SubmitAction', s => s.submitGuess('', true), ['ROOM1', 'SUBMIT_GUESS', { guess: '', isPass: true }]],
      ['SubmitClue', s => s.submitClue('fruit'), ['ROOM1', 'fruit']],
      ['EndGame', s => s.endGame(), ['ROOM1']],
      ['RequestUndo', s => s.requestUndo(), ['ROOM1']],
      ['SubmitUndoVote', s => s.submitUndoVote(true), ['ROOM1', true]],
      ['UpdateUndoSettings', s => s.updateUndoSettings({ allowVoting: false, hostOnly: true }), ['ROOM1', { allowVoting: false, hostOnly: true }]],
      ['SubmitBreakingNewsSlot', s => s.submitBreakingNewsSlot(2, 'Llamas'), ['ROOM1', 2, 'Llamas']],
      ['DeepfakeStroke', s => s.submitDeepfakeStroke('M0 0', '#000'), ['ROOM1', 'M0 0', '#000']],
      ['DeepfakeVote', s => s.submitDeepfakeVote('p2'), ['ROOM1', 'p2']],
      ['DeepfakeAiGuess', s => s.submitDeepfakeAiGuess('cat'), ['ROOM1', 'cat']],
      ['UniversalTranslatorToken', s => s.submitUniversalTranslatorToken('yes'), ['ROOM1', 'yes']],
      ['UniversalTranslatorVote', s => s.submitUniversalTranslatorVote('p3'), ['ROOM1', 'p3']],
      ['UniversalTranslatorPickWord', s => s.pickUniversalTranslatorWord('moon'), ['ROOM1', 'moon']],
      ['UniversalTranslatorForcePhase', s => s.forceUniversalTranslatorPhase('VotingForJ'), ['ROOM1', 'VotingForJ']],
      ['SubmitPoppycockDefinition', s => s.submitPoppycockDefinition('a hat'), ['ROOM1', 'a hat']],
      ['SubmitPoppycockVote', s => s.submitPoppycockVote('p4'), ['ROOM1', 'p4']],
      ['SubmitPictophonePage', s => s.submitPictophonePage('page'), ['ROOM1', 'page']],
      ['SubmitPictophoneDraft', s => s.submitPictophoneDraft('draft'), ['ROOM1', 'draft']],
      ['SymbologyPlaceMarker', s => s.symbologyPlaceMarker('star', 'main', 'red'), ['ROOM1', 'star', 'main', 'red']],
      ['SymbologyRemoveMarker', s => s.symbologyRemoveMarker('m1'), ['ROOM1', 'm1']],
      ['SubmitWisecrackAnswer', s => s.submitWisecrackAnswer('q1', 'ha'), ['ROOM1', 'q1', 'ha']],
      ['SubmitWisecrackVote', s => s.submitWisecrackVote(1), ['ROOM1', 1]],
      ['NextWisecrackBattle', s => s.nextWisecrackBattle(), ['ROOM1']],
      ['SubmitSushiTrainSelection', s => s.submitSushiTrainSelection('c1'), ['ROOM1', 'c1']],
      ['ToggleSushiTrainChopsticks', s => s.toggleSushiTrainChopsticks(), ['ROOM1']],
      ['SubmitGreatMindsCard', s => s.submitGreatMindsCard(42), ['ROOM1', 42]],
      ['SubmitGreatMindsSync', s => s.submitGreatMindsSync(), ['ROOM1']],
    ];

    for (const [method, call, args] of cases) {
      it(`sends ${method} with ${JSON.stringify(args)}`, async () => {
        await call(service);
        expect(hub.invoke).toHaveBeenCalledWith(method, ...args);
      });
    }

    it('logs a failed fire-and-forget call instead of throwing', async () => {
      const failure = new Error('hub down');
      hub.invoke.and.rejectWith(failure);
      const logged = spyOn(console, 'error');

      service.submitClue('fruit');
      await new Promise(resolve => setTimeout(resolve));

      expect(logged).toHaveBeenCalledWith(failure);
    });
  });

  describe('calls with an explicit room or target', () => {
    const cases: [string, (s: SignalRService) => Promise<unknown>, unknown[]][] = [
      ['ToggleReady', s => s.toggleReady('ROOM1'), ['ROOM1', undefined]],
      ['ToggleReady', s => s.toggleReady('ROOM1', true), ['ROOM1', true]],
      ['ChangeRole', s => s.changeRole(true), [true]],
      ['SetGameType', s => s.setGameType('ROOM1', 'Farkle'), ['ROOM1', 'Farkle']],
      ['SendOffer', s => s.sendOffer('peer', 'offer-sdp'), ['peer', 'offer-sdp']],
      ['SendAnswer', s => s.sendAnswer('peer', 'answer-sdp'), ['peer', 'answer-sdp']],
      ['SendIceCandidate', s => s.sendIceCandidate('peer', 'candidate'), ['peer', 'candidate']],
      ['ForcePictophoneNext', s => s.forcePictophoneNext('ROOM1'), ['ROOM1']],
      ['RevealPictophoneNext', s => s.revealPictophoneNext('ROOM1'), ['ROOM1']],
      ['StarPictophonePage', s => s.starPictophonePage('ROOM1', 1, 2), ['ROOM1', 1, 2]],
    ];

    for (const [method, call, args] of cases) {
      it(`sends ${method} with ${JSON.stringify(args)}`, async () => {
        await call(service);
        expect(hub.invoke).toHaveBeenCalledWith(method, ...args);
      });
    }

    it('returns the lists the hub sends back', async () => {
      hub.invoke.withArgs('GetPictophoneSuggestions').and.resolveTo(['cat', 'dog']);
      hub.invoke.withArgs('GetScatterbrainLists').and.resolveTo([{ id: 1 }]);

      expect(await service.getPictophoneSuggestions()).toEqual(['cat', 'dog']);
      expect(await service.getScatterbrainLists()).toEqual([{ id: 1 }]);
    });
  });

  it('skips room calls when no room is joined', async () => {
    service.currentRoomSubject.next(null);

    await service.endGame();
    await service.requestUndo();
    await service.submitUndoVote(false);
    await service.updateUndoSettings({ allowVoting: true, hostOnly: false });

    expect(hub.invoke).not.toHaveBeenCalledWith('EndGame', jasmine.anything());
    expect(hub.invoke).not.toHaveBeenCalledWith('RequestUndo', jasmine.anything());
    expect(hub.invoke).not.toHaveBeenCalledWith('SubmitUndoVote', jasmine.anything(), jasmine.anything());
    expect(hub.invoke).not.toHaveBeenCalledWith('UpdateUndoSettings', jasmine.anything(), jasmine.anything());
  });

  describe('host status', () => {
    it('counts the host flag, the host player and the host screen', () => {
      const players = [{ connectionId: 'me', isHost: true }] as Room['players'];

      expect(service.checkIsHost(room({ players }), 'me')).toBeTrue();
      expect(service.checkIsHost(room({ hostPlayerId: 'me' }), 'me')).toBeTrue();
      expect(service.checkIsHost(room({ hostScreenId: 'me' }), 'me')).toBeTrue();
      expect(service.checkIsHost(room({ hostPlayerId: 'other' }), 'me')).toBeFalse();
    });

    it('updates isHost$ from the current room and connection', () => {
      service.connectionId$.next('me');
      service.currentRoomSubject.next(room({ hostPlayerId: 'me' }));
      service.updateIsHostStatus();
      expect(service.isHost$.value).toBeTrue();

      service.currentRoomSubject.next(room({ hostPlayerId: 'other' }));
      service.updateIsHostStatus();
      expect(service.isHost$.value).toBeFalse();
    });

    it('is not host without a room or a connection', () => {
      service.isHost$.next(true);
      service.currentRoomSubject.next(null);
      service.connectionId$.next('me');

      service.updateIsHostStatus();

      expect(service.isHost$.value).toBeFalse();
    });

    it('falls back to the hub connection id', () => {
      service.connectionId$.next(null);
      hub.connectionId = 'from-hub';

      expect(service.getConnectionId()).toBe('from-hub');
    });
  });

  describe('leaving a room', () => {
    it('tells the hub, forgets the room and clears local state', async () => {
      localStorage.setItem('my_active_rooms', JSON.stringify([
        { code: 'ROOM1', gameType: 'Farkle', lastPlayed: '2026-11-01T00:00:00Z' },
        { code: 'ROOM2', gameType: 'Yacht', lastPlayed: '2026-11-02T00:00:00Z' },
      ]));
      service.currentRoomSubject.next(room());
      service.isHost$.next(true);
      service.gameState$.next({ round: 2 });

      await service.leaveRoom('ROOM1');

      expect(hub.invoke).toHaveBeenCalledWith('LeaveRoom', 'ROOM1');
      expect(service.getActiveRooms().map(r => r.code)).toEqual(['ROOM2']);
      expect(service.activeRooms$.value.map(r => r.code)).toEqual(['ROOM2']);
      expect(service.currentRoomSubject.value).toBeNull();
      expect(service.isHost$.value).toBeFalse();
      expect(service.gameState$.value).toBeNull();
      expect(service.players$.value).toEqual([]);
    });
  });

  describe('game history', () => {
    it('maps sessions to history rows with ordinal places', async () => {
      hub.invoke.withArgs('GetGameHistory').and.resolveTo([
        { gameSessionId: 's1', rank: 1, score: 10, gameSession: { gameType: 'Farkle', endTime: '2026-11-20T10:00:00Z', roomCode: 'ROOM1', players: [{}, {}, {}, {}] } },
        { gameSessionId: 's2', rank: 2, score: 0, gameSession: { gameType: 'Yacht', endTime: '2026-11-21T10:00:00Z', roomCode: 'ROOM2' } },
        { gameSessionId: 's3', rank: 3, score: 4 },
        { gameSessionId: 's4', rank: 11, score: 1, gameSession: { players: [{}, {}] } },
        { gameSessionId: 's5', rank: 22, score: 1 },
      ]);

      const rows = await service.getGameHistory();

      expect(rows.map(r => r.result)).toEqual(['1st', '2nd', '3rd', '11th', '22nd']);
      expect(rows[0]).toEqual(jasmine.objectContaining({
        id: 's1', gameType: 'Farkle', score: 10, players: 4, roomCode: 'ROOM1',
        timestamp: new Date('2026-11-20T10:00:00Z'),
      }));
      expect(rows[1].players).toBe(0);
      expect(rows[2].gameType).toBe('Unknown');
      expect(rows[2].players).toBe(1);
      expect(rows[3].players).toBe(2);
    });

    it('connects first when the hub is not connected', async () => {
      hub.state = HubConnectionState.Disconnected;
      const start = spyOn(service, 'startConnection').and.resolveTo();
      hub.invoke.withArgs('GetGameHistory').and.resolveTo([]);

      await service.getGameHistory();

      expect(start).toHaveBeenCalled();
    });
  });
});
