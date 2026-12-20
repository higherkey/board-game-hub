import { Injectable, OnDestroy } from '@angular/core';
import { environment } from '../../environments/environment';
import { HubConnection, HubConnectionBuilder, HubConnectionState, RetryContext } from '@microsoft/signalr';
import { BehaviorSubject, combineLatest, map, Observable } from 'rxjs';
import { ToastService } from '../shared/services/toast.service';
import { AuthService } from './auth.service';
import { LoggerService } from '../core/services/logger.service';
import { syncServerClock } from '../shared/server-clock';

export interface GameSettings {
  timerDurationSeconds: number;
  totalRounds?: number;
  letterMode: number; // 0=Normal, 1=Hard, 2=TrueRandom
  boardSize?: number; // 4, 5, 6
  listId?: number;
  customCategories?: string[];
  isGenerative?: boolean;
  generativeSeed?: string;
  /** Clover-Minded: each Hand may rotate one card per resolution round (default true). */
  cloverAllowPerPlayerSingleCardRotation?: boolean;
  /** One & Only: clue givers draw their clue instead of typing one word (default true). */
  oneAndOnlyDrawClues?: boolean;
  [key: string]: any;
}

export interface Player {
  connectionId: string;
  name: string;
  score: number;
  isHost: boolean;
  isReady: boolean;
  isScreen: boolean;
  isConnected?: boolean;
  avatarUrl?: string;
  isRegistered?: boolean;
}

export type RoomState = 'Lobby' | 'Playing' | 'Finished';
export type RoomResultPhase = 'RoundResults' | 'GameOver';

/** Null or absent phases preserve each caller's legacy continuation. */
export function getRoomResultPhase(room: Pick<Room, 'resultPhase'> | null | undefined, legacyPhase: RoomResultPhase | null = null): RoomResultPhase | null {
  return room?.resultPhase ?? legacyPhase;
}

export interface Room {
  code: string;
  players: Player[];
  state: RoomState;
  resultPhase?: RoomResultPhase | null;
  settings: GameSettings;
  gameType: string;

  // Generic Game State
  gameState: any; // Deprecated: Use gameData
  gameData: any; // Matches backend property

  roundNumber: number;
  totalRounds?: number;
  hostScreenId?: string;
  hostPlayerId?: string;
  creatorConnectionId?: string;

  // Voting
  nextGameVotes: { [key: string]: number }; // Vote is GameType enum int or string

  /** When play starts this round (UTC); later than now during a game's lead-in countdown. */
  roundStartTime?: string;
  roundEndTime?: string;
  isPaused: boolean;
  timeRemainingWhenPaused?: string;

  // Scores
  roundScores: { [key: string]: number };
  playerAnswers?: { [key: string]: string[] };

  // Undo System
  currentVote: any; // { initiatorId, initiatorName, votes: {} }
  undoSettings: { allowVoting: boolean, hostOnly: boolean };

  // Host Override (room-level readiness, independent of player states)
  isHostOverride?: boolean;
}

/** Quick retries first, then every 15s for as long as it takes: a phone can sleep for minutes. */
const RETRY_DELAYS_MS = [0, 1000, 2000, 5000, 10000];
const MAX_RETRY_DELAY_MS = 15000;
export function nextRetryDelay(context: Pick<RetryContext, 'previousRetryCount'>): number {
  return RETRY_DELAYS_MS[context.previousRetryCount] ?? MAX_RETRY_DELAY_MS;
}
/**
 * Away this long (tab hidden, screen off) and the socket may be dead without the client knowing yet:
 * the server drops a silent client after 30s. Start a fresh connection instead of waiting for it to time out.
 */
export const STALE_AFTER_MS = 30000;
/** Away at least this long and still connected: re-sync the room in case an update was missed. */
export const RESYNC_AFTER_MS = 5000;

@Injectable({
  providedIn: 'root'
})
export class SignalRService implements OnDestroy {
  private readonly hubConnection: HubConnection;
  public players$ = new BehaviorSubject<Player[]>([]);
  public connectionStatus$ = new BehaviorSubject<string>('Disconnected');
  public currentRoomSubject = new BehaviorSubject<Room | null>(null);
  public currentRoom$ = this.currentRoomSubject.asObservable();
  public publicRooms$ = new BehaviorSubject<Room[]>([]);
  public connectionId$ = new BehaviorSubject<string | null>(null);
  public me$: Observable<Player | null> = combineLatest([this.players$, this.connectionId$]).pipe(
    map(([players, myId]) => players.find(p => p.connectionId === myId) || null)
  );

  /**
   * Reactive observable to determine if the current player is the host.
   * Compines currentRoom and connectionId to ensures we react immediately when both are available.
   */
  public isHost$ = new BehaviorSubject<boolean>(false);

