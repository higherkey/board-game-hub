import { ChangeDetectionStrategy, Component, Input, OnChanges, OnDestroy, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';
import { PictureBingoRulesComponent } from '../picture-bingo-rules/picture-bingo-rules.component';
import {
  BINGO_SHAPES, BingoPacer, PeekTracker, PictureBingoState, REVEAL_MS,
  bingoEntries, bingoProgress, bingoStatus, displayName, picture
} from '../picture-bingo.models';

/** Picture Bingo's Table: the caller. The picture comes into focus on the TV, with the round's shape and scores beside it. */
@Component({
  selector: 'app-picture-bingo-table',
  standalone: true,
  imports: [TableauRingComponent, PictureBingoRulesComponent],
  templateUrl: './picture-bingo-table.component.html',
  styleUrl: './picture-bingo-table.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class PictureBingoTableComponent implements OnInit, OnChanges, OnDestroy {
  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  /** Platform-standard inputs — passed in via GameRoomComponent's gameInputs. */
  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = true;
  @Input() isTable = true;
  @Input() isHand = false;

  protected readonly picture = picture;
  protected readonly displayName = displayName;
  protected readonly squares = Array.from({ length: 16 }, (_, i) => i);
  protected readonly revealMs = REVEAL_MS;
  /** Where the current picture's reveal starts, as a negative animation delay. */
  protected peekDelayMs = 0;
  private readonly pacer = new BingoPacer();
  private readonly peek = new PeekTracker();
  private timer?: ReturnType<typeof setInterval>;

  get state(): PictureBingoState | null {
    return (this.room?.gameData as PictureBingoState) ?? null;
  }

  get shape() {
    return BINGO_SHAPES[this.state?.shape ?? 'Line'] ?? BINGO_SHAPES.Line;
  }

  get entries(): TableauEntry[] {
    return bingoEntries(this.state, this.myConnectionId);
  }

  /** Called pictures, newest first, after the one on show. */
  get earlierCalls(): string[] {
    return (this.state?.calls ?? []).slice(0, -1).reverse().slice(0, 10);
  }

  get winners(): string {
    const state = this.state;
    if (!state) return '';
    const ids = state.phase === 'GameOver' ? state.winnerIds : state.roundWinnerIds;
    return ids.map(id => displayName(state.cards[id])).join(' and ');
  }

  isShapeCell(index: number): boolean {
    return this.shape.cells.includes(index);
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
    this.timer = setInterval(() => this.tick(), 250);
  }

  ngOnChanges(): void {
    const state = this.state;
    this.peekDelayMs = -this.peek.elapsed(state);
    this.chrome.publish({
      status: bingoStatus(state, this.myConnectionId),
      progress: bingoProgress(state),
      scores: this.entries,
      ended: state?.phase === 'GameOver'
    });
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  /** The Table is the caller: it asks for each call and round when the server's time comes. */
  tick(now = Date.now()): void {
    if (!BingoPacer.isPacer(this.room, this.myConnectionId, true)) return;
    const request = this.pacer.next(this.room, now);
    if (request) this.signalR.sendGameAction(request.type, request.payload);
  }
}
