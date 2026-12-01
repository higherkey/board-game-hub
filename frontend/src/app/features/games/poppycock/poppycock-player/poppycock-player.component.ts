import { ChangeDetectionStrategy, Component, Input, OnChanges, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService, getRoomResultPhase } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { PoppycockRulesComponent } from '../poppycock-rules/poppycock-rules.component';
import {
  MAX_BLUFF_LENGTH, POINTS, PoppycockOption, PoppycockRevealRow, PoppycockSeat, PoppycockState, REAL_ID,
  allWritten, canRun, kindOf, letter, nameOf, poppycockState, revealRows, roundPoints, scoreEntries,
  statusLine, voters, writers
} from '../poppycock.models';

/** Poppycock on a phone: write a fake, judge as the Dasher, vote for the truth and see how you did. */
@Component({
  selector: 'app-poppycock-player',
  standalone: true,
  imports: [FormsModule, PoppycockRulesComponent],
  templateUrl: './poppycock-player.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./poppycock-player.component.scss']
})
export class PoppycockPlayerComponent implements OnInit, OnChanges {
  private readonly signalR = inject(SignalRService);
  private readonly chrome = inject(GameChromeService, { optional: true });
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  /** Platform-standard inputs, passed in through GameRoomComponent's gameInputs. */
  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isHand = true;
  @Input() isScreen = false;
  @Input() isTable = false;

  protected readonly letter = letter;
  protected readonly maxLength = MAX_BLUFF_LENGTH;
  protected readonly points = POINTS;

  draft = '';
  editing = false;
  busy = false;
  error = '';
  /** The choice I just tapped, shown at once while the server catches up. */
  pendingVote: string | null = null;
  private round = -1;
  private phase = '';

  get state(): PoppycockState | null { return poppycockState(this.room); }
  get kind() { return kindOf(this.state); }
  get isDasher(): boolean { return !!this.myConnectionId && this.state?.dasherId === this.myConnectionId; }
  get dasherName(): string { return nameOf(this.room, this.state?.dasherId); }
  get canRun(): boolean { return canRun(this.room, this.state, this.myConnectionId); }
  get mySubmission(): string | undefined { return this.state?.playerSubmissions?.[this.myConnectionId]; }
  get isSpotOn(): boolean { return this.state?.correctSubmissions?.includes(this.myConnectionId) ?? false; }
  get isVoter(): boolean { return this.state?.voterIds?.includes(this.myConnectionId) ?? false; }
  get myVote(): string | null { return this.pendingVote ?? this.state?.votes?.[this.myConnectionId] ?? null; }
  get writers(): PoppycockSeat[] { return this.state ? writers(this.room, this.state) : []; }
  get stillWriting(): PoppycockSeat[] { return this.writers.filter(s => !s.done && s.connected); }
  get voters(): PoppycockSeat[] { return this.state ? voters(this.room, this.state) : []; }
  get stillVoting(): PoppycockSeat[] { return this.voters.filter(s => !s.done && s.connected); }
  get allWritten(): boolean { return !!this.state && allWritten(this.room, this.state); }
  get rows(): PoppycockRevealRow[] { return this.state ? revealRows(this.room, this.state) : []; }
  get realAnswer(): string { return this.state?.currentPrompt?.realDefinition ?? ''; }
  get isGameOver(): boolean { return getRoomResultPhase(this.room) === 'GameOver'; }
  get hostName(): string { return this.room?.players?.find(p => p.isHost)?.name ?? 'The host'; }
  get myRoundPoints(): number { return roundPoints(this.room, this.myConnectionId); }

  /** The fakes as they come in, for the Dasher to judge. */
  get incoming(): { id: string; name: string; text: string; spotOn: boolean }[] {
    const state = this.state;
    if (!state) return [];
    return Object.entries(state.playerSubmissions ?? {}).map(([id, text]) => ({
      id, text, name: nameOf(this.room, id), spotOn: state.correctSubmissions?.includes(id) ?? false
    }));
  }

