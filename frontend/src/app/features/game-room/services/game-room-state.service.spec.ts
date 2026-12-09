import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { Router } from '@angular/router';
import { ActivatedRoute } from '@angular/router';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { map, filter, take } from 'rxjs/operators';
import { GameRoomStateService } from './game-room-state.service';
import { AuthService } from '../../../services/auth.service';
import { GameDataService } from '../../../services/game-data.service';
import { SignalRService, Room, Player } from '../../../services/signalr.service';
import { ToastService } from '../../../shared/services/toast.service';
import { SoundService } from '../../../core/services/sound.service';
import { LoggerService } from '../../../core/services/logger.service';

describe('GameRoomStateService', () => {
  let service: GameRoomStateService;
  let signalRMock: any;
  let authMock: any;
  let routerMock: any;
  let toastMock: any;
  let loggerMock: any;

  const mockRoom: Room = {
    code: 'ABCD',
    players: [{ connectionId: 'my-id', name: 'Tester', isHost: true, isReady: false, isScreen: false, score: 0 }],
    state: 'Lobby',
    gameType: 'Scatterbrain',
    settings: { timerDurationSeconds: 60, letterMode: 0, boardSize: 4 },
    gameState: {},
    gameData: {},
    roundNumber: 1,
    isPaused: false,
    nextGameVotes: {},
    roundScores: {},
    undoSettings: { allowVoting: true, hostOnly: false },
    currentVote: null
  };

  beforeEach(() => {
    signalRMock = {
      players$: new BehaviorSubject<Player[]>(mockRoom.players),
      connectionStatus$: new BehaviorSubject<string>('Connected'),
      currentRoomSubject: new BehaviorSubject<Room | null>(null),
      currentRoom$: new BehaviorSubject<Room | null>(null),
      me$: of(mockRoom.players[0]),
      connectionId$: new BehaviorSubject<string | null>('my-id'),
      isHost$: new BehaviorSubject<boolean>(true),
      getConnectionId: jasmine.createSpy('getConnectionId').and.returnValue('my-id'),
      checkIsHost: jasmine.createSpy('checkIsHost').and.returnValue(true),
      startConnection: jasmine.createSpy('startConnection'),
      clearState: jasmine.createSpy('clearState'),
      getActiveRooms: jasmine.createSpy('getActiveRooms').and.returnValue([{ code: 'ABCD', gameType: 'Babble', lastPlayed: '' }]),
      joinRoom: jasmine.createSpy('joinRoom').and.returnValue(Promise.resolve(true)),
      createRoom: jasmine.createSpy('createRoom').and.returnValue(Promise.resolve('NEW1')),
      updateIsHostStatus: jasmine.createSpy('updateIsHostStatus'),
      toggleReady: jasmine.createSpy('toggleReady').and.returnValue(Promise.resolve()),
      setGameType: jasmine.createSpy('setGameType'),
      startGame: jasmine.createSpy('startGame'),
      playAgain: jasmine.createSpy('playAgain').and.resolveTo(),
      updateSettings: jasmine.createSpy('updateSettings').and.returnValue(Promise.resolve()),
      nextRound: jasmine.createSpy('nextRound').and.returnValue(Promise.resolve()),
      endGame: jasmine.createSpy('endGame').and.returnValue(Promise.resolve()),
      requestUndo: jasmine.createSpy('requestUndo').and.returnValue(Promise.resolve()),
      leaveRoom: jasmine.createSpy('leaveRoom').and.returnValue(Promise.resolve()),
      changeRole: jasmine.createSpy('changeRole').and.returnValue(Promise.resolve()),
      setHostPlayer: jasmine.createSpy('setHostPlayer').and.returnValue(Promise.resolve()),
      removeHostPlayer: jasmine.createSpy('removeHostPlayer').and.returnValue(Promise.resolve()),
      removeActiveRoom: jasmine.createSpy('removeActiveRoom')
    };

    authMock = {
      session$: of({}),
      getGuestName: jasmine.createSpy('getGuestName').and.returnValue('Tester'),
      setGuestName: jasmine.createSpy('setGuestName'),
      currentUserValue: { displayName: 'Tester' }
    };

    routerMock = {
      navigate: jasmine.createSpy('navigate').and.returnValue(Promise.resolve(true))
    };

    toastMock = {
      showError: jasmine.createSpy('showError'),
      showInfo: jasmine.createSpy('showInfo')
    };

    loggerMock = {
      info: jasmine.createSpy('info'),
      error: jasmine.createSpy('error'),
      warn: jasmine.createSpy('warn'),
      debug: jasmine.createSpy('debug')
    };

    TestBed.configureTestingModule({
      providers: [
        GameRoomStateService,
        { provide: SoundService, useValue: { playVictory: jasmine.createSpy('playVictory') } },
        { provide: SignalRService, useValue: signalRMock },
        { provide: AuthService, useValue: authMock },
        { provide: Router, useValue: routerMock },
        { provide: ActivatedRoute, useValue: { snapshot: { params: {} } } },
        { provide: ToastService, useValue: toastMock },
        { provide: LoggerService, useValue: loggerMock },
        { provide: GameDataService, useValue: { getGameDefinitions: () => of([]) } }
      ]
    });

    service = TestBed.inject(GameRoomStateService);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  describe('Observables', () => {
    it('should derive gameStarted$ correctly', (done) => {
      service.gameStarted$.subscribe(started => {
        expect(started).toBeFalse(); // Lobby state
        done();
      });
    });

    it('should update gameStarted$ when room state changes', (done) => {
      let emissionCount = 0;
      service.gameStarted$.subscribe(started => {
        emissionCount++;
        if (emissionCount === 2) {
          expect(started).toBeTrue();
          done();
        }
      });

      signalRMock.currentRoom$.next({ ...mockRoom, state: 'Playing' });
    });
  });

  describe('Room Lifecycle', () => {
    it('should initialize connection on initializeRoom', () => {
      service.initializeRoom('ABCD', false);
      expect(signalRMock.startConnection).toHaveBeenCalled();
    });

    it('does not auto-join when the initial connection fails', async () => {
      signalRMock.startConnection.and.rejectWith('offline');
      await service.initializeRoom('ABCD', false);
      expect(signalRMock.joinRoom).not.toHaveBeenCalled();
      expect(loggerMock.error).toHaveBeenCalledWith('Failed to connect to room', 'offline');
      expect(toastMock.showError).toHaveBeenCalledWith('Failed to connect. Please try again.');
    });

    it('clears stale room state before connection startup finishes for room creation', async () => {
      let finishConnection!: () => void;
      signalRMock.startConnection.and.returnValue(new Promise<void>(resolve => finishConnection = resolve));
      const initialization = service.initializeRoom('CREATE', true);
      expect(signalRMock.clearState).toHaveBeenCalled();
      expect(signalRMock.joinRoom).not.toHaveBeenCalled();
      finishConnection();
      await initialization;
    });

    for (const rejectedJoin of [false, true]) {
      it(`handles an auto-join ${rejectedJoin ? 'rejection' : 'missing room'} when navigation also rejects`, fakeAsync(() => {
        if (rejectedJoin) signalRMock.joinRoom.and.rejectWith('offline');
        else signalRMock.joinRoom.and.resolveTo(false);
        routerMock.navigate.and.rejectWith('route failure');
        void service.initializeRoom('ABCD', false);
        tick();
        expect(toastMock.showError).toHaveBeenCalled();
        expect(loggerMock.error).toHaveBeenCalledWith('Failed to navigate to the shelf', 'route failure');
        expect(signalRMock.removeActiveRoom).toHaveBeenCalledTimes(rejectedJoin ? 0 : 1);
        expect(service.needsName).toBeTrue();
      }));
    }

    it('auto-joins and clears needsName when guest has a stored name', fakeAsync(() => {
      signalRMock.joinRoom.and.returnValue(Promise.resolve(true));
      void service.initializeRoom('ABCD', false);
      tick();
      expect(signalRMock.joinRoom).toHaveBeenCalledWith('ABCD', 'Tester', jasmine.any(Boolean));
      expect(service.needsName).toBeFalse();
    }));

    it('shows Rejoining instead of the lobby until a reload has its seat back', fakeAsync(() => {
      let finishJoin!: (joined: boolean) => void;
      signalRMock.joinRoom.and.returnValue(new Promise<boolean>(resolve => finishJoin = resolve));
      void service.initializeRoom('ABCD', false);
      expect(service.rejoining).toBeTrue();
      tick();
      expect(service.rejoining).toBeTrue();
      expect(service.needsName).toBeFalse();

      finishJoin(true);
      tick();
      expect(service.rejoining).toBeFalse();
    }));

    it('stops showing Rejoining when the connection fails', async () => {
      signalRMock.startConnection.and.rejectWith('offline');
      await service.initializeRoom('ABCD', false);
      expect(service.rejoining).toBeFalse();
    });

    it('asks for name and role on a new room even with a stored name', async () => {
      signalRMock.getActiveRooms.and.returnValue([{ code: 'OLD1', gameType: 'Babble', lastPlayed: '' }]);
      await service.initializeRoom('ABCD', false);
      expect(signalRMock.joinRoom).not.toHaveBeenCalled();
      expect(service.needsName).toBeTrue();
    });

    it('sets needsName to true when no stored name exists', async () => {
      authMock.getGuestName.and.returnValue(null);
      authMock.currentUserValue = null;
      await service.initializeRoom('ABCD', false);
      expect(signalRMock.joinRoom).not.toHaveBeenCalled();
      expect(service.needsName).toBeTrue();
    });

    it('should create room and navigate on submitEntry (isCreating=true)', async () => {
      const entry = { name: 'NewRoom', joinType: 'player' as const, isPublic: true };
      const success = await service.submitEntry('ABCD', true, entry, 'Scatterbrain');
      
      expect(success).toBeTrue();
      expect(signalRMock.createRoom).toHaveBeenCalledWith('NewRoom', true, 'Scatterbrain', false);
      expect(routerMock.navigate).toHaveBeenCalledWith(['/game', 'NEW1']);
    });

    it('should join room on submitEntry (isCreating=false)', async () => {
      const entry = { name: 'PlayerName', joinType: 'player' as const, isPublic: false };
      const success = await service.submitEntry('ABCD', false, entry, 'Scatterbrain');

      expect(success).toBeTrue();
      expect(signalRMock.joinRoom).toHaveBeenCalledWith('ABCD', 'PlayerName', false);
    });

    it('should toast and navigate to /play when joinRoom returns false on submitEntry (isCreating=false)', async () => {
      signalRMock.joinRoom.and.returnValue(Promise.resolve(false));
      const entry = { name: 'PlayerName', joinType: 'player' as const, isPublic: false };
      const success = await service.submitEntry('ABCD', false, entry, 'Scatterbrain');

      expect(success).toBeFalse();
      expect(toastMock.showError).toHaveBeenCalledWith('Room "ABCD" not found or no longer active.');
      expect(routerMock.navigate).toHaveBeenCalledWith(['/play']);
    });

    it('should handle errors in submitEntry', async () => {
      signalRMock.createRoom.and.returnValue(Promise.reject('error'));
      const entry = { name: 'NewRoom', joinType: 'player' as const, isPublic: true };
      
      const success = await service.submitEntry('ABCD', true, entry, 'Scatterbrain');
      
      expect(success).toBeFalse();
      expect(toastMock.showError).toHaveBeenCalled();
    });
  });

  describe('Facade Methods', () => {
    it('should call signalRService.toggleReady', async () => {
      await service.toggleReady('ABCD', true);
      expect(signalRMock.toggleReady).toHaveBeenCalledWith('ABCD', true);
    });

    it('should handle toggleReady errors gracefully', async () => {
      signalRMock.toggleReady.and.returnValue(Promise.reject('fail'));
      await service.toggleReady('ABCD', true);
      expect(toastMock.showError).toHaveBeenCalled();
    });

    it('should navigate on leaveRoom', async () => {
      await service.leaveRoom('ABCD');
      expect(signalRMock.leaveRoom).toHaveBeenCalledWith('ABCD');
      expect(routerMock.navigate).toHaveBeenCalledWith(['/shelf']);
    });

    it('reports failed navigation after leaving without an unhandled rejection', fakeAsync(() => {
      routerMock.navigate.and.rejectWith('route failure');
      void service.leaveRoom('ABCD');
      tick();
      expect(loggerMock.error).toHaveBeenCalledWith('Failed to navigate to the shelf', 'route failure');
    }));

    it('should call changeRole', async () => {
      await service.changeRole(true);
      expect(signalRMock.changeRole).toHaveBeenCalledWith(true);
    });
  });

  describe('result lifecycle', () => {
    for (const resultPhase of ['RoundResults', 'GameOver'] as const) {
      it('keeps the active game mounted for Finished ' + resultPhase, () => {
        signalRMock.currentRoom$.next({ ...mockRoom, state: 'Finished', resultPhase });
        service.gameStarted$.pipe(take(1)).subscribe(started => expect(started).toBeTrue());
        service.isIntermission$.pipe(take(1)).subscribe(intermission => expect(intermission).toBeTrue());
        service.gameComponent$.pipe(take(1)).subscribe(component => expect(component).toBeTruthy());
      });
    }

    it('updates replay settings then requests a fresh game', async () => {
      await service.playAgain(mockRoom.settings);
      expect(signalRMock.updateSettings).toHaveBeenCalledWith(mockRoom.settings);
      expect(signalRMock.playAgain).toHaveBeenCalled();
      expect(signalRMock.nextRound).not.toHaveBeenCalled();
    });

    it('reports replay failures without attempting to start a new round', async () => {
      signalRMock.playAgain.and.rejectWith('offline');
      await service.playAgain(mockRoom.settings);
      expect(toastMock.showError).toHaveBeenCalledWith('Failed to play again.');
      expect(signalRMock.nextRound).not.toHaveBeenCalled();
    });

    it('plays final victory on a Hand when no Table is present, once per fresh game', () => {
      for (let game = 0; game < 2; game++) {
        signalRMock.currentRoom$.next({ ...mockRoom, state: 'Playing', resultPhase: null });
        signalRMock.currentRoom$.next({ ...mockRoom, state: 'Finished', resultPhase: 'GameOver' });
      }
      expect(TestBed.inject(SoundService).playVictory).toHaveBeenCalledTimes(2);
    });

    for (const isScreen of [false, true]) {
      it('prioritizes the Table for final-only victory audio with isScreen=' + isScreen, () => {
        signalRMock.checkIsHost.and.returnValue(!isScreen);
        const room: Room = { ...mockRoom, players: [
          { ...mockRoom.players[0], isScreen, isHost: !isScreen },
          { ...mockRoom.players[0], connectionId: 'other', isScreen: !isScreen }
        ] };
        const sound = TestBed.inject(SoundService).playVictory;
        signalRMock.currentRoom$.next({ ...room, state: 'Playing', resultPhase: null });
        signalRMock.currentRoom$.next({ ...room, state: 'Finished', resultPhase: 'RoundResults' });
        expect(sound).not.toHaveBeenCalled();
        service.gameInputs$.pipe(take(1)).subscribe(inputs => {
          expect(inputs['isHost']).toBe(!isScreen);
          expect(inputs['isTable']).toBe(isScreen);
          expect(inputs['isHand']).toBe(!isScreen);
        });
        signalRMock.currentRoom$.next({ ...room, state: 'Finished', resultPhase: 'GameOver' });
        signalRMock.currentRoom$.next({ ...room, state: 'Finished', resultPhase: 'GameOver' });
        expect(sound).toHaveBeenCalledTimes(isScreen ? 1 : 0);
      });
    }

    for (const resultPhase of [undefined, null]) {
      it('keeps legacy finished audio when phase is ' + resultPhase, () => {
        signalRMock.currentRoom$.next({ ...mockRoom, state: 'Playing', resultPhase });
        signalRMock.currentRoom$.next({ ...mockRoom, state: 'Finished', resultPhase });
        expect(TestBed.inject(SoundService).playVictory).toHaveBeenCalledTimes(1);
      });
    }
  });

  describe('tablet Table layout', () => {
    afterEach(() => localStorage.removeItem('bgh_table_layout'));

    it('is a tablet Table only when this device is a Table in tablet layout', () => {
      service.isScreen = true;
      service.setTableLayout('tablet');
      expect(service.isTabletTable).toBeTrue();

      service.setTableLayout('screen');
      expect(service.isTabletTable).toBeFalse();

      service.setTableLayout('tablet');
      service.isScreen = false;
      expect(service.isTabletTable).toBeFalse();
    });

    it('remembers the layout chosen when joining as a Table', async () => {
      const entry = { name: 'Sam', joinType: 'table' as const, isPublic: true, tableLayout: 'tablet' as const };
      await service.submitEntry('ABCD', false, entry, 'Scatterbrain');
      expect(service.tableLayout).toBe('tablet');
      expect(localStorage.getItem('bgh_table_layout')).toBe('tablet');
    });

    it('keeps the stored layout when joining as a Player', async () => {
      service.setTableLayout('screen');
      const entry = { name: 'Sam', joinType: 'player' as const, isPublic: true, tableLayout: 'tablet' as const };
      await service.submitEntry('ABCD', false, entry, 'Scatterbrain');
      expect(service.tableLayout).toBe('screen');
    });
  });

  describe('State Syncing', () => {
    it('should select tableComponent when isScreen is true', (done) => {
      const roomWithHandGame: Room = {
        ...mockRoom,
        gameType: 'CloverMinded',
        players: [{ connectionId: 'my-id', name: 'Tester', isHost: true, isReady: false, isScreen: true, score: 0 }]
      };

      service.gameComponent$.pipe(
        filter((c: any) => !!c),
        take(1)
      ).subscribe(comp => {
        expect(comp).toBeTruthy();
        expect(comp.name).toContain('Table');
        done();
      });
      signalRMock.currentRoom$.next(roomWithHandGame);
    });

    it('should select handComponent when isScreen is false and handComponent is defined', (done) => {
      const roomWithHandGame: Room = {
        ...mockRoom,
        gameType: 'CloverMinded',
        players: [{ connectionId: 'my-id', name: 'Tester', isHost: true, isReady: false, isScreen: false, score: 0 }]
      };

      service.gameComponent$.pipe(
        filter((c: any) => !!c),
        take(1)
      ).subscribe(comp => {
        expect(comp).toBeTruthy();
        expect(comp.name).toContain('Hand');
        done();
      });
      signalRMock.currentRoom$.next(roomWithHandGame);
    });

    it('should select BabbleHandComponent for Babble when isScreen is false', (done) => {
      const roomWithBabbleHand: Room = {
        ...mockRoom,
        gameType: 'Babble',
        players: [{ connectionId: 'my-id', name: 'Tester', isHost: true, isReady: false, isScreen: false, score: 0 }]
      };

      service.gameComponent$.pipe(
        filter((c: any) => !!c),
        take(1)
      ).subscribe(comp => {
        expect(comp).toBeTruthy();
        expect(comp.name).toContain('BabbleHand');
        done();
      });
      signalRMock.currentRoom$.next(roomWithBabbleHand);
    });

    it('should fallback to tableComponent when isScreen is false and handComponent is undefined', (done) => {
      const roomWithSingleComp: Room = {
        ...mockRoom,
        gameType: 'OneAndOnly',
        players: [{ connectionId: 'my-id', name: 'Tester', isHost: true, isReady: false, isScreen: false, score: 0 }]
      };

      service.gameComponent$.pipe(
        filter((c: any) => !!c),
        take(1)
      ).subscribe(comp => {
        expect(comp).toBeTruthy();
        done();
      });
      signalRMock.currentRoom$.next(roomWithSingleComp);
    });
  });
});
