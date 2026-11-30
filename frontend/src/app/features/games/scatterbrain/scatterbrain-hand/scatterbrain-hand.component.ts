import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, Input, OnChanges, OnInit, SimpleChanges, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SignalRService, Room } from '../../../../services/signalr.service';
import { serverNow } from '../../../../shared/server-clock';
import { GameChromeService, playersAsEntries } from '../../../game-room/services/game-chrome.service';
import { ScatterbrainRulesComponent } from '../scatterbrain-rules/scatterbrain-rules.component';
import {
    AnswerRow, MARK_LABELS, ScatterbrainChallenge, ScatterbrainMark, ScatterbrainPhase, Standing, answerOf, phaseOf, progressFor,
    rowsFor, standingsFor, stateOf, statusFor, voters
} from '../scatterbrain.models';

/**
 * A player's phone. While writing it is the answer sheet, saved as you type. While checking it shows
 * everyone's answers so you can challenge one, and the vote when someone does. Then your score.
 * With no Table screen in the room, the host runs the whole round from here.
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
    /** How long typing pauses before the sheet is saved. */
    static readonly SAVE_DELAY_MS = 600;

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
    private readonly changeDetector = inject(ChangeDetectorRef);
    private readonly destroyRef = inject(DestroyRef);

    readonly markLabels = MARK_LABELS;
    answers: string[] = [];
    saving = false;
    private roundKey = '';
    private lastSent = '';
    private saveTimer: ReturnType<typeof setTimeout> | null = null;
    private flushedFor: string | null = null;

    get phase(): ScatterbrainPhase { return phaseOf(this.room); }
    get letter(): string { return stateOf(this.room)?.currentLetter ?? '?'; }
    get categories(): string[] { return stateOf(this.room)?.categories ?? []; }
    get challenge(): ScatterbrainChallenge | null { return stateOf(this.room)?.activeChallenge ?? null; }
    get filled(): number { return this.answers.filter(a => !!a?.trim()).length; }
    get saved(): boolean { return this.lastSent === JSON.stringify(this.cleanAnswers()); }

    ngOnInit() {
        this.chrome?.rules.set(this.rules);
        const clock = setInterval(() => this.watchClock(), 500);
        this.destroyRef.onDestroy(() => {
            clearInterval(clock);
            if (this.saveTimer) clearTimeout(this.saveTimer);
        });
        this.sync();
    }

    ngOnChanges(changes: SimpleChanges) {
        if (changes['room']) this.sync();
    }

    private sync() {
        const key = `${this.room?.roundNumber ?? 0}:${stateOf(this.room)?.currentLetter ?? ''}:${this.categories.length}`;
        if (key !== this.roundKey) {
            this.roundKey = key;
            this.initAnswers();
        }
        this.chrome?.publish({
            status: statusFor(this.room),
            progress: progressFor(this.room),
            scores: this.room ? playersAsEntries(this.room, undefined, this.myConnectionId) : null,
            autoEndRound: this.phase === 'Writing'
        });
    }

    initAnswers() {
        const existing = this.room?.playerAnswers?.[this.myConnectionId];
        this.answers = this.categories.map((_, i) => existing?.[i] ?? '');
        this.lastSent = existing ? JSON.stringify(this.cleanAnswers()) : '';
    }

    // ---- Writing ---------------------------------------------------------------------------------------

    onAnswerChange(index: number, value: string) {
        this.answers[index] = value;
        if (this.saveTimer) clearTimeout(this.saveTimer);
        this.saveTimer = setTimeout(() => this.submitAnswers(), ScatterbrainHandComponent.SAVE_DELAY_MS);
    }

    submitAnswers() {
        if (this.saveTimer) {
            clearTimeout(this.saveTimer);
            this.saveTimer = null;
        }
        if (this.phase !== 'Writing') return;
        const clean = this.cleanAnswers();
        const payload = JSON.stringify(clean);
        if (payload === this.lastSent) return;
        this.lastSent = payload;
        this.signalRService.submitAnswers(clean);
    }

    /** At the buzzer, send whatever is on the sheet so the last answers count. */
    private watchClock() {
        const end = this.room?.roundEndTime;
        if (!end || this.phase !== 'Writing' || this.room?.isPaused || this.flushedFor === end) return;
        if (serverNow() >= Date.parse(end) - 250) {
            this.flushedFor = end;
            this.submitAnswers();
            this.changeDetector.markForCheck();
        }
    }

    private cleanAnswers(): string[] {
        return this.answers.map(a => (a ?? '').trim());
    }

    startChecking() {
        if (!this.isHost || this.phase !== 'Writing') return;
        this.submitAnswers();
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
