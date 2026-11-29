import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, inject, Input, NgZone, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Room, SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';
import { HotPotatoState, Seat, seatsFor } from './hot-potato.models';
import { PotatoSounds } from './potato-sounds';

/**
 * Hot Potato on both devices. A Table shows everyone around a circle and the potato flying between them.
 * A Hand is one giant button while you hold the potato, and a calm "watch out" screen while you don't.
 * Pictures, colours and sounds carry the game, so players who can't read yet can play.
 */
@Component({
  selector: 'app-hot-potato',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './hot-potato.component.html',
  styleUrl: './hot-potato.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class HotPotatoComponent implements OnInit, OnChanges {
  /** How often the clock-keepers nudge the server, which pops the potato on time. */
  static readonly TICK_MS = 1000;
  /** Everyone else nudges this many times less often, so the game keeps going if the clock-keepers drop out. */
  static readonly BACKUP_TICK_EVERY = 4;

  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly zone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  readonly sounds = new PotatoSounds();
  readonly starSlots = (count: number): number[] => Array.from({ length: Math.min(count, 10) }, (_, i) => i);
  tossing = false;
  seats: Seat[] = [];
  private tickCount = 0;
  private lastTossId: number | null = null;
  private lastPhase: string | null = null;

  get state(): HotPotatoState | null { return this.room?.gameData as HotPotatoState ?? null; }
  get isViewer(): boolean { return this.isScreen || this.isTable; }
  get isPlaying(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get holdingIt(): boolean {
    return !this.isViewer && this.isPlaying && this.state?.phase === 'Passing' && this.state?.holderId === this.myConnectionId;
  }
  get holderSeat(): Seat | undefined { return this.seats.find(s => s.id === this.state?.holderId); }
  get poppedSeat(): Seat | undefined { return this.seats.find(s => s.id === this.state?.poppedOnId); }
  get mySeat(): Seat | undefined { return this.seats.find(s => s.id === this.myConnectionId); }
  get poppedOnMe(): boolean { return !!this.myConnectionId && this.state?.poppedOnId === this.myConnectionId; }
  get winners(): Seat[] { return this.seats.filter(s => this.state?.winnerIds.includes(s.id)); }
  /** Where the potato sits on the Table: on its holder, or in the middle between potatoes. */
  get potatoSpot(): { x: number; y: number } {
    const game = this.state;
    let seat: Seat | undefined;
    if (game?.phase === 'Passing') seat = this.holderSeat;
    else if (game?.phase === 'Popped' || game?.phase === 'GameOver') seat = this.poppedSeat;
    return seat ? { x: seat.x, y: seat.y } : { x: 50, y: 50 };
  }

  get status(): string {
    const game = this.state;
    if (!game) return '';
    switch (game.phase) {
      case 'Ready': return 'Get ready!';
      case 'Passing':
        if (this.holdingIt) return 'You have the potato! Tap!';
        return this.holderSeat ? `${this.holderSeat.name} has the potato` : 'Pass the potato!';
      case 'Popped': return this.poppedOnMe ? 'Splat! It popped on you' : `Pop! It popped on ${this.poppedSeat?.name ?? 'someone'}`;
      case 'GameOver': {
        const names = this.winners.map(w => w.name);
        if (names.length === 0) return 'Game over';
        return names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names.at(-1)} win` : `${names[0]} wins`;
      }
      default: return '';
    }
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
    // The clock runs outside Angular: a tick only sends a nudge, and the server's answer redraws the screen.
    const timer = this.zone.runOutsideAngular(() => setInterval(() => this.tick(), HotPotatoComponent.TICK_MS));
    this.destroyRef.onDestroy(() => {
      clearInterval(timer);
      this.sounds.close();
    });
  }

  ngOnChanges(): void {
    const game = this.state;
    this.seats = game ? seatsFor(game) : [];
    this.chrome.publish({
      status: this.status,
      progress: game && game.phase !== 'GameOver' ? `Potato ${game.potatoNumber} of ${game.totalPotatoes}` : '',
      ended: game?.phase === 'GameOver',
      scores: game ? this.seats.map(s => ({ id: s.id, name: s.name, score: s.stars, active: game.phase === 'Passing' && s.id === game.holderId, isMe: s.id === this.myConnectionId })) : null
    });
    if (game) this.react(game);
  }

  /** Buzz and play a sound when something happens, but never replay it after a refresh. */
  private react(game: HotPotatoState): void {
    const firstLook = this.lastTossId === null;
    const caught = !firstLook && game.tossId !== this.lastTossId && game.holderId === this.myConnectionId && !this.isViewer;
    const popped = !firstLook && this.lastPhase !== game.phase && (game.phase === 'Popped' || game.phase === 'GameOver') && this.lastPhase === 'Passing';
    this.lastTossId = game.tossId;
    this.lastPhase = game.phase;
    if (caught) {
      this.sounds.catch();
      this.vibrate(60);
    }
    if (popped) {
      // Phones stay quiet unless it popped on them, so the Table's bang is the one everyone hears.
      if (this.isViewer || this.poppedOnMe || !this.room.players?.some(p => p.isScreen)) this.sounds.pop();
      if (this.poppedOnMe) this.vibrate([120, 60, 240]);
    }
  }

  /** Every second: nudge the server so it can pop the potato or start the next one on time. */
  tick(): void {
    const game = this.state;
    if (!game || this.room?.state !== 'Playing' || game.phase === 'GameOver') return;
    this.tickCount++;
    const clockKeeper = this.isViewer || this.isHost || game.holderId === this.myConnectionId;
    if (!clockKeeper && this.tickCount % HotPotatoComponent.BACKUP_TICK_EVERY !== 0) return;
    // Sent while paused too: the server uses it to stop the fuse burning during the pause.
    this.signalR.submitGameAction('TICK', {}).catch(() => undefined);
    if (game.phase === 'Passing' && !this.room.isPaused && (this.isViewer || this.holdingIt)) this.sounds.tick(game.heat);
  }

  /** The whole Hand is the button while you hold the potato. */
  async toss(): Promise<void> {
    this.sounds.unlock();
    if (!this.holdingIt || this.tossing) return;
    this.tossing = true;
    this.sounds.toss();
    this.changeDetector.markForCheck();
    try {
      await this.signalR.submitGameAction('TOSS', {});
    } catch {
      // A toss can arrive just after the pop; the screen already shows what happened.
    } finally {
      this.tossing = false;
      this.changeDetector.markForCheck();
    }
  }

  toggleMute(): void {
    this.sounds.toggleMute();
    this.sounds.unlock();
    this.changeDetector.markForCheck();
  }

  private vibrate(pattern: number | number[]): void {
    try {
      globalThis.navigator?.vibrate?.(pattern);
    } catch {
      // Not every phone can buzz.
    }
  }
}
