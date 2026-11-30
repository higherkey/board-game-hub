import {
  AfterViewInit, ChangeDetectionStrategy, ChangeDetectorRef, Component, ElementRef, Input, NgZone, OnChanges, OnDestroy,
  OnInit, Optional, TemplateRef, ViewChild
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService, getRoomResultPhase } from '../../../../services/signalr.service';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { DeepfakeRulesComponent } from '../deepfake-rules/deepfake-rules.component';
import {
  CANVAS_ASPECT, DeepfakeState, DeepfakeStroke, Point, addPoint, isConnected, outcomeHeadline, pathToPoints,
  playerName, pointsToPath, voteTally
} from '../deepfake.models';

/** How long the replay waits between strokes on the results screen. */
const REPLAY_MS = 450;
/** The secret card hides itself after this long, so nobody reads it over your shoulder. */
const PEEK_MS = 5000;

/**
 * Deepfake: one component for both devices, chosen by isScreen.
 * The Table shows the big shared picture, the category and the reveal. Each Hand shows its secret card,
 * draws its line on its turn, votes and, as the caught AI, guesses the word. With no Table, every Hand shows the picture.
 */
@Component({
  selector: 'app-deepfake-game',
  standalone: true,
  imports: [FormsModule, DeepfakeRulesComponent],
  templateUrl: './deepfake-game.component.html',
  styleUrl: './deepfake-game.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class DeepfakeGameComponent implements OnInit, OnChanges, AfterViewInit, OnDestroy {
  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isCreator = false;
  @Input() isHand = true;
  @Input() isScreen = false;
  @Input() isTable = false;

  @ViewChild('rules', { static: true }) private readonly rules?: TemplateRef<unknown>;
  private canvasRef?: ElementRef<HTMLCanvasElement>;
  /** The canvas only exists once there is a game to show, so set it up whenever it appears. */
  @ViewChild('canvas') set canvas(ref: ElementRef<HTMLCanvasElement> | undefined) {
    if (ref?.nativeElement === this.canvasRef?.nativeElement) return;
    this.resizeObserver?.disconnect();
    this.canvasRef = ref;
    this.ctx = ref?.nativeElement.getContext('2d');
    if (ref && typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(() => this.resize());
      this.resizeObserver.observe(ref.nativeElement);
    }
    this.resize();
  }

  /** My line in progress or waiting to be sent. */
  draft: Point[] = [];
  private drawing = false;
  sending = false;
  peeking = false;
  aiGuess = '';
  guessSent = false;
  /** How many strokes the results replay has shown, or null when not replaying. */
  replayCount: number | null = null;

  private ctx?: CanvasRenderingContext2D | null;
  private resizeObserver?: ResizeObserver;
  private replayTimer?: ReturnType<typeof setInterval>;
  private peekTimer?: ReturnType<typeof setTimeout>;
  private lastPhase?: string;
  private lastStrokeCount = -1;
  private lastRoundKey = '';

  constructor(
    private readonly signalR: SignalRService,
    @Optional() private readonly chrome?: GameChromeService,
    @Optional() private readonly cdr?: ChangeDetectorRef,
    @Optional() private readonly zone?: NgZone
  ) { }

  // ---- State helpers ----

  get state(): DeepfakeState | null { return (this.room?.gameData as DeepfakeState) ?? null; }
  get myId(): string { return this.myConnectionId || this.signalR.getConnectionId?.() || ''; }
  get seated(): boolean { return !this.isScreen && !!this.state?.playerOrder?.includes(this.myId); }
  get amIAi(): boolean { return this.seated && this.state?.aiConnectionId === this.myId; }
  get isMyTurn(): boolean {
    const s = this.state;
    return this.seated && s?.phase === 'Drawing' && s.currentDrawerId === this.myId && this.playing;
  }
  get playing(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get myColor(): string { return this.state?.colors?.[this.myId] ?? '#222'; }
  get drawerName(): string { return this.name(this.state?.currentDrawerId ?? ''); }
  get aiName(): string { return this.name(this.state?.aiConnectionId ?? ''); }
  get lapText(): string {
    const s = this.state;
    return s ? `Lap ${Math.min(s.lap + 1, s.totalRounds)} of ${s.totalRounds}` : '';
  }
  get myVote(): string { return this.state?.votes?.[this.myId] ?? ''; }
  get votesIn(): number { return this.state?.votedIds?.length ?? Object.values(this.state?.votes ?? {}).filter(Boolean).length; }
  get suspects(): string[] { return (this.state?.playerOrder ?? []).filter(id => id !== this.myId); }
  get tally() { return this.state ? voteTally(this.state) : []; }
  get headline(): string { return this.state ? outcomeHeadline(this.state, this.aiName) : ''; }
  get artistsWon(): boolean { return this.state?.outcome === 'Caught'; }
  get isGameOver(): boolean { return getRoomResultPhase(this.room) === 'GameOver'; }

  /** The host's phone or the Table can move past someone who dropped out. */
  get canSkip(): boolean {
    const s = this.state;
    if (!s || !this.playing || !(this.isScreen || this.isHost)) return false;
    switch (s.phase) {
      case 'Drawing': return !!s.currentDrawerId && !isConnected(this.room, s.currentDrawerId);
      case 'Voting': return this.votesIn > 0 && s.playerOrder.every(id => this.hasVoted(id) || !isConnected(this.room, id));
      case 'Guessing': return !isConnected(this.room, s.aiConnectionId);
      default: return false;
    }
  }

  get skipLabel(): string {
    switch (this.state?.phase) {
      case 'Drawing': return `Skip ${this.drawerName}'s turn`;
      case 'Voting': return 'Count the votes';
      default: return 'Skip the guess';
    }
  }

  get status(): string {
    const s = this.state;
    if (!s) return 'Sharpening pencils…';
    switch (s.phase) {
      case 'Drawing': return this.isMyTurn ? 'Your turn: draw one line' : `${this.drawerName} is drawing`;
      case 'Voting': return this.seated && !this.myVote ? 'Who is the AI?' : `Votes: ${this.votesIn} of ${s.playerOrder.length}`;
      case 'Guessing': return this.amIAi ? 'Caught! Guess the word' : `${this.aiName} was caught and is guessing`;
      default: return this.headline;
    }
  }

  name(id: string): string { return id === this.myId && !this.isScreen ? 'You' : playerName(this.state, this.room, id); }
  realName(id: string): string { return playerName(this.state, this.room, id); }
  color(id: string): string { return this.state?.colors?.[id] ?? '#888'; }
  votesFor(id: string): number { return Object.values(this.state?.votes ?? {}).filter(v => v === id).length; }
  hasVoted(id: string): boolean { return this.state?.votedIds?.includes(id) ?? !!this.state?.votes?.[id]; }
  points(id: string): number { return this.state?.roundPoints?.[id] ?? 0; }
  connected(id: string): boolean { return isConnected(this.room, id); }

  // ---- Lifecycle ----

  ngOnInit(): void {
    if (this.rules) this.chrome?.rules.set(this.rules);
  }

  ngOnChanges(): void {
    const s = this.state;
    const roundKey = `${this.room?.roundNumber ?? 0}:${s?.aiConnectionId ?? ''}:${s?.prompt ?? ''}`;
    if (roundKey !== this.lastRoundKey) {
      this.lastRoundKey = roundKey;
      this.aiGuess = '';
      this.guessSent = false;
      this.draft = [];
      this.stopReplay();
    }
    if (!this.isMyTurn && !this.drawing) this.draft = [];
    const strokes = s?.strokes?.length ?? 0;
    if (strokes !== this.lastStrokeCount) this.sending = false;
    if (s?.phase === 'Results' && this.lastPhase && this.lastPhase !== 'Results') this.replay();
    this.lastPhase = s?.phase;
    this.lastStrokeCount = strokes;
    this.publish();
    this.redraw();
  }

  ngAfterViewInit(): void {
    this.resize();
  }

  ngOnDestroy(): void {
    this.resizeObserver?.disconnect();
    this.stopReplay();
    if (this.peekTimer) clearTimeout(this.peekTimer);
  }

  private publish(): void {
    const s = this.state;
    if (!this.chrome || !s) return;
    const scores: TableauEntry[] = (this.room?.players ?? []).filter(p => !p.isScreen).map(p => ({
      id: p.connectionId, name: p.name, score: p.score, active: p.connectionId === s.currentDrawerId, isMe: p.connectionId === this.myId
    }));
    this.chrome.publish({
      status: this.status,
      progress: s.phase === 'Drawing' ? this.lapText : '',
      scores
    });
  }

  // ---- Secret card ----

  togglePeek(): void {
    this.peeking = !this.peeking;
    if (this.peekTimer) clearTimeout(this.peekTimer);
    if (this.peeking) {
      this.peekTimer = setTimeout(() => {
        this.peeking = false;
        this.cdr?.markForCheck();
      }, PEEK_MS);
    }
  }

  // ---- Drawing ----

  onPointerDown(event: PointerEvent): void {
    if (!this.isMyTurn || this.sending || this.draft.length > 0) return;
    event.preventDefault();
    (event.target as Element).setPointerCapture?.(event.pointerId);
    this.drawing = true;
    this.draft = [];
    addPoint(this.draft, this.toPoint(event));
    this.redraw();
  }

  onPointerMove(event: PointerEvent): void {
    if (!this.drawing) return;
    event.preventDefault();
    if (addPoint(this.draft, this.toPoint(event))) this.redraw();
  }

  onPointerUp(): void {
    if (!this.drawing) return;
    this.drawing = false;
    // A tap is too short to count: let the artist try again.
    if (this.draft.length < 2) this.draft = [];
    this.redraw();
  }

  redo(): void {
    this.draft = [];
    this.redraw();
  }

  sendLine(): void {
    if (!this.isMyTurn || this.draft.length < 2 || this.sending) return;
    this.sending = true;
    this.signalR.sendGameAction('SUBMIT_STROKE', { pathData: pointsToPath(this.draft) });
    this.draft = [];
  }

  private toPoint(event: PointerEvent): Point {
    const rect = this.canvasRef!.nativeElement.getBoundingClientRect();
    return {
      x: rect.width ? (event.clientX - rect.left) / rect.width : 0,
      y: rect.height ? (event.clientY - rect.top) / rect.height : 0
    };
  }

  // ---- Voting and guessing ----

  vote(id: string): void {
    if (!this.seated || !this.playing || this.state?.phase !== 'Voting' || id === this.myId) return;
    this.signalR.sendGameAction('SUBMIT_VOTE', { accusedId: id });
  }

  submitGuess(): void {
    const guess = this.aiGuess.trim();
    if (!this.amIAi || !this.playing || this.state?.phase !== 'Guessing' || !guess || this.guessSent) return;
    this.guessSent = true;
    this.signalR.sendGameAction('SUBMIT_AI_GUESS', { guess });
  }

  skip(): void {
    if (this.canSkip) this.signalR.sendGameAction('SKIP', {});
  }

  handleNextRound(): void {
    void (this.isGameOver ? this.signalR.playAgain() : this.signalR.nextRound());
  }

  // ---- Replay ----

  replay(): void {
    const total = this.state?.strokes?.length ?? 0;
    this.stopReplay();
    if (total === 0) return;
    this.replayCount = 0;
    const tick = () => {
      this.replayCount = (this.replayCount ?? 0) + 1;
      if (this.replayCount >= total) this.stopReplay();
      this.redraw();
      this.cdr?.markForCheck();
    };
    this.replayTimer = setInterval(() => this.zone ? this.zone.run(tick) : tick(), REPLAY_MS);
    this.redraw();
  }

  private stopReplay(): void {
    if (this.replayTimer) clearInterval(this.replayTimer);
    this.replayTimer = undefined;
    this.replayCount = null;
  }

  // ---- Canvas ----

  private resize(): void {
    const canvas = this.canvasRef?.nativeElement;
    if (!canvas) return;
    const ratio = globalThis.devicePixelRatio || 1;
    const width = Math.max(1, Math.round(canvas.clientWidth * ratio));
    const height = Math.max(1, Math.round(width / CANVAS_ASPECT));
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }
    this.redraw();
  }

  private redraw(): void {
    const canvas = this.canvasRef?.nativeElement;
    const ctx = this.ctx;
    if (!canvas || !ctx) return;
    const { width, height } = canvas;
    ctx.clearRect(0, 0, width, height);
    const strokes = this.state?.strokes ?? [];
    const shown = this.replayCount === null ? strokes : strokes.slice(0, this.replayCount);
    const lineWidth = Math.max(2, width / 160);
    for (const stroke of shown) this.drawLine(ctx, pathToPoints(stroke.pathData), stroke.color, lineWidth, width, height);
    if (this.draft.length > 0) this.drawLine(ctx, this.draft, this.myColor, lineWidth, width, height, !this.drawing);
  }

  private drawLine(ctx: CanvasRenderingContext2D, points: Point[], color: string, lineWidth: number,
    width: number, height: number, dashed = false): void {
    if (points.length === 0) return;
    ctx.save();
    ctx.strokeStyle = color;
    ctx.fillStyle = color;
    ctx.lineWidth = lineWidth;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    if (dashed) ctx.setLineDash([lineWidth * 2, lineWidth * 1.5]);
    ctx.beginPath();
    ctx.moveTo(points[0].x * width, points[0].y * height);
    for (const p of points.slice(1)) ctx.lineTo(p.x * width, p.y * height);
    if (points.length === 1) ctx.arc(points[0].x * width, points[0].y * height, lineWidth / 2, 0, Math.PI * 2);
    ctx.stroke();
    ctx.restore();
  }

  /** For tests and the template: the strokes the canvas is showing right now. */
  get visibleStrokes(): DeepfakeStroke[] {
    const strokes = this.state?.strokes ?? [];
    return this.replayCount === null ? strokes : strokes.slice(0, this.replayCount);
  }
}
