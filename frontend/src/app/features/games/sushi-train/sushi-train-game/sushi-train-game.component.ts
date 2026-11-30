import { ChangeDetectionStrategy, ChangeDetectorRef, Component, inject, Input, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import {
  dish, DishInfo, groupPlate, openWasabi, PlateGroup, plateNumber, seats, SushiCard, SushiPlayerState, SushiTrainState, TOTAL_ROUNDS
} from '../sushi-train.models';

type Seat = SushiPlayerState & { away: boolean; isMe: boolean; groups: PlateGroup[] };

/** The server sends isConnected on every player; treat a missing flag as connected. */
const isConnected = (player: object): boolean => (player as { isConnected?: boolean }).isConnected !== false;

/**
 * Sushi Train! on both devices. The Table shows everyone's plate as the dishes come in, the round recap
 * and the final scores. A Hand is your hand of dishes to pick from, with your plate underneath.
 * Without a Table, each Hand also shows the other plates, so the game plays on phones alone.
 */
@Component({
  selector: 'app-sushi-train-game',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './sushi-train-game.component.html',
  styleUrl: './sushi-train-game.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class SushiTrainGameComponent implements OnInit, OnChanges {
  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isCreator = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  readonly totalRounds = TOTAL_ROUNDS;
  readonly dish = dish;
  sending = false;
  table: Seat[] = [];
  private lastTurn: string | null = null;

  get state(): SushiTrainState | null { return this.room?.gameData as SushiTrainState ?? null; }
  get isViewer(): boolean { return this.isScreen || this.isTable; }
  get me(): Seat | undefined { return this.table.find(s => s.isMe); }
  get others(): Seat[] { return this.table.filter(s => !s.isMe); }
  get isLive(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get drafting(): boolean { return !!this.state && !this.state.isRoundOver && !this.state.isGameOver; }
  get hasTable(): boolean { return this.room?.players?.some(p => p.isScreen && isConnected(p)) ?? false; }
  get plate(): number { return this.state ? plateNumber(this.state) : 0; }
  get myHand(): SushiCard[] { return this.me?.hand ?? []; }
  get canPick(): boolean { return this.drafting && this.isLive && !!this.me; }
  get canUseChopsticks(): boolean {
    const me = this.me;
    return this.canPick && !!me && me.tableau.some(c => c.type === 'Chopsticks') && me.hand.length > 1;
  }
  get picksNeeded(): number { return this.me?.isUsingChopsticks ? 2 : 1; }
  get picksMade(): number {
    const me = this.me;
    return me ? [me.selectedCardId, me.selectedCardId2].filter(Boolean).length : 0;
  }
  get waitingOn(): Seat[] { return this.table.filter(s => !s.hasSelected); }
  /** Everyone still connected has picked, but someone dropped off. */
  get awayHolding(): Seat[] {
    const waiting = this.waitingOn;
    return this.drafting && waiting.length > 0 && waiting.every(s => s.away) ? waiting : [];
  }
  get canPlayForAway(): boolean { return this.awayHolding.length > 0 && this.isLive && this.inRoom; }
  get canStartNextRound(): boolean { return !!this.state?.isRoundOver && !this.state.isGameOver && this.isLive && this.inRoom; }
  get inRoom(): boolean { return this.room?.players?.some(p => p.connectionId === this.myConnectionId) ?? false; }
  get winners(): Seat[] { return this.table.filter(s => this.state?.winnerIds?.includes(s.playerId)); }
  get ranking(): Seat[] {
    return [...this.table].sort((a, b) => b.totalScore - a.totalScore || b.puddings.length - a.puddings.length);
  }
  /** Who your hand goes to next, so you know who you're feeding. */
  get passingTo(): string {
    const index = this.table.findIndex(s => s.isMe);
    if (index < 0 || this.table.length < 2) return '';
    return this.table[(index + 1) % this.table.length].playerName;
  }
  get myWasabi(): number { return openWasabi(this.me?.tableau ?? []); }

  get status(): string {
    const game = this.state;
    if (!game) return '';
    if (game.isGameOver) {
      const names = this.winners.map(w => w.playerName);
      return names.length > 1 ? `${names.join(' and ')} share the win!` : names.length ? `${names[0]} wins!` : 'Game over';
    }
    if (game.isRoundOver) return `Round ${game.round} scores`;
    if (this.isViewer || !this.me) {
      const waiting = this.waitingOn.length;
      return waiting ? `Waiting for ${waiting} ${waiting === 1 ? 'diner' : 'diners'}` : 'Serving…';
    }
    if (this.me.hasSelected) return 'Picked! Waiting for the others';
    return this.me.isUsingChopsticks ? `Pick 2 dishes (${this.picksMade} of 2)` : 'Pick a dish';
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
  }

  ngOnChanges(): void {
    const game = this.state;
    const players = this.room?.players ?? [];
    this.table = game ? seats(game).map(p => {
      const player = players.find(pl => pl.connectionId === p.playerId);
      return {
        ...p,
        hand: p.hand ?? [],
        tableau: p.tableau ?? [],
        puddings: p.puddings ?? [],
        away: !player || !isConnected(player),
        isMe: !this.isViewer && p.playerId === this.myConnectionId,
        groups: groupPlate(p.tableau ?? [])
      };
    }) : [];

    this.chrome.publish({
      status: this.status,
      progress: game && !game.isGameOver
        ? `Round ${game.round} of ${TOTAL_ROUNDS}${this.drafting && this.plate ? ` · Plate ${this.plate} of ${game.handSize}` : ''}`
        : '',
      ended: !!game?.isGameOver,
      scores: game ? this.table.map(s => ({
        id: s.playerId,
        name: s.playerName,
        score: s.totalScore,
        active: this.drafting && !s.hasSelected,
        isMe: s.isMe
      })) : null
    });
    if (game) this.react(game);
  }

  /** A little buzz when a fresh hand arrives, but never on a refresh. */
  private react(game: SushiTrainState): void {
    const turn = `${game.round}:${game.isRoundOver}:${this.myHand.length}`;
    const changed = this.lastTurn !== null && this.lastTurn !== turn;
    this.lastTurn = turn;
    if (changed && !this.isViewer && this.canPick && !this.me?.hasSelected) this.vibrate(40);
  }

  info(type: string): DishInfo { return dish(type); }
  rollsOf(card: SushiCard): number[] { return Array.from({ length: dish(card.type).rolls ?? 0 }); }
  isPicked(card: SushiCard): boolean { return this.me?.selectedCardId === card.id || this.me?.selectedCardId2 === card.id; }
  /** Nigiri in your hand would land on your Wasabi. */
  isBoosted(card: SushiCard): boolean { return card.type.startsWith('Nigiri') && this.myWasabi > 0; }

  cardLabel(card: SushiCard): string {
    const info = dish(card.type);
    const parts = [info.rolls ? `${info.name}, ${info.rolls} ${info.rolls === 1 ? 'roll' : 'rolls'}` : info.name, info.hint];
    if (this.isBoosted(card)) parts.push('tripled by your Wasabi');
    if (this.isPicked(card)) parts.push('picked');
    return parts.join(', ');
  }

  groupLabel(group: PlateGroup): string {
    const info = dish(group.type);
    if (group.type === 'Maki1') return `Maki, ${group.rolls} ${group.rolls === 1 ? 'roll' : 'rolls'}`;
    return group.count > 1 ? `${info.name} x${group.count}` : info.name;
  }

  seatStatus(seat: Seat): string {
    if (!this.drafting) return '';
    if (seat.hasSelected) return 'Picked';
    if (seat.away) return 'Away';
    return seat.isUsingChopsticks ? 'Using chopsticks' : 'Thinking';
  }

  trackSeat = (_: number, seat: Seat) => seat.playerId;
  trackCard = (_: number, card: SushiCard) => card.id;

  // ---- Actions ----

  pick(card: SushiCard): Promise<void> {
    if (!this.canPick) return Promise.resolve();
    if (this.me?.hasSelected && !this.me.isUsingChopsticks && this.isPicked(card)) return Promise.resolve();
    return this.send('SUBMIT_SELECTION', { cardId: card.id });
  }

  toggleChopsticks(): Promise<void> {
    if (!this.canUseChopsticks && !this.me?.isUsingChopsticks) return Promise.resolve();
    return this.send('TOGGLE_CHOPSTICKS', {});
  }

  playForAway(): Promise<void> { return this.canPlayForAway ? this.send('PICK_FOR_AWAY', {}) : Promise.resolve(); }
  nextRound(): Promise<void> { return this.canStartNextRound ? this.send('NEXT_ROUND', {}) : Promise.resolve(); }

  private async send(type: string, payload: object): Promise<void> {
    if (this.sending) return;
    this.sending = true;
    this.changeDetector.markForCheck();
    try {
      await this.signalR.submitGameAction(type, payload);
    } catch {
      // The server ignores moves that came too late; the next update shows what really happened.
    } finally {
      this.sending = false;
      this.changeDetector.markForCheck();
    }
  }

  private vibrate(pattern: number | number[]): void {
    try {
      globalThis.navigator?.vibrate?.(pattern);
    } catch {
      // Not every phone can buzz.
    }
  }
}
