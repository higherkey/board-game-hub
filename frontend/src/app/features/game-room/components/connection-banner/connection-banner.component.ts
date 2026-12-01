import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';

/** The connection states the banner speaks up for. 'Connected' and the first 'Connecting' stay quiet. */
const RECONNECTING = new Set(['Reconnecting']);
const LOST = new Set(['Disconnected', 'Error']);

/**
 * Tells a player in a room when their connection drops, that their seat is saved,
 * and gives them a Reconnect button when the automatic retries need a nudge.
 */
@Component({
  selector: 'app-connection-banner',
  standalone: true,
  templateUrl: './connection-banner.component.html',
  styleUrl: './connection-banner.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ConnectionBannerComponent {
  @Input() status: string | null = 'Connected';
  @Output() reconnect = new EventEmitter<void>();

  get reconnecting(): boolean {
    return RECONNECTING.has(this.status ?? '');
  }

  get lost(): boolean {
    return LOST.has(this.status ?? '');
  }
}
