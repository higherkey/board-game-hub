import { RoomQrComponent } from '../../../../shared/components/room-qr/room-qr.component';
import { Component, EventEmitter, Input, Output, OnChanges, OnInit, SimpleChanges, ChangeDetectionStrategy, DestroyRef, ViewChild, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ConfirmService } from '../../../../shared/services/confirm.service';
import { ToastService } from '../../../../shared/services/toast.service';
import { LoggerService } from '../../../../core/services/logger.service';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { GameSettings, SignalRService, Player, RoomResultPhase, getRoomResultPhase } from '../../../../services/signalr.service';
import { GameDataService, GameDefinition, TimerType } from '../../../../services/game-data.service';
import { GameComboboxComponent } from '../game-combobox/game-combobox.component';
import { isTableOptional } from '../../../../shared/table-optional';

/** Host-adjustable counts, with the same units the games use. */
/** Round/card counts a game starts with when it is picked, where the shared default (5) doesn't fit. */
const DEFAULT_TOTAL_ROUNDS: Readonly<Record<string, number>> = { OneAndOnly: 12 };

const ROUND_SETTINGS: Readonly<Record<string, string>> = {
  Babble: 'Rounds', Scatterbrain: 'Rounds', OneAndOnly: 'Cards', Deepfake: 'Rounds',
  Poppycock: 'Rounds', Symbology: 'Rounds', UniversalTranslator: 'Rounds',
  BreakingNews: 'Stories', HotPotato: 'Potatoes'
};

@Component({
  selector: 'app-host-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, GameComboboxComponent, RoomQrComponent],
  templateUrl: './host-settings.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './host-settings.component.scss'
})
export class HostSettingsComponent implements OnChanges, OnInit {
  private readonly destroyRef = inject(DestroyRef);
  private readonly toastService = inject(ToastService);
  @Input() roomCode!: string;
  @Input() currentGameType: string | undefined = 'None';
  @Input() compactMode = false;
  @Input() isIntermission = false;
  @Input() resultPhase?: RoomResultPhase | null;
  @Input() currentRound = 1;
  @Input() totalRounds = 5;
  @Input() players: Player[] = [];
  @Input() meReady = false;
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isHostOverride = false;
  @Output() gameStart = new EventEmitter<any>();
  @Output() nextRound = new EventEmitter<GameSettings>();
  @Output() playAgain = new EventEmitter<GameSettings>();
  @Output() endGame = new EventEmitter<MouseEvent>();
  @Output() exitGame = new EventEmitter<MouseEvent>();
  @Output() toggleReady = new EventEmitter<boolean>();

  @ViewChild(GameComboboxComponent) private readonly gameCombobox?: GameComboboxComponent;

  selectedGameType = 'None';
  availableGames: GameDefinition[] = [];
  gameSearchQuery = '';

  settings: GameSettings = {
    timerDurationSeconds: 60,
    totalRounds: 5,
    letterMode: 0,
    boardSize: 4,
    listId: undefined
  };

  listSelectionMode: 'manual' | 'random' | 'generative' = 'manual';
  selectedListId: number = 1;
  scatterbrainLists: any[] = [];
  previewedList: any = null;

  undoSettings = { allowVoting: true, hostOnly: false };

  constructor(
    private readonly signalRService: SignalRService,
    private readonly gameDataService: GameDataService,
    private readonly confirmService: ConfirmService,
    private readonly logger: LoggerService
  ) { }

  ngOnInit() {
    this.gameDataService.games$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(games => {
      if (games) {
        // Allow Deployed, Testing, AND InDevelopment (to match Games Library)
        this.availableGames = games.filter(g => g.status === 'Deployed' || g.status === 'Testing' || g.status === 'InDevelopment');
        this.syncSelectedGame();
      }
    });

    this.gameDataService.refreshGames();

    const room = this.signalRService.currentRoomSubject.value;
    if (room?.undoSettings) {
      this.undoSettings = { ...room.undoSettings };
    }

    const initialDefault = DEFAULT_TOTAL_ROUNDS[this.currentGameType || ''];
    if (initialDefault) this.settings.totalRounds = initialDefault;

    // Initialize settings from room if available (persists between rounds)
    if (room?.settings) {
      this.settings = { ...this.settings, ...room.settings };
      // Handle special mapping if needed
      if (this.settings.listId) {
        this.selectedListId = this.settings.listId;
        this.listSelectionMode = 'manual';
      } else if (this.settings.isGenerative) {
        this.listSelectionMode = 'generative';
      }
    }

    // Fetch lists if Scatterbrain
    if (this.currentGameType === 'Scatterbrain' || this.selectedGameType === 'Scatterbrain') {
      this.signalRService.getScatterbrainLists().then(lists => {
        this.scatterbrainLists = lists;
        if (this.selectedListId) {
          this.previewList(this.selectedListId);
        }
      });
    }
  }

