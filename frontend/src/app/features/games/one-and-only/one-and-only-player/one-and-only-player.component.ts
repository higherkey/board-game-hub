import { ChangeDetectionStrategy, Component, EventEmitter, Input, OnChanges, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanvasDrawComponent } from '../../../../shared/components/canvas-draw/canvas-draw.component';
import { Room } from '../../../../services/signalr.service';
import {
  MAX_CLUE_LENGTH, MAX_DRAWING_LENGTH, MAX_GUESS_LENGTH, OPTION_COUNT, OneAndOnlyClue, OneAndOnlyState, canApprove, clueLabel, clueProblem,
  isConnectedHand, isLastCard, isShown, nameOf, rating, resultHeadline, shownClues, stillWriting, wordKey
} from '../one-and-only.models';
import { shrinkDrawing } from '../one-and-only-drawing';

/**
 * One & Only on a phone. Clue givers see the word and draw or write one clue, then check the clues together.
 * The guesser never sees the word, and makes one guess from the clues that are left.
 */
@Component({
  selector: 'app-one-and-only-player',
  standalone: true,
  imports: [FormsModule, CanvasDrawComponent],
  templateUrl: './one-and-only-player.component.html',
  styleUrls: ['../one-and-only.scss'],
  changeDetection: ChangeDetectionStrategy.Eager
})
export class OneAndOnlyPlayerComponent implements OnChanges {
  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Output() action = new EventEmitter<{ type: string; payload?: Record<string, unknown> }>();

  protected readonly maxClue = MAX_CLUE_LENGTH;
  protected readonly maxGuess = MAX_GUESS_LENGTH;
  protected readonly isShown = isShown;
  protected readonly resultHeadline = resultHeadline;
  protected readonly rating = rating;

  clue = '';
  guess = '';
  /** The clue drawing, shrunk and ready to send. Empty until a stroke is drawn. */
  drawing = '';
  /** Why the drawing can't be sent, or empty. */
  drawProblem = '';
  /** True while a clue giver is changing a clue they already sent. */
  editing = false;
  private turn = -1;
  private drawingSeq = 0;

  /** Drawn clues (the host's setting). Otherwise clue givers type one word. */
  get drawClues(): boolean {
    return !!this.state?.drawClues;
  }

  get state(): OneAndOnlyState | null {
    return (this.room?.gameData as OneAndOnlyState) ?? null;
  }

  get iGuess(): boolean {
    return !!this.state && this.state.guesserId === this.myConnectionId;
  }

  /** Someone who joined after the cards were dealt sits in from the next card. */
  get seated(): boolean {
    return !!this.state?.playerOrder.includes(this.myConnectionId);
  }

  get guesserName(): string {
    return this.name(this.state?.guesserId ?? '');
  }

  get myClue(): OneAndOnlyClue | undefined {
    return this.state?.clues.find(c => c.playerId === this.myConnectionId);
  }

  get problem(): string | null {
    return this.clue.trim() ? clueProblem(this.clue, this.state?.word ?? '') : null;
  }

  get canSend(): boolean {
    if (this.drawClues) return !!this.drawing && this.drawing !== this.myClue?.drawing;
    return !!this.clue.trim() && !this.problem && this.clue.trim() !== this.myClue?.text;
  }

  get waitingFor(): string[] {
    return stillWriting(this.room, this.state).filter(id => id !== this.myConnectionId).map(id => this.name(id));
  }

  get shown(): OneAndOnlyClue[] {
    return shownClues(this.state);
  }

  get crossedOut(): number {
    return (this.state?.clues.length ?? 0) - this.shown.length;
  }

  get guesserAway(): boolean {
    const state = this.state;
    return !!state && !isConnectedHand(this.room, state.guesserId);
  }

  get lastCard(): boolean {
    return isLastCard(this.state);
  }

  /** The numbers the guesser picks from. */
  get numbers(): number[] {
    const count = this.state?.options?.length || OPTION_COUNT;
    return Array.from({ length: count }, (_, i) => i + 1);
  }

  /** True when a host has to approve what other clue givers cross out. */
  get hostApproves(): boolean {
    return (this.state?.approvers?.length ?? 0) > 0;
  }

  /** This player crosses out directly and shows the clues. */
  get iApprove(): boolean {
    return canApprove(this.state, this.myConnectionId);
  }

  get approverNames(): string {
    return (this.state?.approvers ?? []).map(id => this.name(id)).join(' or ');
  }

  /** Requests waiting for this host's answer. */
  get pendingForMe(): number {
    return this.iApprove && this.hostApproves ? (this.state?.clues.filter(c => !!c.proposedBy).length ?? 0) : 0;
  }

