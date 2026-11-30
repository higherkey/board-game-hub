import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, inject, Input, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Room, SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';
import { cardColor, FINAL_LEVEL, GreatMindsState, listNames, MindSeat, REWARD_LEVELS, seatsFor } from './great-minds.models';

/**
 * Great Minds on both devices. The Table shows the stack, the team's lives and Syncs, and how high each
 * player is lifting their card. A Hand holds your cards: lift the lowest one up and let go to play it.
 * Nobody talks; the only signal is time, and how long everyone waits.
 */
@Component({
  selector: 'app-great-minds',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './great-minds.component.html',
  styleUrl: './great-minds.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class GreatMindsComponent implements OnInit, OnChanges {
  /** How far, in pixels, a card is lifted before letting go plays it. */
  static readonly LIFT_TO_PLAY = 160;
  /** How long a moment (a play, a miss, a Sync) stays lit on screen. */
  static readonly FLASH_MS = 1400;

  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  readonly finalLevel = FINAL_LEVEL;
  readonly cardColor = cardColor;
  readonly slots = (count: number): number[] => Array.from({ length: Math.max(0, Math.min(count, 12)) }, (_, i) => i);

  seats: MindSeat[] = [];
  /** How high each player is lifting their card right now, from 0 to 1. */
  presence: Record<string, number> = {};
  /** The moment being animated: 'Played', 'Miss', 'Synced' and so on. */
  flash = '';
  lift = 0;
  sending = false;

  private lastMomentId: number | null = null;
  private flashTimer: ReturnType<typeof setTimeout> | null = null;
  private dragStartY: number | null = null;
  private lastPresenceSent = 0;

  get state(): GreatMindsState | null { return (this.room?.gameData as GreatMindsState) ?? null; }
  get isViewer(): boolean { return this.isScreen || this.isTable; }
  get isLive(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get seated(): boolean { return !this.isViewer && !!this.state?.playerOrder.includes(this.myConnectionId); }
  get myHand(): number[] { return this.state?.playerHands[this.myConnectionId] ?? []; }
  get lowest(): number | null { return this.myHand.length ? this.myHand[0] : null; }
  get iAmReady(): boolean { return !!this.state?.readyIds.includes(this.myConnectionId); }
  get proposal() { return this.state?.syncProposal ?? null; }
  get iProposed(): boolean { return this.proposal?.proposedBy === this.myConnectionId; }
  get iAgreed(): boolean { return !!this.proposal?.agreed.includes(this.myConnectionId); }
  get canPlay(): boolean {
    return this.isLive && this.seated && this.state?.phase === 'Playing' && !this.proposal && this.lowest !== null && !this.sending;
  }
  get canProposeSync(): boolean {
    return this.isLive && this.seated && this.state?.phase === 'Playing' && !this.proposal && (this.state?.syncTokens ?? 0) > 0 && this.myHand.length > 0;
  }
  get notReady(): MindSeat[] { return this.seats.filter(s => !s.ready); }
  get waitingFor(): string { return listNames(this.notReady.map(s => this.nameOf(s.id))); }
  get cardsLeft(): number { return this.seats.reduce((sum, s) => sum + s.cardsLeft, 0); }
  get nextReward(): number | null { return REWARD_LEVELS.find(l => l >= (this.state?.currentLevel ?? 1)) ?? null; }

  /** The cards a miss cost the team, as "Sam's 12 and 30". */
  get missLine(): string {
    const miss = this.state?.lastMiss;
    if (!miss) return '';
    const lost = Object.entries(miss.discarded).map(([id, cards]) => `${this.possessive(id)} ${listNames(cards.map(String))}`);
    return `${this.nameOf(miss.playedBy)} played ${miss.playedCard}, but ${listNames(lost)} ${this.lostCount(miss.discarded) === 1 ? 'was' : 'were'} lower.`;
  }

  /** The cards the last Sync laid face up, lowest first. */
  get syncCards(): { name: string; card: number }[] {
    const laid = this.state?.lastSync;
    if (!laid) return [];
    return Object.entries(laid).map(([id, card]) => ({ name: this.nameOf(id), card })).sort((a, b) => a.card - b.card);
  }

  get status(): string {
    const game = this.state;
    if (!game) return '';
    switch (game.phase) {
      case 'Focus':
        if (this.seated && !this.iAmReady) return 'Get focused, then tap Ready';
        return this.notReady.length ? `Waiting for ${this.waitingFor}` : 'Starting…';
      case 'Playing':
        if (this.proposal) return this.seated && !this.iAgreed ? `${this.nameOf(this.proposal.proposedBy)} wants to Sync` : 'Waiting for everyone to agree to Sync';
        if (this.seated && this.myHand.length === 0) return 'Your hand is empty. Stay quiet!';
        return 'Play in order. No talking!';
      case 'GameOver':
        return game.won ? 'You cleared every level!' : `Out of lives after level ${game.levelsCleared}`;
      default:
        return '';
    }
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
    const events = this.signalR.gameEvents$.subscribe(event => {
      if (event?.type !== 'GM_PRESENCE') return;
      const { connectionId, value } = event.payload ?? {};
      if (typeof connectionId !== 'string' || connectionId === this.myConnectionId || typeof value !== 'number') return;
      this.presence = { ...this.presence, [connectionId]: value };
      this.changeDetector.markForCheck();
    });
    this.destroyRef.onDestroy(() => {
      events.unsubscribe();
      if (this.flashTimer) clearTimeout(this.flashTimer);
    });
  }

  ngOnChanges(): void {
    const game = this.state;
    this.seats = game ? seatsFor(game, this.myConnectionId) : [];
    this.chrome.publish({
      status: this.status,
      progress: game && game.phase !== 'GameOver' ? `Level ${game.currentLevel} of ${FINAL_LEVEL}` : '',
      ended: game?.phase === 'GameOver',
      scores: null
    });
    if (game) this.react(game);
  }

  /** Light up and buzz for what just happened, but never replay it after a refresh. */
  private react(game: GreatMindsState): void {
    const firstLook = this.lastMomentId === null;
    const isNew = !firstLook && game.momentId !== this.lastMomentId;
    this.lastMomentId = game.momentId;
    if (game.phase !== 'Playing') {
      this.presence = {};
      this.resetLift();
    }
    if (!isNew) return;
    this.flash = game.lastMoment;
    if (this.flashTimer) clearTimeout(this.flashTimer);
    this.flashTimer = setTimeout(() => {
      this.flash = '';
      this.changeDetector.markForCheck();
    }, GreatMindsComponent.FLASH_MS);
    if (this.isViewer) return;
    if (game.lastMoment === 'Played' && game.lastMomentBy === this.myConnectionId) this.vibrate(40);
    if (game.lastMoment === 'Miss' || game.lastMoment === 'Lost') this.vibrate([150, 80, 150]);
    if (game.lastMoment === 'SyncProposed' && !this.iProposed) this.vibrate([30, 60, 30]);
  }

  nameOf(id: string): string {
    if (id === this.myConnectionId && !this.isViewer) return 'You';
    return this.state?.names[id] ?? 'Someone';
  }

  /** "your" on your own Hand, "Ada's" everywhere else. */
  possessive(id: string): string {
    if (id === this.myConnectionId && !this.isViewer) return 'your';
    return `${this.state?.names[id] ?? 'Someone'}'s`;
  }

  presenceOf(id: string): number { return this.presence[id] ?? 0; }

  // --- Lifting the card: pointer events cover touch, pen and mouse alike. ---

  onLiftStart(event: PointerEvent): void {
    if (!this.canPlay) return;
    this.dragStartY = event.clientY;
    (event.target as Element | null)?.setPointerCapture?.(event.pointerId);
  }

  onLiftMove(event: PointerEvent): void {
    if (this.dragStartY === null) return;
    const lifted = Math.max(0, this.dragStartY - event.clientY);
    this.lift = Math.min(1, lifted / GreatMindsComponent.LIFT_TO_PLAY);
    this.sendPresence(this.lift);
  }

  onLiftEnd(): void {
    if (this.dragStartY === null) return;
    const play = this.lift >= 1;
    this.dragStartY = null;
    if (play) void this.playLowest();
    else this.resetLift();
  }

  /** Keyboard players press Enter or Space on the card. A mouse or finger tap alone never plays, so nobody plays by accident. */
  onCardClick(event: MouseEvent): void {
    if (event.detail === 0) void this.playLowest();
  }

  async playLowest(): Promise<void> {
    const card = this.lowest;
    if (!this.canPlay || card === null) {
      this.resetLift();
      return;
    }
    this.sending = true;
    this.changeDetector.markForCheck();
    try {
      await this.signalR.submitGameAction('PLAY_CARD', { cardValue: card });
    } catch {
      // A play can land just after a miss or a Sync; the next update shows what happened.
    } finally {
      this.sending = false;
      this.resetLift();
      this.changeDetector.markForCheck();
    }
  }

  ready(): Promise<void> { return this.send('READY'); }
  proposeSync(): Promise<void> { return this.send('PROPOSE_SYNC'); }
  agreeSync(): Promise<void> { return this.send('AGREE_SYNC'); }
  declineSync(): Promise<void> { return this.send('DECLINE_SYNC'); }

  private async send(type: string): Promise<void> {
    if (this.sending || !this.isLive) return;
    this.sending = true;
    try {
      await this.signalR.submitGameAction(type, {});
    } catch {
      // The server ignores an action that no longer fits the game; the next update shows why.
    } finally {
      this.sending = false;
      this.changeDetector.markForCheck();
    }
  }

  private resetLift(): void {
    this.dragStartY = null;
    if (this.lift === 0 && this.lastPresenceSent === 0) return;
    this.lift = 0;
    this.sendPresence(0);
  }

  /** Others see your lift on the Table. Only meaningful steps are sent, so a slow lift is a few messages. */
  private sendPresence(value: number): void {
    const rounded = Math.round(value * 10) / 10;
    if (rounded === this.lastPresenceSent) return;
    this.lastPresenceSent = rounded;
    this.signalR.sendGreatMindsPresence(rounded);
  }

  private lostCount(discarded: Record<string, number[]>): number {
    return Object.values(discarded).reduce((sum, cards) => sum + cards.length, 0);
  }

  private vibrate(pattern: number | number[]): void {
    try {
      globalThis.navigator?.vibrate?.(pattern);
    } catch {
      // Not every phone can buzz.
    }
  }
}
