import { ChangeDetectionStrategy, ChangeDetectorRef, Component, Input, OnChanges, OnDestroy, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { PictureBingoRulesComponent } from '../picture-bingo-rules/picture-bingo-rules.component';
import {
  BINGO_SHAPES, BingoPacer, PeekTracker, PictureBingoCard, PictureBingoState, REVEAL_MS,
  bingoEntries, bingoProgress, bingoStatus, displayName, picture
} from '../picture-bingo.models';

/** Picture Bingo's Hand: my own card of pictures, big enough for small fingers, with the call peeking in at the top. */
@Component({
  selector: 'app-picture-bingo-hand',
  standalone: true,
  imports: [FormsModule, PictureBingoRulesComponent],
  templateUrl: './picture-bingo-hand.component.html',
  styleUrl: './picture-bingo-hand.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class PictureBingoHandComponent implements OnInit, OnChanges, OnDestroy {
  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  /** Platform-standard inputs — passed in via GameRoomComponent's gameInputs. */
  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  protected readonly picture = picture;
  protected readonly revealMs = REVEAL_MS;
  protected peekDelayMs = 0;
  /** True while the card rests after a tap on a picture that has not been called. */
  resting = false;
  editingBuddy = false;
  buddyDraft = '';
  error = '';
  private pending = new Set<number>();
  private askedToJoin = false;
  private readonly pacer = new BingoPacer();
  private readonly peek = new PeekTracker();
  private timer?: ReturnType<typeof setInterval>;

  get state(): PictureBingoState | null {
    return (this.room?.gameData as PictureBingoState) ?? null;
  }

  get card(): PictureBingoCard | null {
    return this.state?.cards?.[this.myConnectionId] ?? null;
  }

  get shape() {
    return BINGO_SHAPES[this.state?.shape ?? 'Line'] ?? BINGO_SHAPES.Line;
  }

  get hasTable(): boolean { return !!this.room?.players?.some(p => p.isScreen); }

  get canMark(): boolean {
    const state = this.state;
    if (!state || !this.card || this.room?.state !== 'Playing' || this.room.isPaused || this.resting) return false;
    if (state.phase === 'Calling') return true;
    // Just after a bingo, a card that finishes on the same call still counts.
    return state.phase === 'RoundOver' && !state.roundWinnerIds.includes(this.myConnectionId) &&
      Date.now() <= Date.parse(state.tieGraceUntil);
  }

  get iWonRound(): boolean {
    return !!this.state?.roundWinnerIds.includes(this.myConnectionId);
  }

  get winners(): string {
    const state = this.state;
    if (!state) return '';
    const ids = state.phase === 'GameOver' ? state.winnerIds : state.roundWinnerIds;
    return ids.map(id => id === this.myConnectionId ? 'You' : displayName(state.cards[id])).join(' and ');
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
    this.timer = setInterval(() => this.tick(), 250);
  }

  ngOnChanges(): void {
    const state = this.state;
    this.peekDelayMs = -this.peek.elapsed(state);
    for (const index of this.pending) if (this.card?.marked[index]) this.pending.delete(index);
    this.chrome.publish({
      status: bingoStatus(state, this.myConnectionId),
      progress: bingoProgress(state),
      scores: bingoEntries(state, this.myConnectionId),
      ended: state?.phase === 'GameOver'
    });
    // Someone who arrives after the deal gets a card of their own.
    if (state && !this.card && !this.askedToJoin && this.room?.state === 'Playing' && state.phase !== 'GameOver') {
      this.askedToJoin = true;
      this.signalR.sendGameAction('JOIN', {});
    }
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  tick(now = Date.now()): void {
    const resting = !!this.card && now < Date.parse(this.card.oopsUntil);
    if (resting !== this.resting) {
      this.resting = resting;
      this.changeDetector.markForCheck();
    }
    // With no Table in the room, one phone keeps the calls coming.
    if (!BingoPacer.isPacer(this.room, this.myConnectionId, false)) return;
    const request = this.pacer.next(this.room, now);
    if (request) this.signalR.sendGameAction(request.type, request.payload);
  }

  isCalled(id: string): boolean {
    return !!this.state?.calls.includes(id);
  }

  isMarked(index: number): boolean {
    return !!this.card?.marked[index] || this.pending.has(index);
  }

  async mark(index: number): Promise<void> {
    if (!this.canMark || this.isMarked(index)) return;
    const card = this.card!;
    const called = this.isCalled(card.pictures[index]);
    // Show a right tap at once; the server has the final say.
    if (called || card.wildMarks > 0) this.pending.add(index);
    this.error = '';
    try {
      await this.signalR.submitGameAction('MARK', { index });
    } catch {
      this.pending.delete(index);
      this.error = 'That tap did not reach the game. Check your connection and try again.';
    } finally {
      this.changeDetector.markForCheck();
    }
  }

  editBuddy(): void {
    this.buddyDraft = this.card?.buddyName ?? '';
    this.editingBuddy = true;
  }

  saveBuddy(): void {
    this.editingBuddy = false;
    this.signalR.sendGameAction('SET_BUDDY', { name: this.buddyDraft.trim() });
  }

  removeBuddy(): void {
    this.editingBuddy = false;
    this.buddyDraft = '';
    this.signalR.sendGameAction('SET_BUDDY', { name: '' });
  }

  join(): void {
    this.signalR.sendGameAction('JOIN', {});
  }

  squareLabel(index: number): string {
    const id = this.card?.pictures[index] ?? '';
    return `${picture(id).name}${this.isMarked(index) ? ', marked' : ''}`;
  }
}
