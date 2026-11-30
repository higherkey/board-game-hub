import { Component, Input, OnInit, OnChanges, SimpleChanges, inject, ChangeDetectionStrategy, DestroyRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { timer } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { serverNow } from '../../../../shared/server-clock';
import { scatterbrainClock } from '../scatterbrain-clock';

@Component({
    selector: 'app-scatterbrain-hand',
    standalone: true,
    imports: [CommonModule, FormsModule],
    templateUrl: './scatterbrain-hand.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./scatterbrain-hand.component.scss']
})
export class ScatterbrainHandComponent implements OnInit, OnChanges {
    @Input() room?: Room;
    @Input() myConnectionId: string = '';
    @Input() isHost: boolean = false;
    @Input() isHand: boolean = true;
    @Input() set playerId(v: string) {
        if (v) this.myConnectionId = v;
    }

    private readonly signalRService = inject(SignalRService);

    private readonly destroyRef = inject(DestroyRef);
    protected now = serverNow();
    protected focusedIndex: number | null = null;
    private dirty = false;
    private lastSend = 0;
    answers: string[] = [];
    isSubmitting = false;

    get clock() { return scatterbrainClock(this.room, this.now); }

    ngOnInit() {
        this.initAnswers();
        timer(0, 150).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.tick());
    }

    ngOnChanges(changes: SimpleChanges) {
        const previous = changes['room']?.previousValue;
        const current = changes['room']?.currentValue;
        if (current && (current.code !== previous?.code || current.roundNumber !== previous?.roundNumber ||
            current.roundStartTime !== previous?.roundStartTime ||
            current.gameData?.categories?.length !== previous?.gameData?.categories?.length)) {
            this.initAnswers();
        }
    }

    private tick(): void {
        this.now = serverNow();
        if (!this.room || this.phase !== 'Writing' || this.room.state !== 'Playing' ||
            this.isSubmitting || this.now - this.lastSend < 350) return;
        const myId = this.myConnectionId || this.signalRService.getConnectionId();
        if (this.clock.phase === 'closed') {
            if (this.room.gameData?.finalizedHands?.includes(myId)) {
                this.lastSend = this.now;
                this.signalRService.sendGameAction('TICK', {});
            } else {
                void this.submitAnswers(true);
            }
        } else if (this.dirty && this.clock.phase !== 'paused') {
            void this.submitAnswers();
        }
    }

    canEdit(index: number): boolean {
        return this.clock.phase === 'writing' ||
            (this.clock.phase === 'grace' && index === this.focusedIndex);
    }

    focusAnswer(index: number, event: FocusEvent): void {
        const clock = scatterbrainClock(this.room, serverNow());
        if (clock.phase === 'writing') this.focusedIndex = index;
        else if (index !== this.focusedIndex) (event.target as HTMLInputElement).blur();
    }

    blurAnswer(index: number): void {
        if (scatterbrainClock(this.room, serverNow()).phase === 'writing' && index === this.focusedIndex) {
            this.focusedIndex = null;
        }
        if (this.dirty) void this.submitAnswers();
    }

    updateAnswer(index: number, value: string): void {
        const clock = scatterbrainClock(this.room, serverNow());
        if (clock.phase !== 'writing' && !(clock.phase === 'grace' && index === this.focusedIndex)) return;
        this.answers[index] = value;
        this.dirty = true;
        this.lastSend = serverNow();
    }

    get phase(): 'Writing' | 'Validation' | 'Result' {
        const val = this.room?.gameData?.phase;
        if (val === 0 || val === 'Writing') return 'Writing';
        if (val === 1 || val === 'Validation') return 'Validation';
        if (val === 2 || val === 'Result') return 'Result';
        return 'Writing';
    }

    initAnswers() {
        this.focusedIndex = null;
        this.dirty = false;
        this.lastSend = 0;
        const categories = this.room?.gameData?.categories || [];
        const existingAnswers = this.room?.playerAnswers?.[this.myConnectionId];

        if (existingAnswers && existingAnswers.length === categories.length) {
            this.answers = [...existingAnswers];
        } else {
            this.answers = new Array(categories.length).fill('');
        }
    }

    async submitAnswers(final = false): Promise<void> {
        if (this.phase !== 'Writing' || this.isSubmitting || this.room?.isPaused) return;
        const clock = scatterbrainClock(this.room, serverNow());
        if (!final && clock.phase === 'closed') return;
        this.isSubmitting = true;
        this.lastSend = serverNow();
        this.dirty = false;
        try {
            const answers = this.answers.map(answer => answer?.trim() ?? '');
            await this.signalRService.submitGameAction(final ? 'SUBMIT_ANSWERS' : 'SUBMIT_DRAFT', {
                answers, roundNumber: this.room?.roundNumber, final
            });
        } catch {
            this.dirty = true;
        } finally {
            this.isSubmitting = false;
        }
    }

    voteChallenge(approve: boolean) {
        this.signalRService.sendGameAction('VOTE_WORD', { approve });
    }

    hasVoted(): boolean {
        const activeChallenge = this.room?.gameData?.activeChallenge;
        if (!activeChallenge?.votes) return false;
        return activeChallenge.votes[this.myConnectionId] !== undefined;
    }

    pauseGame() {
        this.signalRService.pauseGame().catch(error => console.error(error));
    }

    resumeGame() {
        this.signalRService.resumeGame().catch(error => console.error(error));
    }

    endRound() {
        this.signalRService.sendGameAction('NEXT_PHASE', {});
    }
}