  ngOnChanges(changes?: SimpleChanges) {
    const type = this.currentGameType || 'None';
    const gameChange = changes?.['currentGameType'];
    // A game picked while the room is open starts with its own default count; a room joined mid-way keeps its settings.
    if (gameChange && !gameChange.firstChange && type !== gameChange.previousValue && DEFAULT_TOTAL_ROUNDS[type]) {
      this.settings.totalRounds = DEFAULT_TOTAL_ROUNDS[type];
    }
    if (type !== this.selectedGameType) {
      this.selectedGameType = type;
      this.syncSelectedGame();
    }
  }

  syncSelectedGame() {
    if (!this.selectedGameType || this.selectedGameType === 'None' || !this.availableGames.length) return;

    // Robust matching: Try ID (case-insensitive) then Name (case-insensitive)
    const query = this.selectedGameType.toLowerCase();
    const game = this.availableGames.find(g =>
      g.id.toLowerCase() === query ||
      g.name.toLowerCase() === query
    );

    if (game) {
      // Synchronize search query label if it's currently empty or generic
      if (!this.gameSearchQuery || this.gameSearchQuery === '...' || this.gameSearchQuery === 'None') {
        this.gameSearchQuery = game.name;
      }

      // Important: Only apply defaults if we don't already have specialized settings from the room
      // or if we are currently at standard defaults and switching games.
      if (game.defaultRoundLengthSeconds > 0) {
        this.settings.timerDurationSeconds = game.defaultRoundLengthSeconds;
      } else if (game.timerType === 0) {
        this.settings.timerDurationSeconds = 0;
      }

      // Apply other defaults if needed
      if (game.id === 'Babble' && (!this.settings.boardSize || this.settings.boardSize === 4)) {
        this.settings.boardSize = 4;
      }

      // Apply per-game metadata defaults (e.g., checkbox defaults).
      // This keeps "on by default" game settings working when the host never touches the UI.
      if (Array.isArray(game.parsedMetadata)) {
        for (const meta of game.parsedMetadata) {
          if (!meta || !meta.id || meta.type !== 'checkbox') continue;

          const currentVal = (this.settings as any)[meta.id];
          if (currentVal === undefined) {
            // Accept multiple naming conventions to stay compatible with potential older metadata.
            (this.settings as any)[meta.id] = meta.default ?? meta.defaultValue ?? false;
          }
        }
      }

      // Pre-fetch Scatterbrain lists if needed
      if (game.id === 'Scatterbrain') {
        if (!this.scatterbrainLists.length) {
          this.signalRService.getScatterbrainLists().then(lists => {
            this.scatterbrainLists = lists;
            if (this.selectedListId) this.previewList(this.selectedListId);
            // Ensure first list is selected if none is
            if (!this.settings.listId) {
              this.settings.listId = lists[0]?.id || 1;
              this.selectedListId = this.settings.listId as number;
            }
          });
        }
      }
    }
  }

  async changeGameType(typeOrName?: string) {
    if (typeOrName) {
      const found = this.availableGames.find(g =>
        g.id.toLowerCase() === typeOrName.toLowerCase() ||
        g.name.toLowerCase() === typeOrName.toLowerCase()
      );
      this.selectedGameType = found ? found.id : 'None';
    } else if (!this.selectedGameType) {
      this.selectedGameType = 'None';
    }

    if (this.roomCode) {
      // Compact controls only show inside a game, so switching there ends that game: confirm first.
      if (this.compactMode) {
        const previous = this.currentGameType || 'None';
        const next = this.availableGames.find(g => g.id === this.selectedGameType);
        const confirmed = this.selectedGameType !== previous && this.selectedGameType !== 'None' && await this.confirmService.confirm({
          title: `Switch to ${next?.name ?? 'another game'}?`,
          message: 'This ends the current game. Everyone goes back to the lobby with the new game picked.',
          confirmLabel: 'SWITCH GAME',
          cancelLabel: 'KEEP PLAYING'
        });
        if (!confirmed) {
          this.selectedGameType = previous;
          // ngModel never saw the cancelled pick as an input, so it would not repaint; reset the box directly.
          this.gameCombobox?.writeValue(previous);
          return;
        }
      }

      this.gameSearchQuery = this.availableGames.find(g => g.id === this.selectedGameType)?.name || '';
      console.info(`[HostSettings] Requesting Game Change to: ${this.selectedGameType}`);
      await this.signalRService.setGameType(this.roomCode, this.selectedGameType);
      this.syncSelectedGame();
    }
  }

  get filteredGames() {
    if (!this.gameSearchQuery) return this.availableGames;
    return this.availableGames.filter(g => g.name.toLowerCase().includes(this.gameSearchQuery.toLowerCase()));
  }

  get selectedGame(): GameDefinition | undefined {
    const type = this.selectedGameType.toLowerCase();
    return this.availableGames.find(g => g.id.toLowerCase() === type || g.name.toLowerCase() === type);
  }

  updateListId() {
    this.settings.listId = undefined;
    this.settings.isGenerative = false;

    if (this.listSelectionMode === 'manual') {
      this.settings.listId = this.selectedListId;
    } else if (this.listSelectionMode === 'generative') {
      this.settings.isGenerative = true;
    }
  }

