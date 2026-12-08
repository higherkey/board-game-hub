import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { Room } from '../../../../services/signalr.service';
import {
  OPTION_COUNT, OneAndOnlyClue, OneAndOnlyState, clueGivers, isConnectedHand, isLastCard, isShown, nameOf, rating, resultHeadline, shownClues
} from '../one-and-only.models';

/** One & Only on the TV. Everyone can see it, the guesser included, so it never shows the word until the reveal. */
@Component({
  selector: 'app-one-and-only-board',
  standalone: true,
  templateUrl: './one-and-only-board.component.html',
  styleUrls: ['../one-and-only.scss'],
  changeDetection: ChangeDetectionStrategy.Eager
})
export class OneAndOnlyBoardComponent {
  @Input() room!: Room;
  @Output() action = new EventEmitter<{ type: string; payload?: Record<string, unknown> }>();

  protected readonly isShown = isShown;
  protected readonly resultHeadline = resultHeadline;
  protected readonly rating = rating;

  get state(): OneAndOnlyState | null {
    return (this.room?.gameData as OneAndOnlyState) ?? null;
  }

  get guesserName(): string {
    return this.name(this.state?.guesserId ?? '');
  }

  get writers(): { id: string; name: string; done: boolean; away: boolean }[] {
    const state = this.state;
    return clueGivers(state).map(id => ({
      id,
      name: this.name(id),
      done: !!state?.clues.some(c => c.playerId === id),
      away: !isConnectedHand(this.room, id)
    }));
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

  /** Face-down cards for the guesser to choose from. The Table never shows the words. */
  get numbers(): number[] {
    const count = this.state?.options?.length || OPTION_COUNT;
    return Array.from({ length: count }, (_, i) => i + 1);
  }

  /** Names of the hosts approving cross-outs this card, if any. */
  get approverNames(): string {
    return (this.state?.approvers ?? []).map(id => this.name(id)).join(' or ');
  }

  name(id: string): string {
    return nameOf(this.state, this.room, id);
  }

  next(): void {
    this.action.emit({ type: 'NEXT_WORD', payload: { turn: this.state?.turn } });
  }

  skip(): void {
    this.action.emit({ type: 'SKIP_WORD', payload: { turn: this.state?.turn } });
  }
}
