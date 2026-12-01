import { ChangeDetectionStrategy, Component, DestroyRef, Input, OnChanges, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { timer } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Player, SignalRService, Room } from '../../../../services/signalr.service';
import { serverNow } from '../../../../shared/server-clock';
import { GameChromeService, playersAsEntries } from '../../../game-room/services/game-chrome.service';
import { ScatterbrainRulesComponent } from '../scatterbrain-rules/scatterbrain-rules.component';
import { scatterbrainClock } from '../scatterbrain-clock';
import {
    AnswerRow, MARK_LABELS, ScatterbrainChallenge, ScatterbrainPhase, Standing, answerOf, filledCount, phaseOf, progressFor,
    rowsFor, standingsFor, stateOf, statusFor, voters, writers
} from '../scatterbrain.models';

/**
 * The shared Table screen. While writing it shows the letter, the clock, the categories and who is filling
 * in their sheet. While checking it lays out every answer side by side, with the vote when someone challenges
 * one. Then the round's standings. A host on the Table can strike answers and score the round from here.
 */
@Component({
    selector: 'app-scatterbrain',
    standalone: true,
    imports: [CommonModule, ScatterbrainRulesComponent],
    templateUrl: './scatterbrain.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./scatterbrain.component.scss']
})
export class ScatterbrainComponent implements OnInit, OnChanges {
    @Input() room!: Room;
    @Input() myConnectionId!: string;
    @Input() isHost: boolean = false;
    @Input() isHand: boolean = false;
    @Input() isScreen: boolean = false;
    @Input() isTable: boolean = false;

    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

    private readonly signalRService = inject(SignalRService);
    private readonly chrome = inject(GameChromeService, { optional: true });
    private readonly destroyRef = inject(DestroyRef);

    readonly markLabels = MARK_LABELS;
    protected now = serverNow();

    get clock() { return scatterbrainClock(this.room, this.now); }
    get phase(): ScatterbrainPhase { return phaseOf(this.room); }
    get letter(): string { return stateOf(this.room)?.currentLetter ?? '?'; }
    get categories(): string[] { return stateOf(this.room)?.categories ?? []; }
    get challenge(): ScatterbrainChallenge | null { return stateOf(this.room)?.activeChallenge ?? null; }
    get players(): Player[] { return writers(this.room); }
    get standings(): Standing[] { return standingsFor(this.room, this.myConnectionId); }
    get submittedCount(): number { return stateOf(this.room)?.finalizedHands?.length ?? 0; }

    ngOnInit() {
        this.chrome?.rules.set(this.rules);
        this.publish();
        timer(0, 500).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
            this.now = serverNow();
            // Once the grace is over, nudge the server so a round whose Hands have gone quiet still moves on.
            if (this.room?.state === 'Playing' && this.phase === 'Writing' && this.clock.phase === 'closed') {
                this.signalRService.sendGameAction('TICK', {});
            }
        });
    }

    ngOnChanges() {
        this.publish();
    }

    private publish() {
        this.chrome?.publish({
            status: statusFor(this.room),
            progress: progressFor(this.room),
            scores: this.room ? playersAsEntries(this.room, undefined, this.myConnectionId) : null,
            // The game closes writing itself once the grace is over, so the room bar shouldn't end the round.
            autoEndRound: false
        });
    }

    filled(playerId: string): number { return filledCount(this.room, playerId); }

    rows(index: number): AnswerRow[] { return rowsFor(this.room, index, this.myConnectionId); }

    cell(index: number, playerId: string): AnswerRow | undefined {
        return this.rows(index).find(r => r.playerId === playerId);
    }

    isChallenged(playerId: string, index: number): boolean {
        return this.challenge?.targetPlayerId === playerId && this.challenge?.categoryIndex === index;
    }

    toggleVeto(playerId: string, categoryIndex: number) {
        if (!this.isHost || this.phase !== 'Validation' || !answerOf(this.room, playerId, categoryIndex) || this.isChallenged(playerId, categoryIndex)) return;
        this.signalRService.sendGameAction('TOGGLE_VETO', { targetPlayerId: playerId, categoryIndex });
    }

    nameOf(playerId: string | undefined): string {
        return this.room?.players?.find(p => p.connectionId === playerId)?.name ?? 'Someone';
    }

    get challengedAnswer(): string {
        const c = this.challenge;
        return c ? answerOf(this.room, c.targetPlayerId, c.categoryIndex) : '';
    }

    get challengedCategory(): string {
        const c = this.challenge;
        return c ? this.categories[c.categoryIndex] ?? '' : '';
    }

    get keepVotes(): number { return Object.values(this.challenge?.votes ?? {}).filter(v => v).length; }
    get rejectVotes(): number { return Object.values(this.challenge?.votes ?? {}).filter(v => !v).length; }
    get voteCount(): number { return Object.keys(this.challenge?.votes ?? {}).length; }
    get totalVoters(): number { return voters(this.room).length; }
    get votePercentage(): number { return this.totalVoters ? (this.voteCount / this.totalVoters) * 100 : 0; }

    pauseGame() { this.signalRService.pauseGame().catch(error => console.error(error)); }
    resumeGame() { this.signalRService.resumeGame().catch(error => console.error(error)); }

    /** The host stops writing early. Everyone gets the same few seconds to finish the answer they're on. */
    endWriting() {
        if (this.isHost && this.phase === 'Writing') this.signalRService.sendGameAction('NEXT_PHASE', {});
    }

    closeVote() {
        if (this.isHost) this.signalRService.sendGameAction('RESOLVE_CHALLENGE', {});
    }

    scoreRound() {
        if (this.isHost && this.phase === 'Validation' && !this.challenge) this.signalRService.sendGameAction('NEXT_PHASE', {});
    }

    cellClass(row: AnswerRow | undefined): string {
        switch (row?.mark) {
            case 'Unique': return 'sb-unique';
            case 'Duplicate': return 'sb-duplicate';
            case 'WrongLetter':
            case 'Vetoed': return 'sb-out';
            default: return 'sb-empty';
        }
    }
}
