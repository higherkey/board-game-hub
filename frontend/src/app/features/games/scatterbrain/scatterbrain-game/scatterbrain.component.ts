import { Component, Input, OnInit, ChangeDetectionStrategy, DestroyRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { timer } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { serverNow } from '../../../../shared/server-clock';
import { scatterbrainClock } from '../scatterbrain-clock';

@Component({
    selector: 'app-scatterbrain',
    standalone: true,
    imports: [CommonModule, FormsModule],
    templateUrl: './scatterbrain.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./scatterbrain.component.scss']
})
export class ScatterbrainComponent implements OnInit {
    @Input() room!: Room;
    @Input() myConnectionId!: string;
    @Input() isHost: boolean = false;
    @Input() isHand: boolean = false;
    @Input() isScreen: boolean = false;
    @Input() isTable: boolean = false;

    private readonly destroyRef = inject(DestroyRef);
    protected now = serverNow();

    constructor(private readonly signalRService: SignalRService) {}

    get clock() { return scatterbrainClock(this.room, this.now); }
    get hands() { return this.room?.players.filter(player => !player.isScreen) ?? []; }

    ngOnInit(): void {
        timer(0, 500).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
            this.now = serverNow();
            if (this.room?.state === 'Playing' && this.phase === 'Writing' && this.clock.phase === 'closed') {
                this.signalRService.sendGameAction('TICK', {});
            }
        });
    }

    get phase(): 'Writing' | 'Validation' | 'Result' {
        const val = this.room?.gameData?.phase;
        if (val === 0 || val === 'Writing') return 'Writing';
        if (val === 1 || val === 'Validation') return 'Validation';
        if (val === 2 || val === 'Result') return 'Result';
        return 'Writing';
    }

    toggleVeto(targetPlayerId: string, categoryIndex: number) {
        if (!this.isHost || this.phase !== 'Validation') return;
        this.signalRService.sendGameAction('TOGGLE_VETO', { targetPlayerId, categoryIndex });
    }

    isVetoed(playerId: string, categoryIndex: number): boolean {
        const vetoes = this.room?.gameData?.vetoes?.[playerId];
        return vetoes ? vetoes.includes(categoryIndex) : false;
    }

    challengeWord(targetPlayerId: string, categoryIndex: number) {
        if (this.phase !== 'Validation') return;
        this.signalRService.sendGameAction('CHALLENGE_WORD', { targetPlayerId, categoryIndex });
    }

    voteChallenge(approve: boolean) {
        this.signalRService.sendGameAction('VOTE_WORD', { approve });
    }

    hasVoted(): boolean {
        return this.room?.gameData?.activeChallenge?.votes?.[this.myConnectionId] !== undefined;
    }

    nextPhase() {
        if (!this.isHost) return;
        // Don't allow proceeding if a challenge is active
        if (this.room?.gameData?.activeChallenge) return;

        if (this.phase === 'Result') {
            if (this.room.resultPhase === 'RoundResults') void this.signalRService.nextRound();
            else if (this.room.resultPhase === 'GameOver') void this.signalRService.playAgain();
            else void this.signalRService.startGame();
        } else {
            void this.signalRService.sendGameAction('NEXT_PHASE', {});
        }
    }

    pauseGame() { this.signalRService.pauseGame(); }
    resumeGame() { this.signalRService.resumeGame(); }
    endRound() { this.nextPhase(); }

    get voteCount(): number {
        const votes = this.room?.gameData?.activeChallenge?.votes;
        return votes ? Object.keys(votes).length : 0;
    }

    get totalPlayers(): number {
        return this.hands.filter(player => player.isConnected !== false).length;
    }

    get votePercentage(): number {
        return this.totalPlayers ? (this.voteCount / this.totalPlayers) * 100 : 0;
    }
}
