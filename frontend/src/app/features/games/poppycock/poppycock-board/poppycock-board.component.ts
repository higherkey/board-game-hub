import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { Room, SignalRService, getRoomResultPhase } from '../../../../services/signalr.service';
import {
  PoppycockRevealRow, PoppycockSeat, PoppycockState, allWritten, kindOf, letter, nameOf,
  poppycockState, revealRows, roundPoints, spotOnNames, voters, writers, hands
} from '../poppycock.models';

/** Poppycock on the Table: the prompt, who has written or voted, the shuffled choices and the big reveal. */
@Component({
  selector: 'app-poppycock-board',
  standalone: true,
  templateUrl: './poppycock-board.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./poppycock-board.component.scss']
})
export class PoppycockBoardComponent {
  @Input() room!: Room;
  @Input() isHost = false;
  @Input() myConnectionId = '';

  protected readonly letter = letter;

  constructor(private readonly signalRService: SignalRService) { }

  get state(): PoppycockState | null { return poppycockState(this.room); }
  get kind() { return kindOf(this.state); }
  get dasherName(): string { return nameOf(this.room, this.state?.dasherId); }
  get writers(): PoppycockSeat[] { return this.state ? writers(this.room, this.state) : []; }
  get voters(): PoppycockSeat[] { return this.state ? voters(this.room, this.state) : []; }
  get allWritten(): boolean { return !!this.state && allWritten(this.room, this.state); }
  get rows(): PoppycockRevealRow[] { return this.state ? revealRows(this.room, this.state) : []; }
  get realRow(): PoppycockRevealRow | undefined { return this.rows.find(r => r.isReal); }
  get fakeRows(): PoppycockRevealRow[] { return this.rows.filter(r => !r.isReal); }
  get spotOn(): string[] { return this.state ? spotOnNames(this.room, this.state) : []; }
  get hasFakes(): boolean { return Object.keys(this.state?.playerSubmissions ?? {}).length > 0; }
  get votesIn(): number { return Object.keys(this.state?.votes ?? {}).length; }
  get isGameOver(): boolean { return getRoomResultPhase(this.room) === 'GameOver'; }

  /** This round's points, best first, for everyone who scored. */
  get roundTable(): { name: string; points: number }[] {
    return hands(this.room)
      .map(p => ({ name: p.name, points: roundPoints(this.room, p.connectionId) }))
      .filter(r => r.points > 0)
      .sort((a, b) => b.points - a.points);
  }

  startVoting(): void { this.signalRService.sendGameAction('START_VOTING', {}); }
  reveal(): void { this.signalRService.sendGameAction('REVEAL', {}); }

  nextRound(): void {
    void (this.isGameOver ? this.signalRService.playAgain() : this.signalRService.nextRound());
  }

  list(names: string[]): string {
    if (names.length <= 1) return names[0] ?? '';
    return names.slice(0, -1).join(', ') + ' and ' + names[names.length - 1];
  }
}
