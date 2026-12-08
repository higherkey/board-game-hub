import { inject, Injectable, DestroyRef, Type } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { BehaviorSubject, map } from 'rxjs';
import { AuthService } from '../../../services/auth.service';
import { GameDataService } from '../../../services/game-data.service';
import { GameSettings, Room, SignalRService, getRoomResultPhase } from '../../../services/signalr.service';
import { ToastService } from '../../../shared/services/toast.service';
import { LoggerService } from '../../../core/services/logger.service';
import { SoundService } from '../../../core/services/sound.service';
import { GAME_REGISTRY } from '../../games/game.registry';
import { TableLayout } from '../../../core/platform/table-hand.types';
import { defaultTableLayout, readTableLayout, writeTableLayout } from '../../../core/platform/table-layout';

@Injectable({
  providedIn: 'root'
})
export class GameRoomStateService {
  private readonly authService = inject(AuthService);
  private readonly signalRService = inject(SignalRService);
  private readonly gameDataService = inject(GameDataService);
  private readonly soundService = inject(SoundService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly toastService = inject(ToastService);
  private readonly logger = inject(LoggerService);
  private readonly destroyRef = inject(DestroyRef);


  // Expose core streams
  public readonly session$ = this.authService.session$;
  public readonly players$ = this.signalRService.players$;
  public readonly connectionStatus$ = this.signalRService.connectionStatus$;
  public readonly currentRoom$ = this.signalRService.currentRoom$;
  public readonly me$ = this.signalRService.me$;
  public readonly connectionId$ = this.signalRService.connectionId$;

  // Derived states
  public readonly isHost$ = this.signalRService.isHost$;
  public readonly gameStarted$ = this.currentRoom$.pipe(
    map(r => r?.state === 'Playing' || r?.state === 'Finished')
  );
  public readonly isIntermission$ = this.currentRoom$.pipe(
    map(r => r?.state === 'Finished')
  );

  // Component Selection & Synchronization State
  private readonly _gameComponent = new BehaviorSubject<Type<any> | null>(null);
  public readonly gameComponent$ = this._gameComponent.asObservable();
  
  private readonly _gameInputs = new BehaviorSubject<Record<string, any>>({});
  public readonly gameInputs$ = this._gameInputs.asObservable();

  public isScreen = false;
  /** How this device lays out a Table: a wall screen, or a tablet in the middle of the table. */
  public tableLayout: TableLayout = readTableLayout() ?? defaultTableLayout();
  public selectedGameType = 'None';
  public needsName = false;

  /** A tablet Table: the play surface fills the screen and each phone shows as a seat around it. */
  get isTabletTable(): boolean {
    return this.isScreen && this.tableLayout === 'tablet';
  }

  setTableLayout(layout: TableLayout) {
    this.tableLayout = layout;
    writeTableLayout(layout);
  }

  constructor() {
    this.logger.info('[GameRoomStateService] Initializing');
    
    // Subscribe to room updates to sync state and select component
    this.currentRoom$
      .pipe(takeUntilDestroyed())
      .subscribe(room => {
        if (room) {
          this.syncRoomState(room);
        }
      });
  }

  private previousRoomState: string = 'Lobby';
  private previousGameOver = false;

  private syncRoomState(room: Room) {
    // Sync local isScreen state with the server-side player state
    const me = room.players.find(p => p.connectionId === this.signalRService.getConnectionId());
    if (me && !this.needsName) {
      if (this.isScreen !== me.isScreen) {
        this.isScreen = me.isScreen;
      }
    }

    const finalGameOver = room.state === 'Finished' && getRoomResultPhase(room, 'GameOver') === 'GameOver';
    const victoryTransition = room.resultPhase != null
      ? finalGameOver && !this.previousGameOver
      : finalGameOver && this.previousRoomState === 'Playing';
    // A Four in a Row draw has no winner to celebrate.
    const drawnFourInARow = room.gameType === 'FourInARow' && !(room.gameData as { winnerId?: string } | undefined)?.winnerId;
    if (victoryTransition && !drawnFourInARow && (this.isScreen || !room.players.some(p => p.isScreen))) {
      this.soundService.playVictory();
    }
    this.previousRoomState = room.state;
    this.previousGameOver = finalGameOver;

    // Sync selected game type (respecting local override window if we decide to keep that logic here)
    if (room.gameType && this.selectedGameType !== room.gameType) {
      this.selectedGameType = room.gameType;
    }

    this.updateActiveGame(room);
  }


  private updateActiveGame(room: Room) {
    const isScreen = this.isScreen;
    const inputs = {
      room: room,
      myConnectionId: this.signalRService.getConnectionId() || '',
      isHost: this.signalRService.checkIsHost(room, this.signalRService.getConnectionId() || ''),
      isScreen,
      isTable: isScreen,
      isHand: !isScreen
    };
    this._gameInputs.next(inputs);

    const gameConfig = this.getGameConfig(room.gameType);
    if (gameConfig) {
      const component = isScreen
        ? gameConfig.tableComponent
        : (gameConfig.handComponent ?? gameConfig.tableComponent);
      this._gameComponent.next(component);
    } else {
      this._gameComponent.next(null);
    }
  }

  private getGameConfig(gameType: string) {
    if (!gameType || gameType === 'None') return null;
    
    let config = GAME_REGISTRY[gameType];

    // Fallback for case mismatches
    if (!config) {
      const pascalCase = gameType.charAt(0).toUpperCase() + gameType.slice(1).toLowerCase();
      config = GAME_REGISTRY[pascalCase];
    }

    return config;
  }

  /**
   * Initialize the room lifecycle: start connection and handle auto-join logic.
   */
  async initializeRoom(roomCode: string, isCreating: boolean) {
    if (isCreating) {
      this.signalRService.clearState();
      this.needsName = true;
      return;
    }

    const guestName = this.authService.getGuestName() || (this.authService.currentUserValue?.displayName);
    // Only a rejoin skips the entry screen: a new room asks again whether this device is a Table or a Hand.
    const rejoining = this.signalRService.getActiveRooms().some(r => r.code === roomCode);
    const autoJoin = !!guestName && rejoining;
    this.needsName = !autoJoin;
    this.rejoining = autoJoin;

    try {
      await this.signalRService.startConnection();
    } catch (err) {
      this.rejoining = false;
      this.logger.error('Failed to connect to room', err);
      this.toastService.showError('Failed to connect. Please try again.');
      return;
    }

    if (autoJoin) {
      this.autoJoin(roomCode, guestName);
    }
  }

  /** True while a reload is taking the seat back, so the page waits instead of showing the lobby. */
  rejoining = false;

  /** Start a fresh connection and take the seat back (the connection banner's Reconnect). */
  reconnect(): Promise<void> {
    return this.signalRService.resumeConnection(true);
  }

  private autoJoin(roomCode: string, name: string) {
    const currentRoom = this.signalRService.currentRoomSubject.value;
    if (currentRoom?.code !== roomCode) {
      this.rejoining = true;
      const savedRole = typeof localStorage !== 'undefined' ? localStorage.getItem('bgh_preferred_role') : null;
      const isScreen = savedRole ? savedRole === 'table' : this.isScreen;
      this.isScreen = isScreen;

      this.signalRService.joinRoom(roomCode, name, isScreen)
        .then(success => {
          if (success) {
            this.needsName = false;
          } else {
            this.needsName = true;
            this.toastService.showError(`Room ${roomCode} not found or no longer active.`);
            this.signalRService.removeActiveRoom(roomCode);
            this.router.navigate(['/shelf']).catch(err => this.logger.error('Failed to navigate to the shelf', err));
          }
        })
        .catch(err => {
          this.needsName = true;
          this.logger.error(`[GameRoomStateService] Auto-join failed for ${roomCode}`, err);
          this.toastService.showError('Failed to join room automatically.');
          this.router.navigate(['/shelf']).catch(err => this.logger.error('Failed to navigate to the shelf', err));
        })
        .finally(() => this.rejoining = false);
    } else {
      this.needsName = false;
      this.rejoining = false;
    }
  }

  async submitEntry(roomCode: string, isCreating: boolean, entryData: { name: string, joinType: 'player' | 'table', isPublic: boolean, tableLayout?: TableLayout }, selectedGameType: string) {
    this.authService.setGuestName(entryData.name);
    const isScreen = entryData.joinType === 'table';
    this.isScreen = isScreen;
    if (isScreen && entryData.tableLayout) this.setTableLayout(entryData.tableLayout);
    if (typeof localStorage !== 'undefined') {
      localStorage.setItem('bgh_preferred_role', entryData.joinType);
    }

    try {
      if (isCreating) {
        const newCode = await this.signalRService.createRoom(
          entryData.name,
          entryData.isPublic,
          selectedGameType,
          isScreen
        );
        this.logger.info(`Room created successfully: ${newCode}`);
        this.signalRService.updateIsHostStatus();
        await this.router.navigate(['/game', newCode]);
        return true;
      } else {
        this.logger.info(`User submitting entry to join room: ${roomCode}`);
        const success = await this.signalRService.joinRoom(roomCode, entryData.name, isScreen);
        if (!success) {
          this.toastService.showError(`Room "${roomCode}" not found or no longer active.`);
          await this.router.navigate(['/play']);
          return false;
        }
        return true;
      }
    } catch (err) {
      this.logger.error(`Failed to ${isCreating ? 'create' : 'join'} room`, err);
      this.toastService.showError(`Failed to ${isCreating ? 'create' : 'join'} room. Please try again.`);
      return false;
    }
  }

  // Facade methods for game actions
  async toggleReady(roomCode: string, forcedState?: boolean) {
    if (roomCode) {
      try {
        await this.signalRService.toggleReady(roomCode, forcedState);
      } catch (err) {
        this.logger.error('Failed to toggle ready', err);
        this.toastService.showError('Communication error. Please try again.');
      }
    }
  }

  async setGameType(roomCode: string, gameType: string) {
    try {
      await this.signalRService.setGameType(roomCode, gameType);
    } catch (err) {
      this.logger.error('Failed to set game type', err);
    }
  }

  async startGame(settings: GameSettings) {
    try {
      await this.signalRService.startGame(settings);
    } catch (err) {
      this.logger.error('Failed to start game', err);
      this.toastService.showError('Failed to start game.');
    }
  }

  async playAgain(settings: GameSettings) {
    try {
      await this.signalRService.updateSettings(settings);
      await this.signalRService.playAgain();
    } catch (err) {
      this.logger.error('Play again failed', err);
      this.toastService.showError('Failed to play again.');
    }
  }

  async nextRound(settings: GameSettings) {
    try {
      await this.signalRService.updateSettings(settings);
      await this.signalRService.nextRound();
    } catch (err) {
      this.logger.error('Next round failed', err);
      this.toastService.showError('Failed to start next round');
    }
  }

  async endGame() {
    try {
      await this.signalRService.endGame();
    } catch (err) {
      this.logger.error('Failed to end game', err);
    }
  }

  async pauseRound() {
    try {
      await this.signalRService.pauseGame();
    } catch (err) {
      this.logger.error('Failed to pause round', err);
    }
  }

  async resumeRound() {
    try {
      await this.signalRService.resumeGame();
    } catch (err) {
      this.logger.error('Failed to resume round', err);
    }
  }

  /** Resolves false when the end call failed, so a caller can try again. */
  async endRound(): Promise<boolean> {
    try {
      await this.signalRService.endRound();
      return true;
    } catch (err) {
      this.logger.error('Failed to end round', err);
      return false;
    }
  }

  async exitGame(roomCode: string) {
    if (roomCode) {
      try {
        await this.signalRService.setGameType(roomCode, 'None');
      } catch (err) {
        this.logger.error('Failed to exit game', err);
      }
    }
  }

  async requestUndo() {
    try {
      await this.signalRService.requestUndo();
    } catch (err) {
      this.logger.error('Failed to request undo', err);
    }
  }

  async leaveRoom(roomCode: string) {
    try {
      if (roomCode) {
        await this.signalRService.leaveRoom(roomCode);
      }
    } catch (err) {
      this.logger.error('Failed to leave room', err);
    } finally {
      this.router.navigate(['/shelf']).catch(err => this.logger.error('Failed to navigate to the shelf', err));
    }
  }

  async changeRole(isScreen: boolean) {
    try {
      this.isScreen = isScreen;
      if (typeof localStorage !== 'undefined') {
        localStorage.setItem('bgh_preferred_role', isScreen ? 'table' : 'player');
      }
      await this.signalRService.changeRole(isScreen);
    } catch (err) {
      this.logger.error('Failed to change role', err);
    }
  }

  async setHostPlayer(roomCode: string, targetId: string) {
    if (roomCode) {
      try {
        await this.signalRService.setHostPlayer(roomCode, targetId);
      } catch (err) {
        this.logger.error('Failed to set host player', err);
      }
    }
  }

  async removeHostPlayer(roomCode: string, targetId: string) {
    if (roomCode) {
      try {
        await this.signalRService.removeHostPlayer(roomCode, targetId);
      } catch (err) {
        this.logger.error('Failed to remove host player', err);
      }
    }
  }
}
