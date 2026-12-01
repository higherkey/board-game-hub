import { ChangeDetectionStrategy, Component, ElementRef, HostBinding, Input, ViewChild } from '@angular/core';

/**
 * Room join QR code. Shows at `size` px and opens full screen on click,
 * so players across the room can scan it from the Table.
 */
@Component({
  selector: 'app-room-qr',
  standalone: true,
  templateUrl: './room-qr.component.html',
  styleUrl: './room-qr.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class RoomQrComponent {
  @Input({ required: true }) roomCode = '';
  /** Displayed width and height in px. A parent stylesheet can cap it with `--room-qr-cap`. */
  @HostBinding('style.--room-qr-size.px')
  @Input() size = 160;

  @ViewChild('dialog', { static: true }) private readonly dialog!: ElementRef<HTMLDialogElement>;

  expanded = false;

  get joinUrl(): string {
    return globalThis.location.origin + '/game/' + this.roomCode;
  }

  /** Rendered well above display size so it stays sharp when enlarged. */
  get qrSrc(): string {
    return `https://api.qrserver.com/v1/create-qr-code/?size=600x600&margin=8&data=${encodeURIComponent(this.joinUrl)}&bgcolor=ffffff`;
  }

  open(): void {
    if (!this.dialog.nativeElement.open) this.dialog.nativeElement.showModal();
    this.expanded = true;
  }

  close(): void {
    if (this.dialog.nativeElement.open) this.dialog.nativeElement.close();
    this.expanded = false;
  }

  /** Also fires when the browser closes the dialog on Escape. */
  onClosed(): void {
    this.expanded = false;
  }
}