  // Generic Game Events (for custom game logic events)
  public gameEvents$ = new BehaviorSubject<{ type: string, payload: any } | null>(null);
  // Generic Game State Push (for optimized updates)
  public gameState$ = new BehaviorSubject<any>(null);

  // WebRTC Signaling Subjects
  public offerReceived$ = new BehaviorSubject<{ senderId: string, sdp: string } | null>(null);
  public answerReceived$ = new BehaviorSubject<{ senderId: string, sdp: string } | null>(null);
  public iceCandidateReceived$ = new BehaviorSubject<{ senderId: string, candidate: string } | null>(null);
  
  // Clover-Minded Transient Events
  public cloverCardMoved$ = new BehaviorSubject<{ connectionId: string, cardId: string, x: number, y: number } | null>(null);
  
  // TURN Server Configuration
  public turnServerCredentials$ = new BehaviorSubject<{ url: string, username?: string, credential?: string } | null>(null);

  constructor(
    private readonly toastService: ToastService,
    private readonly authService: AuthService,
    private readonly logger: LoggerService
  ) {
    this.hubConnection = new HubConnectionBuilder()
      .withUrl(environment.hubUrl, {
        accessTokenFactory: () => this.authService.getToken() || ''
      })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: nextRetryDelay })
      .build();

    this.watchPageLifecycle();

    // Watch room and connection changes to update isHost status
    this.currentRoom$.subscribe(room => this.updateIsHostStatus());
    this.connectionId$.subscribe(() => this.updateIsHostStatus());

    this.loadActiveRooms();

    // Debugging: Log when everyone is ready (and when they stop being ready)
    let wasReady = false;
    this.players$.subscribe(players => {
      const actualPlayers = players.filter(p => !p.isScreen);
      const readyPlayers = actualPlayers.filter(p => p.isReady);
      const isReady = actualPlayers.length > 0 && readyPlayers.length === actualPlayers.length;

      if (isReady && !wasReady) {
        this.logger.info(`[SignalR] Room is now READY. All ${actualPlayers.length} players are set.`);
        wasReady = true;
      } else if (!isReady && wasReady) {
        this.logger.info(`[SignalR] Room is NO LONGER ready. (${readyPlayers.length}/${actualPlayers.length} players ready)`);
        wasReady = false;
      }
    });

    this.hubConnection.onclose((err) => {
      this.logger.warn('SignalR Connection Closed', err);
      this.connectionStatus$.next('Disconnected');
      // Automatic reconnect never gives up, so a close means it was stopped or failed to start.
      // While in a room, keep trying so a dropped phone finds its way back without a reload.
      if (this.inRoom && !this.restartingStale) void this.recover();
    });

    this.hubConnection.onreconnecting((err) => {
      this.logger.info('SignalR Reconnecting...', err);
      this.connectionStatus$.next('Reconnecting');
    });

    this.hubConnection.onreconnected(async (id) => {
      this.logger.info('SignalR Reconnected', id);
      this.connectionId$.next(id || this.hubConnection.connectionId);
      void this.syncServerClock();
      if (this.currentRoomSubject.value && this.lastPlayerName) {
        await this.reconnectRoom();
      } else {
        this.connectionStatus$.next('Connected');
      }
      void this.validateActiveRooms();
    });

    this.hubConnection.on('SessionAssigned', (sessionId: string) => {
      if (sessionId) {
        localStorage.setItem('bgh_session_id', sessionId);
      }
    });

    this.hubConnection.on('PlayerJoined', (players: Player[]) => {
      this.logger.debug('SignalR Event: PlayerJoined', players);
      this.players$.next(players);
      const current = this.currentRoomSubject.value;
      if (current) {
        current.players = players;
        this.currentRoomSubject.next({ ...current });
      }
    });

    this.hubConnection.on('GameStarted', (room: Room) => {
      this.logger.info(`[SignalR] Received GameStarted: ${room.gameType} for room: ${room.code}`);
      this.currentRoomSubject.next(room);
      this.players$.next(room.players || []);
    });

    this.hubConnection.on('GamePaused', (room: Room) => {
      this.currentRoomSubject.next(room);
      this.players$.next(room.players || []);
    });

    this.hubConnection.on('GameResumed', (room: Room) => {
      this.currentRoomSubject.next(room);
      this.players$.next(room.players || []);
    });

    this.hubConnection.on('RoundEnded', (room: Room) => {
      this.currentRoomSubject.next(room);
      this.players$.next(room.players || []);
    });

    this.hubConnection.on('GameTypeChanged', (gameType: string) => {
      this.logger.info(`[SignalR] Received GameTypeChanged: ${gameType}`);
      const current = this.currentRoomSubject.value;
      if (current) {
        // The server only sends this once the room is back in the lobby. Switch state with the type so the
        // new game's component never renders against the old game's data while the state patch is in flight.
        this.currentRoomSubject.next({ ...current, gameType, state: 'Lobby', gameData: null });
      }
    });

    this.hubConnection.on('RoomUpdated', (room: Room) => {
      this.currentRoomSubject.next(room);
      this.players$.next(room.players || []);
    });

    this.hubConnection.on('SettingsUpdated', (settings: GameSettings) => {
      const current = this.currentRoomSubject.value;
      if (current) {
        current.settings = settings;
        this.currentRoomSubject.next({ ...current });
      }
    });

    this.hubConnection.on('UndoVoteStarted', (vote: any) => {
      const current = this.currentRoomSubject.value;
      if (current) {
        current.currentVote = vote;
        this.currentRoomSubject.next({ ...current });
      }
    });

    this.hubConnection.on('UndoVoteUpdate', (vote: any) => {
      const current = this.currentRoomSubject.value;
      if (current) {
        current.currentVote = vote;
        this.currentRoomSubject.next({ ...current });
      }
    });

    this.hubConnection.on('UndoVoteFinished', (result?: string) => {
      // State restoration arrives separately through the room state stream.
      const current = this.currentRoomSubject.value;
      if (current) {
        current.currentVote = null;
        this.currentRoomSubject.next({ ...current });
      }
      if (result === 'Passed') {
        this.toastService.showInfo('Undo vote passed. Game state has been restored.');
      } else if (result === 'Failed') {
        this.toastService.showInfo('Undo request was rejected.');
      } else {
        // Older servers only announce completion, without an outcome.
        this.toastService.showInfo('Undo vote completed.');
      }
    });

    this.hubConnection.on('GameRestored', (room: Room) => {
      // Full state restore
      this.currentRoomSubject.next(room);
      this.toastService.showInfo('Game state has been reverted!');
    });

    this.hubConnection.on('GameEvent', (type: string, payload: any) => {
      this.logger.debug(`SignalR GameEvent: ${type}`, payload);
      this.gameEvents$.next({ type, payload });
    });

    this.hubConnection.on('GameState', (state: any) => {
      this.gameState$.next(state);
    });

    // WebRTC Listeners
    this.hubConnection.on('ReceiveOffer', (senderId: string, sdp: string) => {
      this.offerReceived$.next({ senderId, sdp });
    });

    this.hubConnection.on('ReceiveAnswer', (senderId: string, sdp: string) => {
      this.answerReceived$.next({ senderId, sdp });
    });

    this.hubConnection.on('ReceiveIceCandidate', (senderId: string, candidate: string) => {
      this.iceCandidateReceived$.next({ senderId, candidate });
    });

    this.hubConnection.on('ReceiveTurnCredentials', (credentials: { url: string, username?: string, credential?: string }) => {
      this.logger.info(`[SignalR] Received TURN Credentials for ${credentials.url}`);
      this.turnServerCredentials$.next(credentials);
    });

    this.hubConnection.on('RoomTerminated', (message: string) => {
      const room = this.currentRoomSubject.value;
      if (room) {
        this.removeActiveRoom(room.code);
        this.currentRoomSubject.next(null);
        this.toastService.showError(message || 'Room has been closed');
      }
    });

    this.hubConnection.on('RoomDeleted', (code: string) => {
      this.removeActiveRoom(code);
    });

    this.hubConnection.on('RoomGameTypeChanged', (code: string, gameType: string) => {
      this.updateActiveRoomGameType(code, gameType);
    });

    this.hubConnection.on('RoomStatePatch', (patch: any) => {
      const current = this.currentRoomSubject.value;
      if (current) {
        // Deep clone to ensure immutability for OnPush change detection
        const newState = structuredClone(current);
        this.applyPatch(newState, patch);
        this.currentRoomSubject.next(newState);
        this.players$.next(newState.players); // Sync players stream
      }
    });

    // Public Lobby Events
    this.hubConnection.on('PublicRoomCreated', (room: Room) => {
      const current = this.publicRooms$.value;
      this.publicRooms$.next([...current, room]);
    });

    this.hubConnection.on('PublicRoomUpdated', (room: Room) => {
      const current = this.publicRooms$.value;
      const index = current.findIndex(r => r.code === room.code);
      if (index === -1) {
        // If not found, treat as created (e.g. if we joined late or it became public)
        this.publicRooms$.next([...current, room]);
      } else {
        const updated = [...current];
        updated[index] = room;
        this.publicRooms$.next(updated);
      }
    });

    this.hubConnection.on('PublicRoomDeleted', (code: string) => {
      const current = this.publicRooms$.value;
      this.publicRooms$.next(current.filter(r => r.code !== code));
    });

    this.hubConnection.on('CloverCardMoved', (connectionId: string, cardId: string, x: number, y: number) => {
      this.cloverCardMoved$.next({ connectionId, cardId, x, y });
    });
  }

  // ... startConnection implementation ...

  public async startGame(settings: GameSettings | null = null): Promise<void> {
    this.logger.info(`[SignalR] Invoking StartGame for room: ${this.currentRoomSubject.value?.code}`);
    await this.hubConnection.invoke('StartGame', this.currentRoomSubject.value?.code, settings);
  }

  /** Awaitable variant for controls that need pending/error feedback. */
  public submitGameAction(actionType: string, payload: any): Promise<void> {
    return this.hubConnection.invoke('SubmitAction', this.currentRoomSubject.value?.code, actionType, payload);
  }

  public sendGameAction(actionType: string, payload: any) {
    this.submitGameAction(actionType, payload)
      .catch(err => console.error(err));
  }

  public async pauseGame(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('PauseGame', roomCode);
  }

  public async resumeGame(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('ResumeGame', roomCode);
  }

  public submitAnswers(answers: string[]) {
    this.hubConnection.invoke('SubmitAnswers', this.currentRoomSubject.value!.code, answers)
      .catch(err => console.error(err));
  }

  public submitClue(clue: string) {
    this.hubConnection.invoke('SubmitClue', this.currentRoomSubject.value!.code, clue)
      .catch(err => console.error(err));
  }

  public submitGuess(guess: string, isPass: boolean = false) {
    this.hubConnection.invoke('SubmitAction', this.currentRoomSubject.value!.code, 'SUBMIT_GUESS', { guess, isPass })
      .catch(err => console.error(err));
  }

  public async endRound(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('EndRound', roomCode);
  }

  public async endGame(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('EndGame', roomCode);
  }

  public async playAgain(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('PlayAgain', roomCode);
  }

  public async nextRound(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('NextRound', roomCode);
  }

  public async voteNextGame(gameType: string): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('VoteNextGame', roomCode, gameType);
  }

  public async updateSettings(settings: GameSettings): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('UpdateSettings', roomCode, settings);
  }

  public async updateUndoSettings(settings: { allowVoting: boolean, hostOnly: boolean }): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('UpdateUndoSettings', roomCode, settings);
  }

  public async requestUndo(): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('RequestUndo', roomCode);
  }

  public async submitUndoVote(vote: boolean): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) await this.hubConnection.invoke('SubmitUndoVote', roomCode, vote);
  }

  private connectionPromise: Promise<void> | null = null;

  /** Measures how far this device's clock is from the server's, so round countdowns are right (#272). */
  private async syncServerClock(): Promise<void> {
    await syncServerClock(() => this.hubConnection.invoke<number>('GetServerTime'));
  }

  public async startConnection(): Promise<void> {
    if (this.hubConnection.state === HubConnectionState.Connected) {
      return;
    }

    if (this.connectionPromise) {
      return this.connectionPromise;
    }

    this.connectionPromise = (async () => {
      this.connectionStatus$.next('Connecting');
      try {
        await this.hubConnection.start();
        const connectionId = this.hubConnection.connectionId;
        this.connectionId$.next(connectionId);
        if (!this.roomReconnect) this.connectionStatus$.next('Connected');
        console.info('SignalR Connection started', connectionId);
        void this.syncServerClock();

        // Proactively validate active rooms on startup to catch any that closed while offline
        void this.validateActiveRooms();
      } catch (err) {
        console.error('Error while starting connection: ' + err);
        this.connectionStatus$.next('Error');
        throw err;
      } finally {
        this.connectionPromise = null;
      }
    })();

    return this.connectionPromise;
  }

  // --- Active Room Persistence ---
  private readonly ACTIVE_ROOMS_KEY = 'my_active_rooms';
  public activeRooms$ = new BehaviorSubject<{ code: string, gameType: string, lastPlayed: string }[]>([]);

  public getActiveRooms(): { code: string, gameType: string, lastPlayed: string }[] {
    const raw = localStorage.getItem(this.ACTIVE_ROOMS_KEY);
    return raw ? JSON.parse(raw) : [];
  }

  private loadActiveRooms() {
    this.activeRooms$.next(this.getActiveRooms());
  }

  private saveActiveRoom(code: string, gameType: string) {
    const rooms = this.getActiveRooms().filter(r => r.code !== code);
    rooms.unshift({ code, gameType, lastPlayed: new Date().toISOString() });
    localStorage.setItem(this.ACTIVE_ROOMS_KEY, JSON.stringify(rooms));
    this.loadActiveRooms();
  }

  private updateActiveRoomGameType(code: string, gameType: string) {
    const rooms = this.getActiveRooms();
    const room = rooms.find(r => r.code === code);
    if (room) {
      room.gameType = gameType;
      localStorage.setItem(this.ACTIVE_ROOMS_KEY, JSON.stringify(rooms));
      this.loadActiveRooms();
    }
  }

  public removeActiveRoom(code: string) {
    const rooms = this.getActiveRooms().filter(r => r.code !== code);
    localStorage.setItem(this.ACTIVE_ROOMS_KEY, JSON.stringify(rooms));
    this.loadActiveRooms();
  }

  public async validateActiveRooms(): Promise<void> {
    const currentRooms = this.getActiveRooms();
    if (currentRooms.length === 0) return;

    try {
      if (this.hubConnection.state !== HubConnectionState.Connected) {
        await this.startConnection();
      }

      const codes = currentRooms.map(r => r.code);
      const validCodes: string[] = await this.hubConnection.invoke('ValidateRooms', codes);

      const prunedRooms = currentRooms.filter(r => validCodes.includes(r.code));

      if (prunedRooms.length !== currentRooms.length) {
        localStorage.setItem(this.ACTIVE_ROOMS_KEY, JSON.stringify(prunedRooms));
        this.loadActiveRooms();
      }
    } catch (err) {
      console.error('Failed to validate active rooms:', err);
    }
  }

  public async createRoom(playerName: string, isPublic: boolean, gameType: string = 'None', isScreen = false): Promise<string> {
    const guestId = this.authService.getGuestId();
    await this.startConnection();
    return this.hubConnection.invoke('CreateRoom', playerName, isPublic, gameType, guestId, isScreen)
      .then((room: Room) => {
        this.logger.info(`[SignalR] Room created: ${room.code}, Game: ${room.gameType}`);
        this.lastPlayerName = playerName;
        this.lastIsScreen = isScreen;
        this.currentRoomSubject.next(room);
        this.players$.next(room.players);
        // Ensure we are host
        this.isHost$.next(true);
        // Save to active rooms
        this.saveActiveRoom(room.code, room.gameType);
        return room.code;
      });
  }

  public async getGameHistory(): Promise<any[]> {
    if (this.hubConnection.state !== HubConnectionState.Connected) {
      await this.startConnection();
    }
    const history: any[] = await this.hubConnection.invoke('GetGameHistory');

    // Map backend model (GameSessionPlayer -> GameSession) to frontend model
    return history.map(h => ({
      id: h.gameSessionId,
      gameType: h.gameSession?.gameType || 'Unknown',
      timestamp: h.gameSession?.endTime ? new Date(h.gameSession.endTime) : new Date(),
      result: this.getOrdinal(h.rank),
      score: h.score,
      players: h.gameSession?.players?.length || (h.score ? 1 : 0), // Fallback if players not included yet
      roomCode: h.gameSession?.roomCode
    }));
  }

  private getOrdinal(n: number): string {
    const s = ["th", "st", "nd", "rd"];
    const v = n % 100;
    return n + (s[(v - 20) % 10] || s[v] || s[0]);
  }

  public async getPublicRooms(): Promise<Room[]> {
    const rooms: Room[] = await this.hubConnection.invoke('GetPublicRooms');
    this.publicRooms$.next(rooms);
    return rooms;
  }

  public async joinLobby(): Promise<void> {
    if (this.hubConnection.state !== HubConnectionState.Connected) {
      await this.startConnection();
    }
    await this.hubConnection.invoke('JoinLobby');
    // Initial fetch to populate list
    await this.getPublicRooms();
  }

  public async leaveLobby(): Promise<void> {
    if (this.hubConnection.state === HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveLobby');
    }
  }

  public async validateRoomCode(code: string): Promise<boolean> {
    if (!code || code.trim().length !== 4) return false;
    if (this.hubConnection.state !== HubConnectionState.Connected) {
      await this.startConnection();
    }
    try {
      const validCodes: string[] = await this.hubConnection.invoke('ValidateRooms', [code.trim().toUpperCase()]);
      return !!(validCodes && validCodes.length > 0 && validCodes.includes(code.trim().toUpperCase()));
    } catch (err) {
      console.error('Failed to validate room code', err);
      return false;
    }
  }

  // --- Staying connected through sleep, background tabs and network changes ---

  private hiddenAt: number | null = null;
  private recovering: Promise<void> | null = null;
  /** True while a stale socket is being replaced, so its close event doesn't start a second recovery. */
  private restartingStale = false;

  private get inRoom(): boolean {
    return !!this.currentRoomSubject.value && !!this.lastPlayerName;
  }

  private readonly lifecycle = new AbortController();

  ngOnDestroy(): void {
    this.lifecycle.abort();
  }

  private watchPageLifecycle(): void {
    if (typeof document === 'undefined' || typeof window === 'undefined') return;
    const { signal } = this.lifecycle;
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'hidden') {
        this.hiddenAt ??= Date.now();
      } else {
        void this.resumeConnection();
      }
    }, { signal });
    window.addEventListener('online', () => void this.resumeConnection(), { signal });
    // Switching back from another desktop window doesn't change visibility; catch a dropped connection then too.
    window.addEventListener('focus', () => void this.resumeConnection(), { signal });
    // Restored from the back/forward cache: the old socket is gone.
    window.addEventListener('pageshow', event => {
      if ((event as PageTransitionEvent).persisted) void this.resumeConnection(true);
    }, { signal });
  }

  /**
   * Called when the page comes back (visible, online, restored). Reconnects a dropped connection and
   * catches the room up. Also the Reconnect button's action, with force to start a fresh connection.
   */
  public async resumeConnection(force = false): Promise<void> {
    const awayMs = this.hiddenAt === null ? 0 : Date.now() - this.hiddenAt;
    this.hiddenAt = null;
    const state = this.hubConnection.state;
    // Outside a room there's nothing to catch up on; the next page that needs the hub connects it.
    if (!this.inRoom) return;

    if (state === HubConnectionState.Connected) {
      if (force || awayMs >= STALE_AFTER_MS) {
        // The socket may be dead without the client knowing; replace it rather than wait for a timeout.
        this.restartingStale = true;
        try {
          await this.hubConnection.stop();
        } catch (err) {
          this.logger.warn('Failed to stop a stale connection', err);
        } finally {
          this.restartingStale = false;
        }
        await this.recover();
      } else if (awayMs >= RESYNC_AFTER_MS) {
        await this.reconnectRoom();
      }
      return;
    }

    if (state === HubConnectionState.Disconnected) {
      await this.recover();
    }
    // Connecting or Reconnecting: SignalR is already on it, and timers resume now the page is visible.
  }

  /** Start the connection again (backing off) and, when in a room, take the seat back. */
  private recover(): Promise<void> {
    this.recovering ??= (async () => {
      for (let attempt = 0; this.hubConnection.state === HubConnectionState.Disconnected; attempt++) {
        try {
          await this.startConnection();
        } catch {
          if (!this.inRoom) return;
          this.connectionStatus$.next('Reconnecting');
          await new Promise(resolve => setTimeout(resolve, nextRetryDelay({ previousRetryCount: attempt + 1 })));
        }
      }
      if (this.hubConnection.state === HubConnectionState.Connected && this.inRoom) {
        await this.reconnectRoom();
      }
    })().finally(() => this.recovering = null);
    return this.recovering;
  }

  private lastPlayerName: string | null = null;
  private lastIsScreen = false;
  private roomReconnect: Promise<void> | null = null;

  public get isScreenMode(): boolean {
    return this.lastIsScreen;
  }

  /** Restore the seat and room snapshot before letting controls send game actions again. */
  public async reconnectRoom(): Promise<void> {
    if (this.roomReconnect) return this.roomReconnect;
    const room = this.currentRoomSubject.value;
    const name = this.lastPlayerName;
    if (!room || !name) return;

    this.connectionStatus$.next('Reconnecting');
    this.roomReconnect = Promise.resolve().then(async () => {
      try {
        if (!await this.joinRoom(room.code, name, this.lastIsScreen)) {
          this.connectionStatus$.next('Disconnected');
          return;
        }
        this.connectionStatus$.next('Connected');
      } catch (err) {
        this.logger.error('Failed to reconnect to the room', err);
        this.connectionStatus$.next('Disconnected');
      }
    });
    try {
      await this.roomReconnect;
    } finally {
      this.roomReconnect = null;
    }
  }

  public async joinRoom(roomCode: string, playerName: string, isScreen = false): Promise<boolean> {
    if (this.hubConnection.state !== HubConnectionState.Connected) {
      await this.startConnection();
    }
    const guestId = this.authService.getGuestId();
    const sessionId = localStorage.getItem('bgh_session_id') || null;
    const room = await this.hubConnection.invoke('JoinRoom', roomCode, playerName, guestId, isScreen, sessionId);
    if (room) {
      this.lastPlayerName = playerName;
      this.lastIsScreen = isScreen;
      this.currentRoomSubject.next(room);
      this.players$.next(room.players); // Sync players immediately
      this.saveActiveRoom(roomCode, room.gameType); // Persist
      return true;
    } else {
      console.error('Failed to join room');
      return false;
    }
  }

  public async leaveRoom(roomCode: string): Promise<void> {
    await this.hubConnection.invoke('LeaveRoom', roomCode);
    this.removeActiveRoom(roomCode); // Remove from list
    this.clearState();
  }

  public clearState() {
    this.currentRoomSubject.next(null);
    this.players$.next([]);
    this.gameState$.next(null);
    this.gameEvents$.next(null);
    this.isHost$.next(false);
    this.turnServerCredentials$.next(null);
  }

  public async renamePlayer(newName: string): Promise<void> {
    if (this.hubConnection.state !== HubConnectionState.Connected) {
      await this.startConnection();
    }
    await this.hubConnection.invoke('RenamePlayer', newName);
  }

  public async toggleReady(roomCode: string, forcedState?: boolean): Promise<void> {
    if (forcedState !== undefined) {
      this.logger.info(`[SignalR] Requesting Ready OVERRIDE (${forcedState ? 'ON' : 'OFF'}) for room: ${roomCode}`);
    }
    await this.hubConnection.invoke('ToggleReady', roomCode, forcedState);
  }

  public async changeRole(isScreen: boolean): Promise<void> {
    await this.hubConnection.invoke('ChangeRole', isScreen);
    this.lastIsScreen = isScreen;
  }

  public async cloverDragMove(cardId: string, x: number, y: number): Promise<void> {
    const roomCode = this.currentRoomSubject.value?.code;
    if (roomCode) {
      try {
        await this.hubConnection.invoke('CloverDragMove', roomCode, cardId, x, y);
      } catch (err) {
        console.error(err);
      }
    }
  }
  // ... rest of file

  public async setHostPlayer(roomCode: string, targetId: string): Promise<void> {
    await this.hubConnection.invoke('SetHostPlayer', roomCode, targetId);
  }

  public async removeHostPlayer(roomCode: string, targetId: string): Promise<void> {
    await this.hubConnection.invoke('RemoveHostPlayer', roomCode, targetId);
  }

  public async setGameType(roomCode: string, gameType: string): Promise<void> {
    this.logger.info(`[SignalR] Invoking SetGameType: ${gameType} for room ${roomCode}`);
    return this.hubConnection.invoke('SetGameType', roomCode, gameType);
  }

  // WebRTC Invokers
  public async sendOffer(targetConnectionId: string, sdp: string) {
    await this.hubConnection.invoke('SendOffer', targetConnectionId, sdp);
  }

  public async sendAnswer(targetConnectionId: string, sdp: string) {
    await this.hubConnection.invoke('SendAnswer', targetConnectionId, sdp);
  }

  public async sendIceCandidate(targetConnectionId: string, candidate: string) {
    await this.hubConnection.invoke('SendIceCandidate', targetConnectionId, candidate);
  }
  public submitBreakingNewsSlot(slotId: number, value: string) {
    this.hubConnection.invoke('SubmitBreakingNewsSlot', this.currentRoomSubject.value!.code, slotId, value)
      .catch(err => console.error(err));
  }

  // --- Deepfake Methods ---
  public submitDeepfakeStroke(pathData: string, color: string) {
    this.hubConnection.invoke('DeepfakeStroke', this.currentRoomSubject.value!.code, pathData, color)
      .catch(err => console.error(err));
  }

  public submitDeepfakeVote(accusedId: string) {
    this.hubConnection.invoke('DeepfakeVote', this.currentRoomSubject.value!.code, accusedId)
      .catch(err => console.error(err));
  }

  public submitDeepfakeAiGuess(guess: string) {
    this.hubConnection.invoke('DeepfakeAiGuess', this.currentRoomSubject.value!.code, guess)
      .catch(err => console.error(err));
  }

  public getConnectionId(): string | null {
    return this.connectionId$.value || this.hubConnection.connectionId;
  }

  public updateIsHostStatus() {
    const room = this.currentRoomSubject.value;
    const myId = this.getConnectionId();
    if (!room || !myId) {
      this.isHost$.next(false);
      return;
    }

    const isHost = this.checkIsHost(room, myId);
    if (isHost !== this.isHost$.value) {
      this.isHost$.next(isHost);
    }
  }

  public checkIsHost(room: Room, myId: string): boolean {
    const me = room.players?.find(p => p.connectionId === myId);
    return (
      me?.isHost === true ||
      room.hostPlayerId === myId ||
      room.hostScreenId === myId
    );
  }

  // --- Universal Translator Methods ---
  public submitUniversalTranslatorToken(token: string) {
    this.hubConnection.invoke('UniversalTranslatorToken', this.currentRoomSubject.value!.code, token)
      .catch(err => console.error(err));
  }

  public submitUniversalTranslatorVote(targetId: string) {
    this.hubConnection.invoke('UniversalTranslatorVote', this.currentRoomSubject.value!.code, targetId)
      .catch(err => console.error(err));
  }

  public forceUniversalTranslatorPhase(phase: string) {
    this.hubConnection.invoke('UniversalTranslatorForcePhase', this.currentRoomSubject.value!.code, phase)
      .catch(err => console.error(err));
  }

  public pickUniversalTranslatorWord(word: string) {
    this.hubConnection.invoke('UniversalTranslatorPickWord', this.currentRoomSubject.value!.code, word)
      .catch(err => console.error(err));
  }

  // --- Poppycock Methods ---
  public submitPoppycockDefinition(definition: string) {
    this.hubConnection.invoke('SubmitPoppycockDefinition', this.currentRoomSubject.value!.code, definition)
      .catch(err => console.error(err));
  }

  public submitPoppycockVote(votedId: string) {
    this.hubConnection.invoke('SubmitPoppycockVote', this.currentRoomSubject.value!.code, votedId)
      .catch(err => console.error(err));
  }

  // --- Pictophone Methods ---
  public submitPictophonePage(content: string) {
    this.hubConnection.invoke('SubmitPictophonePage', this.currentRoomSubject.value!.code, content)
      .catch(err => console.error(err));
  }

  public submitPictophoneDraft(content: string) {
    this.hubConnection.invoke('SubmitPictophoneDraft', this.currentRoomSubject.value!.code, content)
      .catch(err => console.error(err));
  }

  public async forcePictophoneNext(roomCode: string) {
    await this.hubConnection.invoke('ForcePictophoneNext', roomCode);
  }

  public async revealPictophoneNext(roomCode: string) {
    await this.hubConnection.invoke('RevealPictophoneNext', roomCode);
  }

  public async starPictophonePage(roomCode: string, bookIndex: number, pageIndex: number): Promise<void> {
    await this.hubConnection.invoke('StarPictophonePage', roomCode, bookIndex, pageIndex);
  }

  public async getPictophoneSuggestions(): Promise<string[]> {
    return await this.hubConnection.invoke('GetPictophoneSuggestions');
  }

  public async getScatterbrainLists(): Promise<any[]> {
    return await this.hubConnection.invoke('GetScatterbrainLists');
  }

  // --- Symbology Methods ---
  public symbologyPlaceMarker(icon: string, type: string, color: string) {
    this.hubConnection.invoke('SymbologyPlaceMarker', this.currentRoomSubject.value!.code, icon, type, color)
      .catch(err => console.error(err));
  }

  public symbologyRemoveMarker(markerId: string) {
    this.hubConnection.invoke('SymbologyRemoveMarker', this.currentRoomSubject.value!.code, markerId)
      .catch(err => console.error(err));
  }
  // --- Wisecrack Methods ---
  public submitWisecrackAnswer(promptId: string, answer: string) {
    this.hubConnection.invoke('SubmitWisecrackAnswer', this.currentRoomSubject.value!.code, promptId, answer)
      .catch(err => console.error(err));
  }

  public submitWisecrackVote(choice: number) {
    this.hubConnection.invoke('SubmitWisecrackVote', this.currentRoomSubject.value!.code, choice)
      .catch(err => console.error(err));
  }

  public nextWisecrackBattle() {
    this.hubConnection.invoke('NextWisecrackBattle', this.currentRoomSubject.value!.code)
      .catch(err => console.error(err));
  }
  // --- Sushi Train ---
  public submitSushiTrainSelection(cardId: string) {
    this.hubConnection.invoke('SubmitSushiTrainSelection', this.currentRoomSubject.value!.code, cardId)
      .catch(err => console.error(err));
  }

  public toggleSushiTrainChopsticks() {
    this.hubConnection.invoke('ToggleSushiTrainChopsticks', this.currentRoomSubject.value!.code)
      .catch(err => console.error(err));
  }

  // --- Great Minds Methods ---
  public submitGreatMindsCard(cardValue: number) {
    this.hubConnection.invoke('SubmitGreatMindsCard', this.currentRoomSubject.value!.code, cardValue)
      .catch(err => console.error(err));
  }

  public submitGreatMindsSync() {
    this.hubConnection.invoke('SubmitGreatMindsSync', this.currentRoomSubject.value!.code)
      .catch(err => console.error(err));
  }

  /** How far this player is lifting their card (0 to 1). Relayed to the room as a GM_PRESENCE game event, never stored. */
  public sendGreatMindsPresence(value: number) {
    const code = this.currentRoomSubject.value?.code;
    if (!code) return;
    this.hubConnection.invoke('GreatMindsPresence', code, value)
      .catch(err => console.error(err));
  }

  private applyPatch(target: any, patch: any) {
    if (!target || !patch) return;

    for (const key of Object.keys(patch)) {
      if (key === '__proto__' || key === 'constructor' || key === 'prototype') {
        continue;
      }

      const patchValue = patch[key];
      const targetValue = target[key];

      // If patch value is null, we might mean "delete" or "set to null".
      // Our backend diff sends null for "set to null".
      if (patchValue === null) {
        target[key] = null;
        continue;
      }

      // If array, we replaced the whole array in backend implementation, so just overwrite.
      if (Array.isArray(patchValue)) {
        target[key] = patchValue;
        continue;
      }

      // If object, recurse
      if (typeof patchValue === 'object' && typeof targetValue === 'object' && targetValue !== null && !Array.isArray(targetValue)) {
        this.applyPatch(targetValue, patchValue);
      } else {
        // Primitive or structure replacement
        target[key] = patchValue;
      }
    }
  }
}

