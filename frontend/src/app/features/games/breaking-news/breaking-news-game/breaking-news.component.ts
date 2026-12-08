import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, ElementRef, inject, Input, NgZone, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { serverNow } from '../../../../shared/server-clock';
import {
  activeSpeedWindow, BroadcastLine, BroadcastSegment, BreakingNewsState, broadcastElapsedMs, broadcastGameElapsedMs, LAUGHS_FOR_BREAKING,
  LOCKED_AHEAD, nameOf, sabotageMeterAt, SPEED_COST, ScriptSlot, scrollPosition, standings, WriterCard, writerCards
} from './breaking-news.models';

/**
 * Breaking News on both devices. One player anchors the news; everyone else secretly fills the blanks of the script.
 * Then the story goes live on an auto-scrolling teleprompter (classic white on black) and writers keep swapping words
 * in the lines the anchor hasn't reached. Laughs score the writers whose words are on air, and two laughs earn a
 * writer one Breaking News interrupt. Everyone votes for the funniest writer, and the desk moves on.
 * The teleprompter's position comes from the room's roundEndTime and the shared server clock, so every screen scrolls in step.
 */
@Component({
  selector: 'app-breaking-news',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './breaking-news.component.html',
  styleUrl: './breaking-news.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class BreakingNewsComponent implements OnInit, OnChanges {
  /** How often the clock-keepers nudge the server, which closes the writing clock on time. */
  static readonly TICK_MS = 1000;
  /** Everyone else nudges this many times less often, so the clock still closes if the clock-keepers drop out. */
  static readonly BACKUP_TICK_EVERY = 4;
  static readonly MAX_WORD = 40;
  static readonly MAX_BULLETIN = 100;

  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly zone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  @ViewChild('track') private readonly track?: ElementRef<HTMLElement>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  readonly maxWord = BreakingNewsComponent.MAX_WORD;
  readonly maxBulletin = BreakingNewsComponent.MAX_BULLETIN;
  /** What I've typed but not sent yet, keyed by story so a new story starts empty. */
  drafts: Record<string, string> = {};
  bulletinDrafts: Record<number, string> = {};
  /** A writer's answer to "did the anchor keep a straight face?", asked before their vote. */
  straightFaceChoice: boolean | null = null;
  busy = false;
  cards: WriterCard[] = [];
  private tickCount = 0;
  private choiceForStory = 0;

  /** The line on the teleprompter right now, from the shared clock (between server updates too). */
  scrollLine = 0;
  /** Seconds of countdown before the first line, or 0 once rolling. */
  countdown = 0;
  /** The word a writer is swapping, and what they've typed. */
  editing: { lineId: number; index: number; was: string } | null = null;
  editText = '';
  breakingDraft: Record<number, string> = {};

  get state(): BreakingNewsState | null { return this.room?.gameData as BreakingNewsState ?? null; }
  get isViewer(): boolean { return this.isScreen || this.isTable; }
  get isPlaying(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get amAnchor(): boolean { return !this.isViewer && !!this.myConnectionId && this.state?.anchorConnectionId === this.myConnectionId; }
  get amWriter(): boolean { return !this.isViewer && !!this.state?.writers.includes(this.myConnectionId); }
  /** The anchor runs the show; the host and the Table can step in so nobody gets stuck. */
  get canDirect(): boolean { return this.amAnchor || this.isHost || this.isViewer; }
  get anchorName(): string { return this.state ? nameOf(this.state, this.state.anchorConnectionId) : ''; }
  get mySlots(): ScriptSlot[] { return this.state?.slots.filter(s => s.ownerId === this.myConnectionId) ?? []; }
  get amDone(): boolean { return !!this.state?.doneWriters.includes(this.myConnectionId); }
  get doneCount(): number { return this.state?.doneWriters.filter(id => this.state!.writers.includes(id)).length ?? 0; }
  get myBulletin(): string { return (this.state?.bulletins[this.myConnectionId] ?? '').trim(); }
  // ---------- Live sabotage ----------

  get editsLeft(): number { return this.state?.editsLeft?.[this.myConnectionId] ?? 0; }
  /** The line being read and the next one are locked, so a word never changes as it's spoken. */
  get firstEditable(): number { return Math.max(this.scrollLine, this.state?.currentLine ?? 0) + LOCKED_AHEAD + 1; }
  /** The upcoming lines a writer can still change, nearest first. */
  get editableLines(): { line: BroadcastLine; index: number }[] {
    const game = this.state;
    if (!game) return [];
    return game.broadcast.map((line, index) => ({ line, index })).filter(l => l.index >= this.firstEditable).slice(0, 5);
  }
  get onAirLine(): BroadcastLine | undefined { return this.state?.broadcast[this.scrollLine]; }

  /** The shared sabotage meter right now, refilled over real time. */
  get meterNow(): number { return this.state ? sabotageMeterAt(this.state, serverNow()) : 0; }
  /** Writers can spend the meter on a speed window while the broadcast is live. */
  get canSpeed(): boolean { return this.amWriter && this.isPlaying && this.countdown === 0 && this.meterNow >= SPEED_COST; }
  /** Technical difficulties show on air while a speed-up window is running. */
  get technicalDifficulties(): boolean {
    const game = this.state;
    if (!game || game.phase !== 'Broadcast' || !this.room?.roundEndTime) return false;
    const gameMs = broadcastGameElapsedMs(game, this.room, serverNow());
    const window = gameMs === null ? null : activeSpeedWindow(game, gameMs);
    return !!window && window.speed > 1;
  }
  get speedCost(): number { return SPEED_COST; }
  speedUp(): void { void this.send('SPEED_UP', {}); }
  slowDown(): void { void this.send('SLOW_DOWN', {}); }
  /** Anyone seated but the anchor can laugh at the line on air, once. */
  get canLaugh(): boolean {
    const game = this.state;
    return this.isPlaying && !this.isViewer && !this.amAnchor && this.countdown === 0 && !!game?.playerOrder.includes(this.myConnectionId)
      && game.phase === 'Broadcast' && !!this.onAirLine && !this.laughed(this.onAirLine);
  }
  laughed(line: BroadcastLine): boolean { return !!this.state?.laughs?.includes(`${line.id}:${this.myConnectionId}`); }
  laughCount(line: BroadcastLine): number { return this.state?.laughs?.filter(l => l.startsWith(`${line.id}:`)).length ?? 0; }
  get myLaughs(): number { return this.state?.laughsEarned?.[this.myConnectionId] ?? 0; }
  readonly laughsForBreaking = LAUGHS_FOR_BREAKING;
  get breakingPlayed(): boolean { return !!this.state?.bulletinsPlayed.includes(this.myConnectionId); }
  get breakingReady(): boolean { return !!this.state?.breakingEarned?.includes(this.myConnectionId) && !this.breakingPlayed; }
  get breakingText(): string { return this.breakingDraft[this.state?.storyNumber ?? 0] ?? this.myBulletin; }
  set breakingText(value: string) { this.breakingDraft[this.state?.storyNumber ?? 0] = value; }

  startEdit(line: BroadcastLine, index: number, segment: BroadcastSegment): void {
    if (this.editsLeft <= 0 || line.id === undefined) return;
    this.editing = { lineId: line.id, index, was: segment.text };
    this.editText = '';
  }

  cancelEdit(): void { this.editing = null; }

  async applyEdit(): Promise<void> {
    const edit = this.editing;
    const text = this.editText.trim();
    if (!edit || !text) return;
    this.editing = null;
    await this.send('EDIT_WORD', { lineId: edit.lineId, index: edit.index, text }, false);
  }

  laugh(): Promise<void> {
    const line = this.onAirLine;
    return line?.id === undefined ? Promise.resolve() : this.send('LAUGH', { lineId: line.id }, false);
  }

  goBreaking(): Promise<void> { return this.send('INTERRUPT', { text: this.breakingText.trim() }); }

  /** Only a key per word that changes when the word does, so an edit replays its animation. */
  segmentKey(segment: BroadcastSegment, index: number): string { return `${index}|${segment.editedBy ?? ''}|${segment.text}`; }

  get myVote(): string | null { return this.state?.votes[this.myConnectionId] ?? null; }
  /** Hands seated this game can vote, as long as there's someone other than themselves to vote for. */
  get canVote(): boolean {
    const game = this.state;
    return !this.isViewer && !!game && game.playerOrder.includes(this.myConnectionId) && game.writers.some(w => w !== this.myConnectionId);
  }
  get votedCount(): number { return Object.values(this.state?.votes ?? {}).filter(v => !!v).length; }
  get board() { return this.state ? standings(this.state) : []; }
  get winnerNames(): string[] { return this.state?.winnerIds.map(id => nameOf(this.state!, id)) ?? []; }

  get status(): string {
    const game = this.state;
    if (!game) return '';
    switch (game.phase) {
      case 'Writing':
        if (this.amAnchor) return 'You are the anchor. No peeking!';
        if (this.amWriter) return this.amDone ? 'Done. Waiting for the other writers' : 'Fill in the blanks';
        return `Writers are sabotaging ${this.anchorName}'s script`;
      case 'Broadcast': return this.amAnchor ? 'You are live! Read it out' : this.amWriter ? 'Sabotage the script!' : `${this.anchorName} is live`;
      case 'Voting': return this.myVote || !this.canVote ? 'Waiting for votes' : 'Vote for the funniest writer';
      case 'Results': return 'Story results';
      case 'GameOver': {
        const names = this.winnerNames;
        if (names.length === 0) return 'Game over';
        return names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names.at(-1)} win` : `${names[0]} wins`;
      }
      default: return '';
    }
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
    // The clock runs outside Angular: a tick only sends a nudge, and the server's answer redraws the screen.
    const timer = this.zone.runOutsideAngular(() => setInterval(() => this.tick(), BreakingNewsComponent.TICK_MS));
    this.destroyRef.onDestroy(() => clearInterval(timer));
    this.zone.runOutsideAngular(() => this.scrollLoop());
  }

  /**
   * Every frame on air: place the teleprompter from the shared clock, and redraw the page only when the line or the
   * countdown changes. It runs outside Angular, so smooth scrolling never costs a change detection pass.
   */
  private scrollLoop(): void {
    if (typeof requestAnimationFrame === 'undefined') return;
    let frame = 0;
    const step = () => {
      frame = requestAnimationFrame(step);
      const game = this.state;
      if (!game || game.phase !== 'Broadcast') return;
      const elapsed = broadcastElapsedMs(game, this.room, serverNow());
      if (elapsed === null) return;
      const { line, progress } = scrollPosition(game, elapsed);
      const countdown = elapsed < 0 ? Math.ceil(-elapsed / 1000) : 0;
      this.placeTrack(line, progress);
      if (line !== this.scrollLine || countdown !== this.countdown) {
        this.zone.run(() => {
          this.scrollLine = line;
          this.countdown = countdown;
          this.changeDetector.markForCheck();
        });
      }
    };
    frame = requestAnimationFrame(step);
    this.destroyRef.onDestroy(() => cancelAnimationFrame(frame));
  }

  /** Slides the script up so the line on air sits on the reading band, gliding into the next line as it plays. */
  private placeTrack(line: number, progress: number): void {
    const track = this.track?.nativeElement;
    if (!track) return;
    const lines = track.children as HTMLCollectionOf<HTMLElement>;
    const here = lines[line];
    if (!here) return;
    const next = lines[line + 1];
    const y = here.offsetTop + (next ? (next.offsetTop - here.offsetTop) * progress : 0);
    track.style.transform = `translateY(${-y}px)`;
  }

  ngOnChanges(): void {
    const game = this.state;
    this.cards = game ? writerCards(game) : [];
    if (game && game.storyNumber !== this.choiceForStory) {
      this.choiceForStory = game.storyNumber;
      this.straightFaceChoice = null;
    }
    this.chrome.publish({
      status: this.status,
      progress: game && game.phase !== 'GameOver' ? `Story ${game.storyNumber} of ${game.totalStories}` : '',
      ended: game?.phase === 'GameOver',
      scores: game ? game.playerOrder.map(id => ({
        id, name: nameOf(game, id), score: game.points[id] ?? 0,
        active: id === game.anchorConnectionId && game.phase !== 'GameOver', isMe: id === this.myConnectionId
      })) : null
    });
  }

  /** Every second while writing or on air: nudge the server so it keeps time. */
  tick(): void {
    const game = this.state;
    if (!game || this.room?.state !== 'Playing' || this.room.isPaused || !this.room.roundEndTime) return;
    // Writing: close the clock on time. On air: move the server's line along and open the vote at the end.
    if (game.phase !== 'Writing' && game.phase !== 'Broadcast') return;
    this.tickCount++;
    const clockKeeper = this.isViewer || this.isHost || this.amAnchor;
    if (!clockKeeper && this.tickCount % BreakingNewsComponent.BACKUP_TICK_EVERY !== 0) return;
    this.signalR.submitGameAction('TICK', {}).catch(() => undefined);
  }

  draftKey(slot: ScriptSlot): string { return `${this.state?.storyNumber}:${slot.id}`; }
  draftFor(slot: ScriptSlot): string { return this.drafts[this.draftKey(slot)] ?? slot.currentValue ?? ''; }
  setDraft(slot: ScriptSlot, value: string): void { this.drafts[this.draftKey(slot)] = value; }
  get bulletinDraft(): string { return this.bulletinDrafts[this.state?.storyNumber ?? 0] ?? this.myBulletin; }
  set bulletinDraft(value: string) { this.bulletinDrafts[this.state?.storyNumber ?? 0] = value; }

  /** Words are sent when the writer leaves the box or presses Enter, not on every key. */
  async saveSlot(slot: ScriptSlot): Promise<void> {
    const value = this.draftFor(slot).trim();
    if (value === (slot.currentValue ?? '') || this.state?.phase !== 'Writing') return;
    await this.send('SUBMIT_SLOT', { slotId: slot.id, value }, false);
  }

  async saveBulletin(): Promise<void> {
    const text = this.bulletinDraft.trim();
    if (text === this.myBulletin || this.state?.phase !== 'Writing') return;
    await this.send('SUBMIT_BULLETIN', { text }, false);
  }

  /** Saves anything still in the boxes first, so pressing Done never loses a word. */
  async toggleDone(): Promise<void> {
    if (!this.amDone) {
      for (const slot of this.mySlots) await this.saveSlot(slot);
      await this.saveBulletin();
    }
    await this.send('DONE', { done: !this.amDone });
  }

  goLive(): Promise<void> { return this.send('GO_LIVE', {}); }
  closeVoting(): Promise<void> { return this.send('CLOSE_VOTING', {}); }
  nextStory(): Promise<void> { return this.send('NEXT_STORY', {}); }

  async vote(writerId: string): Promise<void> {
    if (!this.canVote || this.myVote || writerId === this.myConnectionId) return;
    if (this.amWriter && this.straightFaceChoice === null) return;
    await this.send('VOTE', this.amWriter ? { writerId, straightFace: this.straightFaceChoice } : { writerId });
  }

  isMine(authorId: string): boolean { return !!authorId && authorId === this.myConnectionId; }
  nameOf(id: string): string { return this.state ? nameOf(this.state, id) : ''; }

  /** Sends one action. A button's action waits for the last one, so a double tap counts once; saving words never waits. */
  private async send(type: string, payload: object, exclusive = true): Promise<void> {
    if (!this.isPlaying || (exclusive && this.busy)) return;
    if (exclusive) this.busy = true;
    this.changeDetector.markForCheck();
    try {
      await this.signalR.submitGameAction(type, payload);
    } catch {
      // The server's next update shows what really happened.
    } finally {
      if (exclusive) this.busy = false;
      this.changeDetector.markForCheck();
    }
  }
}
