import { ChangeDetectionStrategy, Component, Input, OnChanges, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { Room } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { PoppycockBoardComponent } from '../poppycock-board/poppycock-board.component';
import { PoppycockRulesComponent } from '../poppycock-rules/poppycock-rules.component';
import { poppycockState, scoreEntries, statusLine } from '../poppycock.models';

/** Poppycock's Table: the board everyone looks up at, with the room chrome filled in. */
@Component({
    selector: 'app-poppycock-game',
    standalone: true,
    imports: [PoppycockBoardComponent, PoppycockRulesComponent],
    templateUrl: './poppycock-game.component.html',
    changeDetection: ChangeDetectionStrategy.Eager
})
export class PoppycockGameComponent implements OnInit, OnChanges {
    private readonly chrome = inject(GameChromeService, { optional: true });
    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
    /** Platform-standard inputs, passed in through GameRoomComponent's gameInputs. */
    @Input() room!: Room;
    @Input() myConnectionId = '';
    @Input() isHost = false;
    @Input() isHand = false;
    @Input() isScreen = true;
    @Input() isTable = true;

    ngOnInit(): void {
        this.chrome?.rules.set(this.rules);
        this.ngOnChanges();
    }

    ngOnChanges(): void {
        if (!this.room) return;
        const total = this.room.settings?.totalRounds ?? this.room.totalRounds;
        this.chrome?.publish({
            status: statusLine(this.room, poppycockState(this.room)),
            progress: total ? `Round ${this.room.roundNumber} of ${total}` : `Round ${this.room.roundNumber}`,
            scores: scoreEntries(this.room, this.myConnectionId)
        });
    }
}