  ngOnChanges(): void {
    // A new card clears the boxes.
    const turn = this.state?.turn ?? -1;
    if (turn !== this.turn) {
      this.turn = turn;
      this.clue = '';
      this.guess = '';
      this.drawing = '';
      this.drawProblem = '';
      this.editing = false;
    }
  }

  name(id: string): string {
    return nameOf(this.state, this.room, id);
  }

  /** A clue label for lists: the word, or "Drawing by" the clue giver. */
  clueName(clue: OneAndOnlyClue): string {
    return clueLabel(clue, this.name(clue.playerId));
  }

  /** The canvas reports every stroke. The last one is shrunk to fit the server's frame limit. */
  onDrawing(dataUrl: string): void {
    const seq = ++this.drawingSeq;
    shrinkDrawing(dataUrl).then(small => {
      if (seq !== this.drawingSeq) return;
      this.drawProblem = small.length > MAX_DRAWING_LENGTH ? 'Too much detail. Try fewer lines.' : '';
      this.drawing = this.drawProblem ? '' : small;
    }, () => {
      if (seq !== this.drawingSeq) return;
      this.drawing = '';
      this.drawProblem = "That drawing didn't save. Try again.";
    });
  }

  sendClue(): void {
    if (!this.canSend) return;
    if (this.drawClues) this.action.emit({ type: 'SUBMIT_CLUE', payload: { drawing: this.drawing } });
    else this.action.emit({ type: 'SUBMIT_CLUE', payload: { clue: this.clue.trim() } });
    this.editing = false;
  }

  changeClue(): void {
    this.clue = this.myClue?.text ?? '';
    // A fresh canvas: the old drawing stays on the server until a new one is sent.
    this.drawing = '';
    this.drawProblem = '';
    this.editing = true;
  }

  pick(number: number): void {
    this.action.emit({ type: 'PICK_WORD', payload: { number, turn: this.state?.turn } });
  }

  /** When the guesser is away, a clue giver lets the server pick at random. */
  pickForGuesser(): void {
    this.action.emit({ type: 'PICK_WORD', payload: { turn: this.state?.turn } });
  }

  toggleStrike(clue: OneAndOnlyClue): void {
    if (clue.duplicate || this.strikeLocked(clue)) return;
    this.action.emit({ type: 'STRIKE_CLUE', payload: { playerId: clue.playerId } });
  }

  review(clue: OneAndOnlyClue, approve: boolean): void {
    this.action.emit({ type: 'REVIEW_STRIKE', payload: { playerId: clue.playerId, approve } });
  }

  /** A clue giver can't touch a clue a host crossed out, or one someone else already asked about. */
  strikeLocked(clue: OneAndOnlyClue): boolean {
    if (this.iApprove) return false;
    return !!clue.struckBy || (!!clue.proposedBy && clue.proposedBy !== this.myConnectionId);
  }

  showClues(): void {
    this.action.emit({ type: 'SHOW_CLUES' });
  }

  sendGuess(): void {
    const guess = this.guess.trim();
    if (!wordKey(guess)) return;
    this.action.emit({ type: 'SUBMIT_GUESS', payload: { guess, isPass: false } });
  }

  pass(): void {
    this.action.emit({ type: 'SUBMIT_GUESS', payload: { guess: '', isPass: true } });
  }

  skip(): void {
    this.action.emit({ type: 'SKIP_WORD', payload: { turn: this.state?.turn } });
  }

  next(): void {
    this.action.emit({ type: 'NEXT_WORD', payload: { turn: this.state?.turn } });
  }

  strikeLabel(clue: OneAndOnlyClue): string {
    const label = this.clueName(clue);
    if (clue.duplicate) return `${label}: matches another clue, crossed out`;
    if (clue.struckBy) {
      return this.iApprove ? `${label}: crossed out by ${this.name(clue.struckBy)}. Tap to keep it` : `${label}: crossed out by ${this.name(clue.struckBy)}`;
    }
    if (clue.proposedBy) {
      return clue.proposedBy === this.myConnectionId
        ? `${label}: you asked to cross it out. Tap to take that back`
        : `${label}: ${this.name(clue.proposedBy)} asked to cross it out`;
    }
    return this.iApprove ? `${label}: tap to cross it out` : `${label}: tap to ask ${this.approverNames} to cross it out`;
  }

  /** The short status under a clue in the check list. */
  strikeNote(clue: OneAndOnlyClue): string {
    if (clue.duplicate) return 'matched';
    if (clue.struckBy) return 'crossed out';
    if (clue.proposedBy) return clue.proposedBy === this.myConnectionId ? 'you asked' : `${this.name(clue.proposedBy)} asked`;
    return '';
  }
}
