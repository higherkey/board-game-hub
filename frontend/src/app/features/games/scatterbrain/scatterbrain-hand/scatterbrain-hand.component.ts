import { ChangeDetectionStrategy, Component, DestroyRef, Input, OnChanges, OnInit, SimpleChanges, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { timer } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { serverNow } from '../../../../shared/server-clock';
import { GameChromeService, playersAsEntries } from '../../../game-room/services/game-chrome.service';
import { ScatterbrainRulesComponent } from '../scatterbrain-rules/scatterbrain-rules.component';
import { scatterbrainClock } from '../scatterbrain-clock';
import {
    AnswerRow, MARK_LABELS, ScatterbrainChallenge, ScatterbrainMark, ScatterbrainPhase, Standing, answerOf, phaseOf, progressFor,
    rowsFor, standingsFor, stateOf, statusFor, voters
} from '../scatterbrain.models';

/**
 * A player's phone. While writing it is the answer sheet, saved as you type, with a few seconds after the
 * buzzer to finish the answer you're on. While checking it shows everyone's answers so you can challenge
 * one, and the vote when someone does. Then your score. With no Table screen, the host runs the round here.
 */
@Component({
    selector: 'app-scatterbrain-hand',
    standalone: true,
    imports: [CommonModule, FormsModule, ScatterbrainRulesComponent],
    templateUrl: './scatterbrain-hand.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./scatterbrain-hand.component.scss']
})
export class ScatterbrainHandComponent implements OnInit, OnChanges {
    @Input() room?: Room;
    @Input() myConnectionId: string = '';
    @Input() isHost: boolean = false;
    @Input() isHand: boolean = true;
    @Input() isScreen: boolean = false;
    @Input() isTable: boolean = false;
    @Input() set playerId(v: string) {
        if (v) this.myConnectionId = v;
    }

    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

    private readonly signalRService = inject(SignalRService);
    private readonly chrome = inject(GameChromeService, { optional: true });
    private readonly destroyRef = inject(DestroyRef);

    readonly markLabels = MARK_LABELS;
    protected now = serverNow();
    protected focusedIndex: number | null = null;
    private dirty = false;
    private lastSend = 0;
    answers: string[] = [];
    isSubmitting = false;

    get clock() { return scatterbrainClock(this.room, this.now); }
    get phase(): ScatterbrainPhase { return phaseOf(this.room); }
    get letter(): string { return stateOf(this.room)?.currentLetter ?? '?'; }
    get categories(): string[] { return stateOf(this.room)?.categories ?? []; }
    get challenge(): ScatterbrainChallenge | null { return stateOf(this.room)?.activeChallenge ?? null; }
    get filled(): number { return this.answers.filter(a => !!a?.trim()).length; }

    ngOnInit() {
        this.chrome?.rules.set(this.rules);
        this.initAnswers();
        this.publish();
        timer(0, 150).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.tick());
    }

    ngOnChanges(changes: SimpleChanges) {
        const previous = changes['room']?.previousValue as Room | undefined;
        const current = changes['room']?.currentValue as Room | undefined;
        if (current && (current.code !== previous?.code || current.roundNumber !== previous?.roundNumber ||
            current.roundStartTime !== previous?.roundStartTime ||
            current.gameData?.categories?.length !== previous?.gameData?.categories?.length)) {
            this.initAnswers();
        }
        if (changes['room']) this.publish();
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

    // ---- Writing ---------------------------------------------------------------------------------------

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

    initAnswers() {
        this.focusedIndex = null;
        this.dirty = false;
        this.lastSend = 0;
        const existing = this.room?.playerAnswers?.[this.myConnectionId];
        this.answers = this.categories.map((_, i) => existing?.[i] ?? '');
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

    pauseGame() {
        this.signalRService.pauseGame().catch(error => console.error(error));
    }

    resumeGame() {
        this.signalRService.resumeGame().catch(error => console.error(error));
    }

    /** The host stops writing early. Everyone gets the same few seconds to finish the answer they're on. */
    endWriting() {
        if (!this.isHost || this.phase !== 'Writing') return;
        if (this.dirty) void this.submitAnswers();
        this.signalRService.sendGameAction('NEXT_PHASE', {});
    }

    // ---- Checking -------------------------------------------------------------------------------------

    rows(index: number): AnswerRow[] { return rowsFor(this.room, index, this.myConnectionId); }

    canChallenge(row: AnswerRow): boolean {
        return this.phase === 'Validation' && !this.challenge && !row.isMe && !!row.answer;
    }

    challengeWord(row: AnswerRow, categoryIndex: number) {
        if (!this.canChallenge(row)) return;
        this.signalRService.sendGameAction('CHALLENGE_WORD', { targetPlayerId: row.playerId, categoryIndex });
    }

    toggleVeto(row: AnswerRow, categoryIndex: number) {
        if (!this.isHost || this.phase !== 'Validation' || !row.answer || this.isChallenged(row.playerId, categoryIndex)) return;
        this.signalRService.sendGameAction('TOGGLE_VETO', { targetPlayerId: row.playerId, categoryIndex });
    }

    isChallenged(playerId: string, categoryIndex: number): boolean {
        return this.challenge?.targetPlayerId === playerId && this.challenge?.categoryIndex === categoryIndex;
    }

    voteChallenge(approve: boolean) {
        this.signalRService.sendGameAction('VOTE_WORD', { approve });
    }

    hasVoted(): boolean {
        return this.myVote() !== undefined;
    }

    myVote(): boolean | undefined {
        return this.challenge?.votes?.[this.myConnectionId];
    }

    get challengedAnswer(): string {
        const c = this.challenge;
        return c ? answerOf(this.room, c.targetPlayerId, c.categoryIndex) : '';
    }

    get challengedCategory(): string {
        const c = this.challenge;
        return c ? this.categories[c.categoryIndex] ?? '' : '';
    }

    nameOf(playerId: string | undefined): string {
        return this.room?.players?.find(p => p.connectionId === playerId)?.name ?? 'Someone';
    }

    get voteCount(): number { return Object.keys(this.challenge?.votes ?? {}).length; }
    get voterCount(): number { return voters(this.room).length; }

    closeVote() {
        if (this.isHost) this.signalRService.sendGameAction('RESOLVE_CHALLENGE', {});
    }

    scoreRound() {
        if (!this.isHost || this.phase !== 'Validation' || this.challenge) return;
        this.signalRService.sendGameAction('NEXT_PHASE', {});
    }

    // ---- Results --------------------------------------------------------------------------------------

    get standings(): Standing[] { return standingsFor(this.room, this.myConnectionId); }
    get myRoundScore(): number { return this.room?.roundScores?.[this.myConnectionId] ?? 0; }
    get myTotal(): number { return this.room?.players?.find(p => p.connectionId === this.myConnectionId)?.score ?? 0; }
    get myPlace(): number { return this.standings.findIndex(s => s.isMe) + 1; }

    myRow(index: number): AnswerRow | undefined {
        return this.rows(index).find(r => r.isMe);
    }

    badgeClass(mark: ScatterbrainMark): string {
        switch (mark) {
            case 'Unique': return 'text-bg-success';
            case 'Duplicate': return 'text-bg-warning';
            case 'WrongLetter':
            case 'Vetoed': return 'text-bg-danger';
            default: return 'text-bg-secondary';
        }
    }

    trackByIndex(index: number): number { return index; }
}