  /** What happened to me this round, one line per way I scored (or didn't). */
  get myResults(): string[] {
    const state = this.state;
    if (!state) return [];
    const lines: string[] = [];
    const mine = state.options?.find(o => o.authorIds.includes(this.myConnectionId));
    if (this.isDasher) {
      lines.push(state.dasherBonus ? `Nobody found it! +${POINTS.stumped} for the Dasher` : 'Somebody found the truth this time.');
    } else if (this.isSpotOn) {
      lines.push(`Spot on! +${POINTS.spotOn}`);
    } else {
      const vote = state.votes?.[this.myConnectionId];
      if (vote === REAL_ID) lines.push(`You found the truth. +${POINTS.truth}`);
      else if (vote) lines.push(`You fell for ${this.authorsOf(state.options.find(o => o.id === vote))}'s fake.`);
      else if (this.isVoter) lines.push('You didn\'t vote this round.');
    }
    if (mine) {
      const fooled = Object.values(state.votes ?? {}).filter(v => v === mine.id).length;
      lines.push(fooled
        ? `Your fake fooled ${fooled} ${fooled === 1 ? 'player' : 'players'}. +${fooled * POINTS.fooled}`
        : 'Your fake fooled nobody.');
    }
    return lines;
  }

  ngOnInit(): void {
    this.chrome?.rules.set(this.rules);
    this.ngOnChanges();
  }

  ngOnChanges(): void {
    const state = this.state;
    if (!this.room) return;
    if (this.room.roundNumber !== this.round || (state?.phase ?? '') !== this.phase) {
      // A new round or phase: drop what this phone was holding for the last one.
      if (this.room.roundNumber !== this.round) { this.draft = ''; this.editing = false; }
      this.round = this.room.roundNumber;
      this.phase = state?.phase ?? '';
      this.pendingVote = null;
      this.error = '';
      this.busy = false;
    }
    if (this.pendingVote && state?.votes?.[this.myConnectionId] === this.pendingVote) this.pendingVote = null;

    const total = this.room.settings?.totalRounds ?? this.room.totalRounds;
    this.chrome?.publish({
      status: statusLine(this.room, state),
      progress: total ? `Round ${this.room.roundNumber} of ${total}` : `Round ${this.room.roundNumber}`,
      scores: scoreEntries(this.room, this.myConnectionId)
    });
  }

  get canSend(): boolean {
    const text = this.draft.trim();
    return !this.busy && text.length >= 2 && text !== this.mySubmission;
  }

  async submitDefinition(): Promise<void> {
    if (!this.canSend) return;
    const definition = this.draft.trim().slice(0, MAX_BLUFF_LENGTH);
    if (await this.send('SUBMIT_DEFINITION', { definition })) this.editing = false;
  }

  edit(): void {
    this.draft = this.mySubmission ?? '';
    this.editing = true;
  }

  toggleSpotOn(id: string, spotOn: boolean): void {
    void this.send(spotOn ? 'UNMARK_SPOT_ON' : 'MARK_SPOT_ON', { playerId: id });
  }

  startVoting(): void { void this.send('START_VOTING', {}); }
  reveal(): void { void this.send('REVEAL', {}); }

  isMine(option: PoppycockOption): boolean {
    return option.authorIds.includes(this.myConnectionId);
  }

  async vote(option: PoppycockOption): Promise<void> {
    if (this.isMine(option) || this.myVote === option.id) return;
    const previous = this.pendingVote;
    this.pendingVote = option.id;
    if (!await this.send('SUBMIT_VOTE', { votedId: option.id })) this.pendingVote = previous;
  }

  nextRound(): void {
    void (this.isGameOver ? this.signalR.playAgain() : this.signalR.nextRound());
  }

  private authorsOf(option: PoppycockOption | undefined): string {
    const names = (option?.authorIds ?? []).map(id => nameOf(this.room, id));
    return names.length ? names.join(' and ') : 'someone';
  }

  private async send(type: string, payload: object): Promise<boolean> {
    this.busy = true;
    this.error = '';
    try {
      await this.signalR.submitGameAction(type, payload);
      return true;
    } catch {
      this.error = 'That didn\'t go through. Try again.';
      return false;
    } finally {
      this.busy = false;
    }
  }
}
