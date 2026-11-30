import { ChangeDetectionStrategy, Component, Input, OnChanges, OnDestroy, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Observable, timer } from 'rxjs';
import { map } from 'rxjs/operators';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';
import { PictophoneInputComponent } from '../pictophone-input/pictophone-input.component';
import { PictophoneDrawingComponent } from '../pictophone-drawing/pictophone-drawing.component';
import { PictophoneResultsComponent } from '../pictophone-results/pictophone-results.component';
import { PictophoneRulesComponent } from '../pictophone-rules/pictophone-rules.component';
import {
    PictophonePage, PictophoneState, PictophoneTicker, hasHandedIn, isMakingPages, isSeated, pictophoneEntries,
    pictophoneProgress, pictophoneStatus, previousPage, secondsLeft
} from '../pictophone.models';

/** Pictophone on a phone: write or draw your page, then star pages while the books are shown. */
@Component({
    selector: 'app-pictophone-hand',
    standalone: true,
    imports: [CommonModule, PictophoneInputComponent, PictophoneDrawingComponent, PictophoneResultsComponent, PictophoneRulesComponent, TableauRingComponent],
    templateUrl: './pictophone-hand.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./pictophone-hand.component.scss']
})
export class PictophoneHandComponent implements OnInit, OnChanges, OnDestroy {
    private readonly signalR = inject(SignalRService);
    private readonly chrome = inject(GameChromeService);
    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

    @Input() room?: Room;
    @Input() myConnectionId: string = '';
    @Input() isHost: boolean = false;
    @Input() isHand: boolean = true;
    @Input() isScreen: boolean = false;
    @Input() set playerId(v: string) {
        if (v) this.myConnectionId = v;
    }

    /** Seconds left on this page, for handing in what you have when time runs out. The room's game bar shows the clock. */
    readonly timeLeft$: Observable<number | null> = timer(0, 1000).pipe(map(() => secondsLeft(this.room)));
    private readonly ticker = new PictophoneTicker();
    private tickTimer?: ReturnType<typeof setInterval>;

    get state(): PictophoneState | null {
        return (this.room?.gameData as PictophoneState) ?? null;
    }

    get makingPages(): boolean { return isMakingPages(this.state?.phase); }
    get seated(): boolean { return isSeated(this.state, this.myConnectionId); }
    get handedIn(): boolean { return hasHandedIn(this.state, this.myConnectionId); }
    get previous(): PictophonePage | null { return previousPage(this.state, this.myConnectionId); }
    /** With a Table in the room the TV has the big picture, so the phone shows a compact page to star. */
    get hasTable(): boolean { return !!this.room?.players?.some(p => p.isScreen); }
    get entries(): TableauEntry[] { return pictophoneEntries(this.state, this.room, this.myConnectionId); }
    /** Rebuilds the page editor for each new page, so nothing carries over from the last one. */
    get pageKey(): string { return `${this.state?.phase}-${this.state?.roundIndex}`; }

    ngOnInit(): void {
        // A Table publishes the room chrome when there is one.
        if (!this.hasTable) this.chrome.rules.set(this.rules);
        this.tickTimer = setInterval(() => this.tick(), 1000);
    }

    ngOnChanges(): void {
        if (this.hasTable) return;
        const state = this.state;
        this.chrome.rules.set(this.rules);
        this.chrome.publish({
            status: pictophoneStatus(state, this.room),
            progress: pictophoneProgress(state),
            scores: state?.phase === 'Reveal' || state?.phase === 'GameOver' ? this.entries : null,
            ended: state?.phase === 'GameOver'
        });
    }

    ngOnDestroy(): void {
        if (this.tickTimer) clearInterval(this.tickTimer);
    }

    /** Once a page's time is up, ask the server to hand in what everyone has, so a dropped phone can't stall the game. */
    tick(now?: number): void {
        if (this.ticker.due(this.room, now)) this.signalR.sendGameAction('TICK', null);
    }

    onDraftChanged(content: string) {
        this.signalR.submitPictophoneDraft(content);
    }

    onSubmit(content: string) {
        this.signalR.submitPictophonePage(content);
    }

    onStarPage(event: { bookIndex: number, pageIndex: number }) {
        if (this.room) this.signalR.starPictophonePage(this.room.code, event.bookIndex, event.pageIndex).catch(error => console.error(error));
    }

    moveOn() { this.signalR.sendGameAction('FORCE_NEXT_PHASE', null); }
    revealNext() { this.signalR.sendGameAction('REVEAL_NEXT', null); }
    revealPrevious() { this.signalR.sendGameAction('REVEAL_PREVIOUS', null); }
    finish() { this.signalR.sendGameAction('FINISH', null); }
}