  previewList(listId: number) {
    this.previewedList = this.scatterbrainLists.find(l => l.id === listId);
  }

  updateBoardSize(size: string) {
    this.settings.boardSize = Number.parseInt(size, 10);
  }

  saveUndoSettings() {
    this.signalRService.updateUndoSettings(this.undoSettings);
  }

  /** A new game may start only when every player is ready, or the host forced room readiness (#66). */
  get canStartNewGame(): boolean {
    if (this.isHostOverride) return true;
    const playersOnly = this.players.filter(p => !p.isScreen);
    return playersOnly.length > 0 && playersOnly.every(p => p.isReady);
  }

  /** Why a new game cannot start with the Hands in the room, or null when it can. Next rounds are never blocked. */
  get startBlocker(): string | null {
    const game = this.selectedGame;
    if (this.isIntermission || !game?.minPlayers) return null;
    const hands = this.players.filter(p => !p.isScreen && (game.id !== 'GreatMinds' || p.isConnected !== false)).length;
    const atLeast = game.maxPlayers === game.minPlayers ? '' : 'at least ';
    if (hands < game.minPlayers) return `${game.name} needs ${atLeast}${game.minPlayers} ${game.minPlayers === 1 ? 'player' : 'players'}. ${hands} ${hands === 1 ? 'has' : 'have'} joined.`;
    if (game.maxPlayers && hands > game.maxPlayers) return `${game.name} takes at most ${game.maxPlayers} players. ${hands} have joined.`;
    if (!isTableOptional(game.id) && !this.players.some(p => p.isScreen && p.isConnected !== false)) {
      return `${game.name} needs a shared screen. Join a TV, laptop or tablet as the Table.`;
    }
    return null;
  }

  /** Some games set their own win conditions and have no host-configured round count. */
  get roundsLabel(): string | undefined {
    return Object.hasOwn(ROUND_SETTINGS, this.selectedGameType) ? ROUND_SETTINGS[this.selectedGameType] : undefined;
  }

  get usesTimer(): boolean {
    const timer = this.selectedGame?.timerType;
    return timer === TimerType.Required || timer === TimerType.Optional;
  }

  get isGameOver(): boolean {
    return getRoomResultPhase(this) === 'GameOver';
  }

  get legacyFinish(): boolean {
    return this.resultPhase == null && this.isIntermission && this.currentRound >= (this.settings.totalRounds || 5);
  }

  get startLabel(): string {
    return this.isGameOver ? 'PLAY AGAIN' : this.legacyFinish ? 'BACK TO LOBBY' : this.isIntermission ? 'NEXT ROUND' : 'START GAME';
  }

  /** Mid-round the button ends the game and shows final scores; between rounds and after the game it goes back to the lobby. */
  get endLabel(): string {
    return this.isIntermission ? 'BACK TO LOBBY' : 'END GAME';
  }

  startGame(event?: MouseEvent) {
    const playersOnly = this.players.filter(p => !p.isScreen);

    if (playersOnly.length === 0) {
      this.toastService.showWarning('Cannot start the game! No players in the room.');
      return;
    }

    // Starting a new game requires readiness or the host override; next rounds are not gated.
    if (!this.isIntermission && !this.canStartNewGame) {
      // Point to the button this device actually shows: the Table can force the room ready, a phone readies itself.
      this.toastService.showWarning(this.isScreen
        ? 'Waiting for players to ready up. Tap "Force Room Ready" to start anyway.'
        : 'Waiting for players to ready up. Tap "Set Personal Ready" when you are set.');
      return;
    }

    this.confirmStart(event);
  }

  confirmStart(event?: MouseEvent) {
    this.logger.info(`[HostSettings] Host confirms start of ${this.isIntermission ? 'next round' : 'game'}`);
    if (this.isGameOver) {
      this.playAgain.emit(this.settings);
    } else if (this.isIntermission) {
      if (this.legacyFinish) {
        this.endGame.emit(event);
      } else {
        this.nextRound.emit(this.settings);
      }
    } else {
      this.gameStart.emit(this.settings);
    }
  }

  emitExitGame(event?: MouseEvent) {
    this.exitGame.emit(event);
  }

  /** Mid-round, end the game and show final scores; between rounds or after the game, go back to the lobby. */
  emitEndGame(event?: MouseEvent) {
    if (this.isIntermission) {
      this.exitGame.emit(event);
    } else {
      this.endGame.emit(event);
    }
  }


  onToggleReady() {
    if (this.isScreen) {
      const newState = !this.isHostOverride;
      this.logger.info(`[HostSettings] Screen-Host triggering Room Ready override (forcedState: ${newState})`);
      if (newState && this.selectedGameType === 'None') {
        this.toastService.showWarning('Please select a game first!');
        return;
      }
      // If we are the Screen (Table), toggle the room-level override
      this.toggleReady.emit(newState);
    } else {
      this.logger.info(`[HostSettings] Player-Host toggling personal readiness (forcedState: undefined)`);
      // If we are a Player-Host, just toggle our own personal readiness
      this.toggleReady.emit(undefined);
    }
  }
}
