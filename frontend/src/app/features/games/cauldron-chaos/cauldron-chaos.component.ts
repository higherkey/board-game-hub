import { ChangeDetectionStrategy, ChangeDetectorRef, Component, inject, Input, OnChanges, OnDestroy, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';
import {
    CauldronControl, CauldronOrder, CauldronPreset, CauldronRoom, CauldronSeat, CauldronState,
    DIAL_MAX, FRIENDLY_LEVELS, MIN_PLAYERS, PRESETS, orderText, seatReads
} from './cauldron-chaos.models';

/**
 * Cauldron Chaos: the Table shows the cauldron and the team's meters; each Hand shows its own panel and the order
 * it has to shout. One component serves both, like Yacht, chosen by isScreen.
 */
@Component({
    selector: 'app-cauldron-chaos',
    standalone: true,
    imports: [],
    templateUrl: './cauldron-chaos.component.html',
    styleUrl: './cauldron-chaos.component.scss',
    changeDetection: ChangeDetectionStrategy.Eager
})
export class CauldronChaosComponent implements OnInit, OnChanges, OnDestroy {
    private readonly signalr = inject(SignalRService);
    private readonly chrome = inject(GameChromeService);
    private readonly cdr = inject(ChangeDetectorRef);
    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

    @Input() room?: CauldronRoom;
    @Input() myConnectionId = '';
    @Input() isHost = false;
    @Input() isScreen = false;
    @Input() isTable = false;
    @Input() isHand = true;

    readonly presets = PRESETS;
    readonly dialSteps = Array.from({ length: DIAL_MAX + 1 }, (_, i) => i);
    readonly orderText = orderText;
    readonly friendlyLevels = FRIENDLY_LEVELS;
    rematchPending = false;

    /** Local deadlines per order id, so a phone with a wrong clock still counts down the right number of seconds. */
    private readonly deadlines = new Map<string, number>();
    private readonly nudged = new Set<string>();
    private timer?: ReturnType<typeof setInterval>;
    now = Date.now();

    get state(): CauldronState | undefined { return this.room?.gameData; }
    get mySeat(): CauldronSeat | undefined { return this.state?.seats.find(s => s.playerId === this.myConnectionId); }
    get iRead(): boolean { const state = this.state, seat = this.mySeat; return !state || !seat || seatReads(state, seat); }
    get myOrder(): CauldronOrder | null | undefined { return this.mySeat?.order; }
    get hands(): CauldronRoom['players'] { return (this.room?.players ?? []).filter(p => !p.isScreen); }
    get hasTable(): boolean { return (this.room?.players ?? []).some(p => p.isScreen); }
    /** The Table runs setup; with no Table the host's phone does. */
    get canRunSetup(): boolean { return this.isScreen || (this.isHost && !this.hasTable); }
    get canBegin(): boolean { return this.canRunSetup && this.hands.length >= MIN_PLAYERS && this.state?.phase === 'Setup'; }
    get fill(): number { const s = this.state; return s && s.target > 0 ? Math.min(100, Math.round(100 * s.progress / s.target)) : 0; }
    get stabilityPercent(): number { const s = this.state; return s && s.maxStability > 0 ? Math.round(100 * s.stability / s.maxStability) : 100; }
    get friendly(): boolean { return this.state?.preset !== 'Readers'; }

    get status(): string {
        const state = this.state;
        if (!state) return 'Lighting the fire…';
        switch (state.phase) {
            case 'Setup': return 'Pick reading or pictures, then start brewing';
            case 'Brewing': return `Level ${state.level}: shout your order!`;
            case 'LevelUp': return `Level ${state.level} brewed!`;
            default: return state.boiledOver
                ? `The cauldron boiled over after ${this.levelsText(state.levelsCleared)}`
                : `Potion complete! ${this.levelsText(state.levelsCleared)} brewed`;
        }
    }

    get progress(): string {
        const state = this.state;
        if (state?.phase !== 'Brewing') return '';
        return `${state.progress} of ${state.target} orders`;
    }

    levelsText(levels: number): string { return `${levels} ${levels === 1 ? 'level' : 'levels'}`; }

    playerName(id: string): string { return this.room?.players.find(p => p.connectionId === id)?.name ?? 'Player'; }

    choiceFor(id: string): 'reads' | 'pictures' | 'unsure' {
        const state = this.state;
        const seat = state?.seats.find(s => s.playerId === id);
        if (!state || !seat) return 'unsure';
        if (state.preset === 'Mixed' && !seat.hasChosen) return 'unsure';
        return seatReads(state, seat) ? 'reads' : 'pictures';
    }

    /** Seconds left on an order, counted from when this phone first saw it. */
    secondsLeft(order: CauldronOrder): number {
        return Math.max(0, Math.ceil((this.deadline(order) - this.now) / 1000));
    }

    timeFraction(order: CauldronOrder): number {
        const total = Math.max(1, order.seconds * 1000);
        return Math.max(0, Math.min(1, (this.deadline(order) - this.now) / total));
    }

    private deadline(order: CauldronOrder): number {
        let deadline = this.deadlines.get(order.id);
        if (deadline === undefined) {
            const length = Date.parse(order.expiresAt) - Date.parse(order.issuedAt);
            deadline = Date.now() + (Number.isFinite(length) && length > 0 ? length : order.seconds * 1000);
            this.deadlines.set(order.id, deadline);
        }
        return deadline;
    }

    ngOnInit(): void {
        this.chrome.rules.set(this.rules);
        this.timer = setInterval(() => this.onTick(), 250);
    }

    ngOnChanges(): void {
        const state = this.state;
        if (state?.phase !== 'GameOver') this.rematchPending = false;
        // Forget deadlines for orders that are gone.
        const live = new Set((state?.seats ?? []).map(s => s.order?.id).filter((id): id is string => !!id));
        for (const id of [...this.deadlines.keys()]) if (!live.has(id)) this.deadlines.delete(id);
        for (const seat of state?.seats ?? []) if (seat.order) this.deadline(seat.order);
        this.chrome.publish({ status: this.status, progress: this.progress, ended: state?.phase === 'GameOver' });
    }

    ngOnDestroy(): void {
        if (this.timer) clearInterval(this.timer);
    }

    /** Redraws the timers; when my order runs out, nudges the server once in case its own tick is late. */
    onTick(): void {
        this.now = Date.now();
        const order = this.myOrder;
        if (order && !this.isScreen && this.state?.phase === 'Brewing' && this.secondsLeft(order) === 0 && !this.nudged.has(order.id)) {
            this.nudged.add(order.id);
            this.signalr.sendGameAction('TICK', {});
        }
        this.cdr.markForCheck();
    }

    private get playing(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }

    chooseReading(reads: boolean): void {
        if (this.isScreen || !this.playing || this.state?.phase !== 'Setup' || this.state.preset !== 'Mixed') return;
        this.signalr.sendGameAction('SET_READER', { reads });
    }

    choosePreset(preset: CauldronPreset): void {
        if (!this.canRunSetup || !this.playing || this.state?.phase !== 'Setup') return;
        this.signalr.sendGameAction('SET_PRESET', { preset });
    }

    begin(): void {
        if (!this.canBegin || !this.playing) return;
        this.signalr.sendGameAction('BEGIN', {});
    }

    press(control: CauldronControl): void {
        if (this.isScreen || !this.playing || this.state?.phase !== 'Brewing') return;
        if (control.kind === 'Switch') this.signalr.sendGameAction('OPERATE', { controlId: control.id, value: control.value === 1 ? 0 : 1 });
        else this.signalr.sendGameAction('OPERATE', { controlId: control.id });
    }

    turn(control: CauldronControl, value: number): void {
        if (this.isScreen || !this.playing || this.state?.phase !== 'Brewing' || control.value === value) return;
        this.signalr.sendGameAction('OPERATE', { controlId: control.id, value });
    }

    playAgain(): void {
        if (this.rematchPending || this.state?.phase !== 'GameOver') return;
        this.rematchPending = true;
        this.signalr.playAgain().catch(() => {
            this.rematchPending = false;
            this.cdr.markForCheck();
        });
    }
}
