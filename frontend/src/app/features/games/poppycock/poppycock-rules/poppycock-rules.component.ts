import { ChangeDetectionStrategy, Component } from '@angular/core';
import { POINTS } from '../poppycock.models';

/** How to play, shown from the room's game menu on the Table and every Hand. */
@Component({
  selector: 'app-poppycock-rules',
  standalone: true,
  templateUrl: './poppycock-rules.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./poppycock-rules.component.scss']
})
export class PoppycockRulesComponent {
  protected readonly points = POINTS;
}
