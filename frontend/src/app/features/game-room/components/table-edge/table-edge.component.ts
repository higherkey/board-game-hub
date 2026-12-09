import { ChangeDetectionStrategy, Component, HostBinding, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RoundClock } from '../../../../shared/round-timing';

/**
 * A read-only copy of the game's status, progress and clock for the far end of a tablet Table.
 * The room draws it, not the game, so every game gets it. It is rotated to read from its own end.
 * Controls stay on the game bar, so this copy is hidden from screen readers to avoid announcing twice.
 */
@Component({
  selector: 'app-table-edge',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './table-edge.component.html',
  styleUrls: ['./table-edge.component.scss'],
  changeDetection: ChangeDetectionStrategy.Eager
})
export class TableEdgeComponent {
  @Input() status = '';
  @Input() progress = '';
  @Input() clock: RoundClock | null = null;
  /** Turn the band 180° so it reads upright from the end of the table it sits at. */
  @Input() rotated = false;

  @HostBinding('class.rotated') get isRotated(): boolean {
    return this.rotated;
  }

  @HostBinding('attr.aria-hidden') readonly ariaHidden = 'true';
}
