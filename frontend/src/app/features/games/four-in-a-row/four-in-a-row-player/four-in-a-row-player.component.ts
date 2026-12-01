import { Component, Input, Output, EventEmitter, ChangeDetectionStrategy, OnChanges, OnDestroy, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { CLAIM_WIN_GRACE_MS, FourInARowRoom, absentPlayer, opponentOf } from '../four-in-a-row.models';
import { FourInARowBoardComponent } from '../four-in-a-row-board/four-in-a-row-board.component';
import { serverNow } from '../../../../shared/server-clock';

@Component({
    selector: 'app-four-in-a-row-player',
    standalone: true,
    imports: [CommonModule, FourInARowBoardComponent],
    templateUrl: './four-in-a-row-player.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./four-in-a-row-player.component.scss']
})
export class FourInARowPlayerComponent implements OnChanges, OnDestroy {
    @Input() room?: FourInARowRoom;
    @Input() myConnectionId: string = '';
    /** Set while a Play Again request is on its way, so a double tap sends one. */
    @Input() rematchPending = false;
    @Output() columnDrop = new EventEmitter<number>();
    @Output() playAgain = new EventEmitter<void>();
    @Output() claimWin = new EventEmitter<void>();

    private readonly cdr = inject(ChangeDetectorRef);
    private timer?: ReturnType<typeof setInterval>;
    now = serverNow();

    get isSeated(): boolean {
        return !!this.room?.gameData?.playerOrder?.includes(this.myConnectionId);
    }

    get canPlay(): boolean {
        const state = this.room?.gameData;
        return !!state && state.phase === 'Playing' && this.room?.state === 'Playing' && !this.room.isPaused &&
            state.currentPlayerId === this.myConnectionId &&
            !!this.room.players.some(p => p.connectionId === this.myConnectionId && !p.isScreen);
    }

    get isOver(): boolean {
        return this.room?.gameData?.phase === 'GameOver';
    }

    /** The other seat, when it has emptied mid-match. */
    get absentOpponent() {
        const absent = absentPlayer(this.room);
        return absent && absent.connectionId !== this.myConnectionId && this.isSeated ? absent : undefined;
    }

    /** Seconds until the win can be claimed, or 0 when it can be claimed now. */
    get claimWaitSeconds(): number {
        const since = this.absentOpponent?.disconnectedAt;
        if (!since) return Math.ceil(CLAIM_WIN_GRACE_MS / 1000);
        return Math.max(0, Math.ceil((Date.parse(since) + CLAIM_WIN_GRACE_MS - this.now) / 1000));
    }

    get hint(): string {
        const state = this.room?.gameData;
        if (!state) return 'Waiting for the board…';
        if (this.isOver) {
            if (!state.winnerId) return 'Draw! The board is full.';
            if (state.winnerId === this.myConnectionId) return state.wonByForfeit ? 'You win. Your opponent left.' : 'You win!';
            return this.isSeated ? `${this.name(state.winnerId)} wins this one.` : `${this.name(state.winnerId)} wins!`;
        }
        if (this.room?.isPaused) return 'Game paused.';
        const absent = this.absentOpponent;
        if (absent) return `${this.canPlay ? 'Your turn. ' : ''}${absent.name || 'Your opponent'} left. Their seat is kept if they rejoin.`;
        if (this.canPlay) return 'Your turn. Tap a column to drop your disc.';
        if (!this.isSeated) return 'Watch the board. Two players are at the rack.';
        return `${this.name(state.currentPlayerId)} is choosing a column.`;
    }

    ngOnChanges(): void {
        // Tick only while a seat is empty, so the claim button can appear on time.
        if (this.absentOpponent && !this.timer) {
            this.now = serverNow();
            this.timer = setInterval(() => { this.now = serverNow(); this.cdr.markForCheck(); }, 1000);
        } else if (!this.absentOpponent) {
            this.stopTimer();
        }
    }

    ngOnDestroy(): void {
        this.stopTimer();
    }

    private stopTimer(): void {
        if (this.timer) clearInterval(this.timer);
        this.timer = undefined;
    }

    private name(id: string): string {
        return this.room?.players.find(p => p.connectionId === id)?.name || 'Your opponent';
    }

    /** Exposed for the template's rematch line. */
    get opponentName(): string {
        return opponentOf(this.room, this.myConnectionId)?.name || 'your opponent';
    }
}
