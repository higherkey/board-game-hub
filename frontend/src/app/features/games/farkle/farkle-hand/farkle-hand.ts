import { Component, Input, ChangeDetectionStrategy, OnChanges, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { DiceTrayComponent } from '../../../../shared/components/dice-tray/dice-tray.component';
import { FarkleLanding, farkleTrayDice } from '../farkle-dice';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';
import { ActionDockComponent } from '../../shared/components/action-dock/action-dock.component';
import { FarkleRulesComponent } from '../farkle-rules/farkle-rules.component';
import { canSkipFarkleTurn, farkleEntries, farkleStatus } from '../farkle-chrome';

export enum FarklePhase {
  Rolling = 'Rolling',
  Picking = 'Picking',
  Farkled = 'Farkled',
  Banked = 'Banked',
  GameOver = 'GameOver'
}

export type FarkleBankBlockedReason = 'NonScoringDice' | 'NothingToBank' | 'OpeningThreshold';

interface FarkleDie {
  value: number;
  isHeld: boolean;
  isScoring: boolean;
  isReserved: boolean;
}

interface FarklePlayerState {
  playerId: string;
  playerName: string;
  totalScore: number;
  lastTurnScore: number;
  isFinalTurn: boolean;
}

interface FarkleState {
  /** Goes up on every server roll; the dice tray throws only when it changes. */
  rollId?: number;
  activePlayerId: string;
  currentTurnScore: number;
  bankableScore?: number | null;
  /** What banking now would score, even when the server will not allow it yet. */
  pendingTurnScore?: number | null;
  /** Why Bank is unavailable, or null when the active player may bank. */
  bankBlockedReason?: FarkleBankBlockedReason | null;
  /** A player's first bank must reach this to get on the score pad. */
  openingThreshold?: number;
  dice: FarkleDie[];
  phase: FarklePhase;
  playerStates: { [key: string]: FarklePlayerState };
  winningPlayerId?: string;
}

@Component({
  selector: 'app-farkle-hand',
  standalone: true,
  imports: [CommonModule, DiceTrayComponent, TableauRingComponent, ActionDockComponent, FarkleRulesComponent],
  templateUrl: './farkle-hand.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './farkle-hand.scss'
})
export class FarkleHandComponent implements OnInit, OnChanges {
  private readonly chrome = inject(GameChromeService);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  protected readonly trayDice = farkleTrayDice();
  protected readonly bankedDice = farkleTrayDice(true);
  protected readonly landing = new FarkleLanding();
  /** Platform-standard inputs — passed in via GameRoomComponent's gameInputs. */
  @Input() room!: Room;
  @Input() myConnectionId: string = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  get state(): FarkleState | null {
    return this.room?.gameData as FarkleState;
  }

  constructor(protected readonly signalRService: SignalRService) {}

  get canPick(): boolean {
    const state = this.state;
    return !!state && this.room.state === 'Playing' && !this.room.isPaused &&
      this.signalRService.connectionStatus$.value === 'Connected' &&
      this.myConnectionId === state.activePlayerId && this.landing.phase(state) === FarklePhase.Picking;
  }

  get canSkip(): boolean {
    return !!this.state && canSkipFarkleTurn(this.room, this.state, this.myConnectionId);
  }

  get bankableScore(): number | null {
    const state = this.state;
    if (!state) return null;
    return state.bankableScore === undefined ? state.currentTurnScore || null : state.bankableScore;
  }

  /** The total the Bank button shows: what would be banked, even before it is allowed. */
  get bankLabelScore(): number {
    const state = this.state;
    if (!state) return 0;
    return this.bankableScore ?? state.pendingTurnScore ?? state.currentTurnScore;
  }

  /** Plain words for why Bank is greyed out, so a player is never left guessing. */
  get bankHint(): string | null {
    const state = this.state;
    if (!state || this.bankableScore !== null) return null;
    switch (state.bankBlockedReason) {
      case 'OpeningThreshold': {
        const threshold = state.openingThreshold ?? 500;
        const pending = state.pendingTurnScore ?? state.currentTurnScore;
        return `Your first bank needs ${threshold.toLocaleString()} to get on the board. ` +
          `You have ${pending.toLocaleString()}, so try to get ${(threshold - pending).toLocaleString()} more.`;
      }
      case 'NonScoringDice':
        return 'A die you kept does not score. Tap it again to put it back.';
      case 'NothingToBank':
        return 'Tap a scoring die to keep it.';
      default:
        return null;
    }
  }

  get entries() {
    return farkleEntries(this.state, this.myConnectionId);
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
  }

  ngOnChanges(): void {
    const state = this.state;
    this.chrome.publish({
      status: farkleStatus(state, this.myConnectionId, this.room),
      progress: state && state.phase !== FarklePhase.GameOver && state.currentTurnScore > 0 ? `Turn score ${state.currentTurnScore}` : '',
      scores: this.entries,
      ended: state?.phase === FarklePhase.GameOver
    });
  }

  roll(): void {
    if (this.canPick) this.signalRService.sendGameAction('ROLL', { rollId: this.state?.rollId });
  }

  bank(): void {
    if (this.canPick && this.bankableScore !== null)
      this.signalRService.sendGameAction('BANK', { rollId: this.state?.rollId });
  }

  toggleDie(trayIndex: number): void {
    if (!this.canPick) return;
    const entry = this.getGroupedDice('available')[trayIndex];
    if (entry) this.signalRService.sendGameAction('TOGGLE_DIE', { index: entry.index, rollId: this.state?.rollId });
  }

  getGroupedDice(type: 'keeping' | 'reroll' | 'available'): { die: FarkleDie, index: number }[] {
    if (!this.state) return [];
    return this.state.dice
      .map((die, index) => ({ die, index }))
      .filter(item => {
        if (type === 'keeping') return item.die.isHeld || item.die.isReserved;
        if (type === 'available') return !item.die.isHeld;
        return !item.die.isHeld && !item.die.isReserved;
      });
  }

  getRollCount(): number {
    if (!this.state) return 0;
    return this.state.dice.filter(d => !d.isHeld && !d.isReserved).length;
  }

}
