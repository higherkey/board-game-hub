import { ChangeDetectionStrategy, Component, EventEmitter, Input, OnChanges, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Room } from '../../../../services/signalr.service';
import {
  MAX_CLUE_LENGTH, MAX_GUESS_LENGTH, OneAndOnlyClue, OneAndOnlyState, clueProblem, isConnectedHand, isLastCard, isShown,
  nameOf, rating, resultHeadline, shownClues, stillWriting, wordKey
} from '../one-and-only.models';

/**
 * One & Only on a phone. Clue givers see the word and write one clue, then check the clues together.
 * The guesser never sees the word, and makes one guess from the clues that are left.
 */
@Component({
  selector: 'app-one-and-only-player',
  standalone: true,
  imports: [FormsModule],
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
  /** True while a clue giver is changing a clue they already sent. */
  editing = false;
  private turn = -1;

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

  ngOnChanges(): void {
    // A new card clears the boxes.
    const turn = this.state?.turn ?? -1;
    if (turn !== this.turn) {
      this.turn = turn;
      this.clue = '';
      this.guess = '';
      this.editing = false;
    }
  }

  name(id: string): string {
    return nameOf(this.state, this.room, id);
  }

  sendClue(): void {
    if (!this.canSend) return;
    this.action.emit({ type: 'SUBMIT_CLUE', payload: { clue: this.clue.trim() } });
    this.editing = false;
  }

  changeClue(): void {
    this.clue = this.myClue?.text ?? '';
    this.editing = true;
  }

  toggleStrike(clue: OneAndOnlyClue): void {
    if (clue.duplicate) return;
    this.action.emit({ type: 'STRIKE_CLUE', payload: { playerId: clue.playerId } });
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
    if (clue.duplicate) return `${clue.text}: matches another clue, crossed out`;
    return clue.struckBy ? `${clue.text}: crossed out by ${this.name(clue.struckBy)}. Tap to keep it` : `${clue.text}: tap to cross it out`;
  }
}
