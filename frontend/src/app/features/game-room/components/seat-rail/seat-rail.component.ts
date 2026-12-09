import { Component, EventEmitter, Input, Output, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Player } from '../../../../services/signalr.service';

/**
 * The edge of a tablet Table: the room code, and one seat for each phone (Hand) in the room.
 * It shows who is on which phone, so the people around the tablet can tell who is playing.
 */
@Component({
  selector: 'app-seat-rail',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './seat-rail.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./seat-rail.component.scss']
})
export class SeatRailComponent {
  @Input() roomCode = '';
  /** The phones in the room. The Table itself is not a seat. */
  @Input() players: Player[] = [];
  /** Opens the players panel: the only way to the host controls and video chat on a narrow tablet. */
  @Output() openPlayers = new EventEmitter<void>();
}
