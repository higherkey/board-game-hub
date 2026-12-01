import { TestBed } from '@angular/core/testing';
import { RESYNC_AFTER_MS, STALE_AFTER_MS, SignalRService, nextRetryDelay } from './signalr.service';
import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { AuthService } from './auth.service';
import { ToastService } from '../shared/services/toast.service';
import { LoggerService } from '../core/services/logger.service';
import { resetServerClock, serverClockOffset } from '../shared/server-clock';

describe('SignalRService', () => {
  let service: SignalRService;
  let mockHubConnection: any; // Using any to mock complex HubConnection type easily

  // Helper to find the callback registered for a specific event
  function getCallback(eventName: string): any {
    const calls = mockHubConnection.on.calls.all();
    const call = calls.find((c: any) => c.args[0] === eventName);
    return call ? call.args[1] : undefined;
  }

  beforeEach(() => {
    // Rooms saved by an earlier test would make the service validate them on reconnect, which starts a connection and
    // changes the status mid-test. Every test starts with none.
    localStorage.removeItem('my_active_rooms');

    // 1. Create the Mock HubConnection
    mockHubConnection = jasmine.createSpyObj('HubConnection', ['start', 'invoke', 'on', 'stop', 'off', 'onreconnected', 'onreconnecting', 'onclose']);

    // Default state
    mockHubConnection.state = HubConnectionState.Disconnected;

    // Make start return a resolved promise
    mockHubConnection.start.and.returnValue(Promise.resolve());
    mockHubConnection.invoke.and.returnValue(Promise.resolve());

    // 2. Mock the HubConnectionBuilder to return our mock connection
    // We need to spy on the prototype because "new HubConnectionBuilder()" is called in the constructor
    const builderSpy = jasmine.createSpyObj('HubConnectionBuilder', ['withUrl', 'withAutomaticReconnect', 'build']);

    // Fluent API mocks
    builderSpy.withUrl.and.returnValue(builderSpy);
    builderSpy.withAutomaticReconnect.and.returnValue(builderSpy);
    builderSpy.build.and.returnValue(mockHubConnection);

    spyOn(HubConnectionBuilder.prototype, 'withUrl').and.returnValue(builderSpy);
    spyOn(HubConnectionBuilder.prototype, 'withAutomaticReconnect').and.returnValue(builderSpy);
    spyOn(HubConnectionBuilder.prototype, 'build').and.returnValue(mockHubConnection);

    const mockAuthService = {
      getGuestId: jasmine.createSpy('getGuestId').and.returnValue('guest-uuid')
    };

    const mockToastService = {
      showInfo: jasmine.createSpy('showInfo'),
      showError: jasmine.createSpy('showError')
    };

    // Default mock behavior for invoke to return valid Promises to avoid crashes
    mockHubConnection.invoke.and.returnValue(Promise.resolve());
    mockHubConnection.invoke.withArgs('ValidateRooms', jasmine.any(Array)).and.returnValue(Promise.resolve([]));

    TestBed.configureTestingModule({
      providers: [
        SignalRService,
        { provide: AuthService, useValue: mockAuthService },
        { provide: ToastService, useValue: mockToastService },
        {
          provide: LoggerService, useValue: {
            debug: jasmine.createSpy('debug'),
            info: jasmine.createSpy('info'),
            warn: jasmine.createSpy('warn'),
            error: jasmine.createSpy('error')
          }
        }
      ]
    });
    service = TestBed.inject(SignalRService);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
    expect(mockHubConnection.on).toHaveBeenCalled(); // Should register listeners in constructor
  });

  it('transports authoritative result phases, including explicit reset patches', async () => {
    getCallback('RoomUpdated')({ code: 'TEST', players: [], state: 'Playing' });
    getCallback('RoomStatePatch')({ state: 'Finished', resultPhase: 'RoundResults' });
    expect(service.currentRoomSubject.value?.resultPhase).toBe('RoundResults');
    getCallback('RoomStatePatch')({ resultPhase: 'GameOver' });
    await service.playAgain();
    expect(mockHubConnection.invoke).toHaveBeenCalledWith('PlayAgain', 'TEST');
    expect(service.currentRoomSubject.value?.resultPhase).toBe('GameOver');
    getCallback('RoomStatePatch')({ state: 'Playing', resultPhase: null });
    expect(service.currentRoomSubject.value?.resultPhase).toBeNull();
  });

  describe('UndoVoteFinished', () => {
    const outcomes: [string | undefined, string][] = [
      ['Passed', 'Undo vote passed. Game state has been restored.'],
      ['Failed', 'Undo request was rejected.'],
      ['Vote Completed', 'Undo vote completed.'],
      [undefined, 'Undo vote completed.']
    ];

    for (const [result, message] of outcomes) {
      it(`clears the vote and shows feedback for ${result ?? 'legacy empty payload'}`, () => {
        getCallback('RoomUpdated')({ code: 'TEST', players: [], currentVote: { votes: {} } });
        const toast = TestBed.inject(ToastService);

        getCallback('UndoVoteFinished')(result);

        expect(service.currentRoomSubject.value?.currentVote).toBeNull();
        expect(toast.showInfo).toHaveBeenCalledOnceWith(message);
      });
    }

    it('handles completion before a room is available', () => {
      expect(() => getCallback('UndoVoteFinished')('Failed')).not.toThrow();
      expect(TestBed.inject(ToastService).showInfo).toHaveBeenCalledWith('Undo request was rejected.');
    });
  });

  describe('startConnection', () => {
    it('should start connection if disconnected', async () => {
      mockHubConnection.state = HubConnectionState.Disconnected;
      await service.startConnection();
      expect(mockHubConnection.start).toHaveBeenCalled();
      service.connectionStatus$.subscribe(status => {
        if (status === 'Connected') {
          expect(status).toBe('Connected');
        }
      });
    });

    it('should NOT start connection if already connected', async () => {
      mockHubConnection.state = HubConnectionState.Connected;
      await service.startConnection();
      expect(mockHubConnection.start).not.toHaveBeenCalled();
    });

    it('measures the server clock once connected (#272)', async () => {
      mockHubConnection.invoke.withArgs('GetServerTime').and.callFake(() => Promise.resolve(Date.now() + 30000));
      await service.startConnection();
      await new Promise(resolve => setTimeout(resolve));
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('GetServerTime');
      expect(Math.abs(serverClockOffset() - 30000)).toBeLessThan(500);
      resetServerClock();
    });

    it('should update status to Error if start fails', async () => {
      mockHubConnection.start.and.returnValue(Promise.reject(new Error('Network Error')));

      await expectAsync(service.startConnection()).toBeRejectedWithError('Network Error');

      expect(service.connectionStatus$.value).toBe('Error');
    });
  });

  describe('Room Interactions', () => {
    it('createRoom should invoke CreateRoom and update currentRoomSubject', async () => {
      mockHubConnection.invoke.withArgs('CreateRoom', 'Host', true, 'Scatterbrain', 'guest-uuid', false).and.returnValue(Promise.resolve({
        code: 'ABCD',
        players: [],
        gameType: 'Scatterbrain',
        settings: { timerDurationSeconds: 60, letterMode: 0 }
      }));
      // Also mock ValidateRooms which might be called?
      mockHubConnection.invoke.withArgs('ValidateRooms', jasmine.any(Array)).and.returnValue(Promise.resolve([]));

      const code = await service.createRoom('Host', true, 'Scatterbrain');

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('CreateRoom', 'Host', true, 'Scatterbrain', 'guest-uuid', false);
      expect(code).toBe('ABCD');
      expect(service.currentRoomSubject.value?.code).toBe('ABCD');
      expect(service.currentRoomSubject.value?.gameType).toBe('Scatterbrain');
    });

    it('joinRoom should invoke JoinRoom and update currentRoomSubject on success', async () => {
      mockHubConnection.invoke.withArgs('JoinRoom', 'ABCD', 'Player', 'guest-uuid', false, null).and.returnValue(Promise.resolve({
        code: 'ABCD',
        players: [],
        gameType: 'Scatterbrain',
        settings: { timerDurationSeconds: 60, letterMode: 0 }
      }));

      const result = await service.joinRoom('ABCD', 'Player');

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('JoinRoom', 'ABCD', 'Player', 'guest-uuid', false, null);
      expect(result).toBeTrue();
      expect(service.currentRoomSubject.value?.code).toBe('ABCD');
      expect(service.isScreenMode).toBeFalse();
    });

    it('joinRoom should record isScreen and expose it via isScreenMode getter', async () => {
      mockHubConnection.invoke.withArgs('JoinRoom', 'SCREEN_ROOM', 'ScreenHost', 'guest-uuid', true, null).and.returnValue(Promise.resolve({
        code: 'SCREEN_ROOM',
        players: [],
        gameType: 'CloverMinded',
        settings: {}
      }));

      const result = await service.joinRoom('SCREEN_ROOM', 'ScreenHost', true);

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('JoinRoom', 'SCREEN_ROOM', 'ScreenHost', 'guest-uuid', true, null);
      expect(result).toBeTrue();
      expect(service.isScreenMode).toBeTrue();
    });

    it('joinRoom should NOT update currentRoomSubject on failure', async () => {
      mockHubConnection.invoke.withArgs('JoinRoom', 'ABCD', 'Player', 'guest-uuid', false, null).and.returnValue(Promise.resolve(null));

      const result = await service.joinRoom('ABCD', 'Player');

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('JoinRoom', 'ABCD', 'Player', 'guest-uuid', false, null);
      expect(result).toBeFalse();
      expect(service.currentRoomSubject.value).toBeNull();
    });

    describe('validateRoomCode', () => {
      it('should return false if room code is empty or not 4 characters', async () => {
        expect(await service.validateRoomCode('')).toBeFalse();
        expect(await service.validateRoomCode('ABC')).toBeFalse();
        expect(await service.validateRoomCode('ABCDE')).toBeFalse();
        expect(mockHubConnection.invoke).not.toHaveBeenCalledWith('ValidateRooms', jasmine.any(Array));
      });

      it('should start connection if disconnected and return true when room is valid', async () => {
        mockHubConnection.state = HubConnectionState.Disconnected;
        mockHubConnection.invoke.withArgs('ValidateRooms', ['TEST']).and.returnValue(Promise.resolve(['TEST']));

        const isValid = await service.validateRoomCode('test');

        expect(mockHubConnection.start).toHaveBeenCalled();
        expect(mockHubConnection.invoke).toHaveBeenCalledWith('ValidateRooms', ['TEST']);
        expect(isValid).toBeTrue();
      });

      it('should return false when room is not in returned list', async () => {
        mockHubConnection.state = HubConnectionState.Connected;
        mockHubConnection.invoke.withArgs('ValidateRooms', ['ABCD']).and.returnValue(Promise.resolve([]));

        const isValid = await service.validateRoomCode('abcd');

        expect(isValid).toBeFalse();
      });

      it('should catch error and return false when invoke fails', async () => {
        mockHubConnection.state = HubConnectionState.Connected;
        mockHubConnection.invoke.withArgs('ValidateRooms', ['FAIL']).and.returnValue(Promise.reject(new Error('SignalR error')));

        const isValid = await service.validateRoomCode('fail');

        expect(isValid).toBeFalse();
      });
    });
  });

  describe('Lobby Actions', () => {
    it('joinLobby should invoke JoinLobby', async () => {
      mockHubConnection.state = HubConnectionState.Connected;
      mockHubConnection.invoke.withArgs('GetPublicRooms').and.returnValue(Promise.resolve([]));
      await service.joinLobby();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('JoinLobby');
    });

    it('leaveLobby should invoke LeaveLobby', async () => {
      mockHubConnection.state = HubConnectionState.Connected;
      await service.leaveLobby();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('LeaveLobby');
    });

    it('getPublicRooms should invoke GetPublicRooms and return array', async () => {
      const mockRooms = [{ code: 'PUB1' }, { code: 'PUB2' }] as any;
      mockHubConnection.invoke.withArgs('GetPublicRooms').and.returnValue(Promise.resolve(mockRooms));

      const rooms = await service.getPublicRooms();

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('GetPublicRooms');
      expect(rooms).toEqual(mockRooms);
    });
  });

  describe('Game Actions', () => {
    // Setup a room first for these tests
    beforeEach(() => {
      service.currentRoomSubject.next({
        code: 'TEST',
        players: [],
        state: 'Lobby',
        settings: { timerDurationSeconds: 60, letterMode: 0 },
        gameType: 'Scatterbrain',
        gameState: null,
        roundNumber: 0,
        isPaused: false,
        roundScores: {},
        nextGameVotes: {},
        undoSettings: { allowVoting: true, hostOnly: false },
        currentVote: undefined,
        gameData: null
      });
    });

    it('startGame should invoke StartGame', async () => {
      const settings = { timerDurationSeconds: 30, letterMode: 1 };
      await service.startGame(settings);
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('StartGame', 'TEST', settings);
    });

    it('startGame should NOT invoke if no room code', async () => {
      service.currentRoomSubject.next(null);
      await service.startGame(null);
      expect(mockHubConnection.invoke).not.toHaveBeenCalledWith('StartGame', jasmine.any(String), jasmine.any(Object));
    });

    it('pauseGame should invoke PauseGame', async () => {
      await service.pauseGame();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('PauseGame', 'TEST');
    });

    it('resumeGame should invoke ResumeGame', async () => {
      await service.resumeGame();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('ResumeGame', 'TEST');
    });

    it('submitAnswers should invoke SubmitAnswers', async () => {
      const answers = ['apple', 'banana'];
      service.submitAnswers(answers);
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('SubmitAnswers', 'TEST', answers);
    });

    it('endRound should invoke EndRound', async () => {
      await service.endRound();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('EndRound', 'TEST');
    });

    it('nextRound should invoke NextRound', async () => {
      await service.nextRound();
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('NextRound', 'TEST');
    });

    it('voteNextGame should invoke VoteNextGame', async () => {
      await service.voteNextGame('Babble');
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('VoteNextGame', 'TEST', 'Babble');
    });

    it('updateSettings should invoke UpdateSettings', async () => {
      const newSettings = { timerDurationSeconds: 120, letterMode: 0 };
      await service.updateSettings(newSettings);
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('UpdateSettings', 'TEST', newSettings);
    });
  });

  describe('Connection Events', () => {
    it('should set status to Reconnecting on onreconnecting event', () => {
      const callback = getCallback('onreconnecting'); // Wait, getCallback parses 'on' calls. 'onreconnecting' is a direct method on HubConnection.
      // In the mockup, we mocked onreconnecting as a spy. Let's trigger it if we captured it.
      // Actually, in SignalRService constructor: `this.hubConnection.onreconnecting(error => { ... })`
      expect(mockHubConnection.onreconnecting).toHaveBeenCalled();
      const reconnectCallback = mockHubConnection.onreconnecting.calls.argsFor(0)[0];
      
      reconnectCallback(new Error('Dropped!'));
      expect(service.connectionStatus$.value).toBe('Reconnecting');
    });

    it('should set status to Connected on onreconnected event', () => {
      expect(mockHubConnection.onreconnected).toHaveBeenCalled();
      const reconnectedCallback = mockHubConnection.onreconnected.calls.argsFor(0)[0];
      
      reconnectedCallback('new-connection-id');
      expect(service.connectionStatus$.value).toBe('Connected');
    });

    it('restores the room creator’s seat before reporting Connected', async () => {
      const room = { code: 'FARK', players: [], gameType: 'Farkle' };
      mockHubConnection.state = HubConnectionState.Connected;
      mockHubConnection.invoke.withArgs('CreateRoom', 'Host', false, 'Farkle', 'guest-uuid', true).and.resolveTo(room);
      await service.createRoom('Host', false, 'Farkle', true);

      let finishJoin!: (value: unknown) => void;
      mockHubConnection.invoke.withArgs('JoinRoom', 'FARK', 'Host', 'guest-uuid', true, localStorage.getItem('bgh_session_id'))
        .and.returnValue(new Promise(resolve => { finishJoin = resolve; }));
      service.connectionStatus$.next('Reconnecting');
      const callback = mockHubConnection.onreconnected.calls.argsFor(0)[0];
      const reconnected = callback('new-id');
      expect(service.connectionStatus$.value).toBe('Reconnecting');

      finishJoin({ ...room, gameData: { rollId: 3 } });
      await reconnected;
      expect(service.connectionStatus$.value).toBe('Connected');
      expect(service.currentRoomSubject.value?.gameData.rollId).toBe(3);
    });

    it('should set status to Disconnected on onclose event', () => {
      expect(mockHubConnection.onclose).toHaveBeenCalled();
      const closeCallback = mockHubConnection.onclose.calls.argsFor(0)[0];
      
      closeCallback(new Error('Closed!'));
      expect(service.connectionStatus$.value).toBe('Disconnected');
    });
  });

  describe('Event Listeners', () => {


    it('should update players$ when PlayerJoined event is received', () => {
      const callback = getCallback('PlayerJoined');
      expect(callback).toBeDefined();

      const players = [{ connectionId: '1', name: 'P1', score: 0, isHost: true, isReady: true, isScreen: false }];
      callback(players);
      expect(service.players$.value).toEqual(players);
    });

    it('should update currentRoom when GameStarted event is received', () => {
      const callback = getCallback('GameStarted');
      const room = { code: 'ABC', state: 1 } as any;

      callback(room);
      expect(service.currentRoomSubject.value).toEqual(room);
    });

    it('should update room on GameTypeChanged', () => {
      // Initialize room
      service.currentRoomSubject.next({ code: 'ABC', gameType: 'Old' } as any);

      const callback = getCallback('GameTypeChanged');
      callback('NewGame');

      expect(service.currentRoomSubject.value?.gameType).toBe('NewGame');
    });

    it('should update room on RoomUpdated', () => {
      const callback = getCallback('RoomUpdated');
      const room = { code: 'UPD', roundNumber: 5 } as any;

      callback(room);
      expect(service.currentRoomSubject.value).toEqual(room);
    });

    it('should update settings on SettingsUpdated', () => {
      service.currentRoomSubject.next({ code: 'ABC', settings: { timerDurationSeconds: 10 } } as any);

      const callback = getCallback('SettingsUpdated');
      const newSettings = { timerDurationSeconds: 999, letterMode: 2 };

      callback(newSettings);

      expect(service.currentRoomSubject.value?.settings.timerDurationSeconds).toBe(999);
    });

    it('should patch currentRoom on RoomStatePatch', () => {
      // Setup initial state
      const initialRoom: any = {
        code: 'PATCH',
        players: [{ name: 'A' }],
        settings: { timerDurationSeconds: 10 },
        gameData: { score: 0 }
      };
      service.currentRoomSubject.next(initialRoom);

      const callback = getCallback('RoomStatePatch');

      // Patch: Update settings time and add a player, change gameData score
      const patch = {
        settings: { timerDurationSeconds: 20 },
        gameData: { score: 100 },
        // Deep nested array replacement (arrays are replaced in our logic)
        // actually players is NOT replaced deep, it's just a prop
        players: [{ name: 'A' }, { name: 'B' }]
      };

      callback(patch);

      const updated = service.currentRoomSubject.value;
      expect(updated).not.toBeNull();
      // Verified merged properties
      expect(updated?.settings.timerDurationSeconds).toBe(20);
      expect(updated?.gameData.score).toBe(100);
      expect(updated?.players.length).toBe(2);
      expect(updated?.code).toBe('PATCH'); // Should verify original props remain
    });

    it('should catch error and not throw in validateActiveRooms when connection fails', async () => {
      spyOn(service, 'getActiveRooms').and.returnValue([{ code: 'ROOM1', gameType: 'Babble', lastPlayed: new Date().toISOString() }]);
      mockHubConnection.state = HubConnectionState.Disconnected;
      mockHubConnection.start.and.returnValue(Promise.reject(new Error('Connection error')));

      await expectAsync(service.validateActiveRooms()).toBeResolved();
    });

    it('should invoke CloverDragMove via cloverDragMove when in room', async () => {
      service.currentRoomSubject.next({ code: 'CLOV1' } as any);
      await service.cloverDragMove('card-1', 100, 200);

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('CloverDragMove', 'CLOV1', 'card-1', 100, 200);
    });

    it('should invoke joinLobby and getPublicRooms in joinLobby', async () => {
      spyOn(service, 'getPublicRooms').and.returnValue(Promise.resolve([]));
      mockHubConnection.state = HubConnectionState.Connected;

      await service.joinLobby();

      expect(mockHubConnection.invoke).toHaveBeenCalledWith('JoinLobby');
      expect(service.getPublicRooms).toHaveBeenCalled();
    });

    it('should invoke SetHostPlayer and RemoveHostPlayer', async () => {
      await service.setHostPlayer('ROOM1', 'target-user');
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('SetHostPlayer', 'ROOM1', 'target-user');

      await service.removeHostPlayer('ROOM1', 'target-user');
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('RemoveHostPlayer', 'ROOM1', 'target-user');
    });

    it('should invoke RenamePlayer', async () => {
      mockHubConnection.state = HubConnectionState.Connected;
      await service.renamePlayer('NewPlayerName');
      expect(mockHubConnection.invoke).toHaveBeenCalledWith('RenamePlayer', 'NewPlayerName');
    });
  });

  describe('staying connected', () => {
    afterEach(() => localStorage.removeItem('my_active_rooms'));

    const room = { code: 'ROOM', players: [], gameType: 'OneAndOnly' };

    async function joinRoom() {
      mockHubConnection.state = HubConnectionState.Connected;
      mockHubConnection.invoke.withArgs('JoinRoom', 'ROOM', 'Ann', 'guest-uuid', false, jasmine.anything()).and.resolveTo(room);
      mockHubConnection.invoke.withArgs('JoinRoom', 'ROOM', 'Ann', 'guest-uuid', false, null).and.resolveTo(room);
      await service.joinRoom('ROOM', 'Ann');
      mockHubConnection.invoke.calls.reset();
      mockHubConnection.start.calls.reset();
    }

    const joinCalls = () => mockHubConnection.invoke.calls.all().filter((c: any) => c.args[0] === 'JoinRoom').length;

    function awayFor(ms: number) {
      const now = Date.now();
      (service as any).hiddenAt = now - ms;
    }

    it('keeps retrying forever, backing off to 15 seconds', () => {
      expect([0, 1, 2, 3, 4].map(n => nextRetryDelay({ previousRetryCount: n }))).toEqual([0, 1000, 2000, 5000, 10000]);
      expect(nextRetryDelay({ previousRetryCount: 5 })).toBe(15000);
      expect(nextRetryDelay({ previousRetryCount: 500 })).toBe(15000);
    });

    it('restarts and takes the seat back when the connection closes in a room', async () => {
      await joinRoom();
      mockHubConnection.state = HubConnectionState.Disconnected;
      mockHubConnection.start.and.callFake(async () => { mockHubConnection.state = HubConnectionState.Connected; });

      const onclose = mockHubConnection.onclose.calls.argsFor(0)[0];
      onclose(new Error('Server timeout'));
      await (service as any).recovering;

      expect(mockHubConnection.start).toHaveBeenCalledTimes(1);
      expect(joinCalls()).toBe(1);
      expect(service.connectionStatus$.value).toBe('Connected');
    });

    it('replaces a connection that may have gone stale while the page was hidden', async () => {
      await joinRoom();
      mockHubConnection.stop.and.callFake(async () => { mockHubConnection.state = HubConnectionState.Disconnected; });
      mockHubConnection.start.and.callFake(async () => { mockHubConnection.state = HubConnectionState.Connected; });

      awayFor(STALE_AFTER_MS + 1000);
      await service.resumeConnection();

      expect(mockHubConnection.stop).toHaveBeenCalled();
      expect(mockHubConnection.start).toHaveBeenCalledTimes(1);
      expect(joinCalls()).toBe(1);
    });

    it('only re-syncs the room after a short absence', async () => {
      await joinRoom();
      awayFor(RESYNC_AFTER_MS + 1000);
      await service.resumeConnection();

      expect(mockHubConnection.stop).not.toHaveBeenCalled();
      expect(joinCalls()).toBe(1);
    });

    it('does nothing for a quick glance away', async () => {
      await joinRoom();
      awayFor(1000);
      await service.resumeConnection();
      expect(mockHubConnection.stop).not.toHaveBeenCalled();
      expect(joinCalls()).toBe(0);
    });

    it('reconnects a dropped connection when the page comes back', async () => {
      await joinRoom();
      mockHubConnection.state = HubConnectionState.Disconnected;
      mockHubConnection.start.and.callFake(async () => { mockHubConnection.state = HubConnectionState.Connected; });

      await service.resumeConnection();
      expect(mockHubConnection.start).toHaveBeenCalledTimes(1);
      expect(joinCalls()).toBe(1);
    });

    it('stays idle outside a room', async () => {
      mockHubConnection.state = HubConnectionState.Disconnected;
      await service.resumeConnection(true);
      expect(mockHubConnection.start).not.toHaveBeenCalled();
    });

    it('stops listening to the page once destroyed', async () => {
      await joinRoom();
      mockHubConnection.state = HubConnectionState.Disconnected;
      service.ngOnDestroy();
      globalThis.dispatchEvent(new Event('focus'));
      await Promise.resolve();
      expect(mockHubConnection.start).not.toHaveBeenCalled();
    });
  });
});
