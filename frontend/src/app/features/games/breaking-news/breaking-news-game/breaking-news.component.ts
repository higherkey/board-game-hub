import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, inject, Input, NgZone, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { BreakingNewsState, nameOf, ScriptSlot, standings, WriterCard, writerCards } from './breaking-news.models';

/**
 * Breaking News on both devices. One player anchors the news; everyone else secretly fills the blanks of the script
 * and may write one surprise bulletin. The anchor then reads the script live, seeing each line for the first time,
 * and writers can interrupt once with their bulletin. Everyone votes for the funniest writer, and the desk moves on.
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
  /** Lines the anchor has reached. Later lines stay hidden, so nobody reads ahead. */
  get linesOnAir(): number { return Math.min((this.state?.currentLine ?? 0) + 1, this.state?.broadcast.length ?? 0); }
  get isLastLine(): boolean { return !!this.state && this.state.currentLine >= this.state.broadcast.length - 1; }
  get myBulletin(): string { return (this.state?.bulletins[this.myConnectionId] ?? '').trim(); }
  get canInterrupt(): boolean {
    return this.isPlaying && this.amWriter && this.state?.phase === 'Broadcast' && !!this.myBulletin
      && !this.state.bulletinsPlayed.includes(this.myConnectionId) && !this.isLastLine;
  }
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
      case 'Broadcast': return this.amAnchor ? 'You are live! Read it out' : `${this.anchorName} is live`;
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

  /** Every second while writers write: nudge the server so it closes the writing clock on time. */
  tick(): void {
    const game = this.state;
    if (!game || this.room?.state !== 'Playing' || this.room.isPaused || game.phase !== 'Writing' || !this.room.roundEndTime) return;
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
  nextLine(): Promise<void> { return this.send('NEXT_LINE', {}); }
  interrupt(): Promise<void> { return this.send('INTERRUPT', {}); }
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
