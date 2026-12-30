import { Component, EventEmitter, Input, Output, OnInit, inject, ViewChild, ElementRef, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ToastService } from '../../../../shared/services/toast.service';
import { RouterModule } from '@angular/router';

import { DeviceService } from '../../../../services/device.service';
import { TableLayout } from '../../../../core/platform/table-hand.types';
import { defaultTableLayout, joinsAsTableByDefault, readPreferredRole, readTableLayout } from '../../../../core/platform/table-layout';

@Component({
  selector: 'app-room-entry',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  templateUrl: './room-entry.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./room-entry.component.scss']
})
export class RoomEntryComponent implements OnInit {
  @Input() isCreating = false;
  @Input() isGuest = true;
  @Input() initialName = '';
  
  @Output() submitEntry = new EventEmitter<{ name: string, joinType: 'player' | 'table', isPublic: boolean, tableLayout: TableLayout }>();
  @Output() login = new EventEmitter<void>();

  @ViewChild('playerNameInput') playerNameInput!: ElementRef<HTMLInputElement>;

  private readonly toastService = inject(ToastService);
  private readonly deviceService = inject(DeviceService);

  promptPlayerName = '';
  joinType: 'player' | 'table' | null = null;
  /** Only used when joining as a Table: a wall screen, or a tablet in the middle of the table. */
  tableLayout: TableLayout = 'screen';
  isPublic = true;
  showNameError = false;

  ngOnInit() {
    this.promptPlayerName = this.initialName;
    if (!this.joinType) {
      // Start from the role chosen last time on this device. Otherwise a phone joins as a Player, and a tablet as the Table.
      this.joinType = readPreferredRole() ?? (joinsAsTableByDefault(this.deviceService.isMobileValue) ? 'table' : 'player');
    }
    this.tableLayout = readTableLayout() ?? defaultTableLayout();
  }

  onSubmit() {
    if (!this.promptPlayerName?.trim()) {
      this.showNameError = true;
      this.toastService.showError('Please enter a display name to continue.');
      setTimeout(() => {
        this.playerNameInput?.nativeElement.focus();
      });
      return;
    }

    if (!this.joinType) {
      this.toastService.showError('Please select whether you are joining as a Player or a Table.');
      return;
    }

    this.showNameError = false;
    this.submitEntry.emit({
      name: this.promptPlayerName.trim(),
      joinType: this.joinType,
      isPublic: this.isPublic,
      tableLayout: this.tableLayout
    });
  }

  goToLogin() {
    this.login.emit();
  }
}
