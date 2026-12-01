import { ChangeDetectionStrategy, Component, Input, OnChanges, OnDestroy, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';
import { PictophoneResultsComponent } from '../pictophone-results/pictophone-results.component';
import { PictophoneRulesComponent } from '../pictophone-rules/pictophone-rules.component';
import {
    PictophoneState, PictophoneTicker, favouritePage, hasHandedIn, isDrawingPage, isMakingPages, nameOf,
    phaseTitle, pictophoneEntries, pictophoneProgress, pictophoneStatus
} from '../pictophone.models';

/**
 * Pictophone's Table: who has handed in their page while phones write and draw,
 * then the big-screen showcase of every book, then the final stars.
 */
@Component({
    selector: 'app-pictophone-game',
    standalone: true,
    imports: [CommonModule, PictophoneResultsComponent, PictophoneRulesComponent, TableauRingComponent],
    templateUrl: './pictophone-game.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./pictophone-game.component.scss']
})
export class PictophoneGameComponent implements OnInit, OnChanges, OnDestroy {
    private readonly signalR = inject(SignalRService);
    private readonly chrome = inject(GameChromeService);
    @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

    @Input() room?: Room;
    @Input() myConnectionId = '';
    @Input() isHost = false;
    @Input() isCreator = false;
    @Input() isHand = false;
    @Input() isScreen = true;
    @Input() isTable = true;

    protected readonly isDrawing = isDrawingPage;
    protected readonly phaseTitle = phaseTitle;
    private readonly ticker = new PictophoneTicker();
    private timer?: ReturnType<typeof setInterval>;

    get state(): PictophoneState | null {
        return (this.room?.gameData as PictophoneState) ?? null;
    }

    get makingPages(): boolean { return isMakingPages(this.state?.phase); }

    /** Seated players and whether this page is in. */
    get seats(): { id: string; name: string; done: boolean }[] {
        const state = this.state;
        return (state?.seatOrder ?? []).map(id => ({ id, name: nameOf(state, id, this.room), done: hasHandedIn(state, id) }));
    }

    get doneCount(): number { return this.seats.filter(s => s.done).length; }

    get instruction(): string {
        switch (this.state?.phase) {
            case 'Prompting': return 'Write something fun to draw on your phone.';
            case 'Drawing': return 'Draw the sentence on your phone.';
            case 'Guessing': return 'Write what you think the drawing shows.';
            default: return '';
        }
    }

    get entries(): TableauEntry[] { return pictophoneEntries(this.state, this.room, this.myConnectionId); }
    get favourite() { return favouritePage(this.state); }
    name(id: string): string { return nameOf(this.state, id, this.room); }

    ngOnInit(): void {
        this.chrome.rules.set(this.rules);
        this.timer = setInterval(() => this.tick(), 1000);
    }

    ngOnChanges(): void {
        const state = this.state;
        this.chrome.publish({
            status: pictophoneStatus(state, this.room),
            progress: pictophoneProgress(state),
            scores: state?.phase === 'Reveal' || state?.phase === 'GameOver' ? this.entries : null,
            ended: state?.phase === 'GameOver'
        });
    }

    ngOnDestroy(): void {
        if (this.timer) clearInterval(this.timer);
    }

    /** Once a page's time is up, ask the server to hand in what everyone has. */
    tick(now?: number): void {
        if (this.ticker.due(this.room, now)) this.signalR.sendGameAction('TICK', null);
    }

    moveOn() { this.signalR.sendGameAction('FORCE_NEXT_PHASE', null); }
    revealNext() { this.signalR.sendGameAction('REVEAL_NEXT', null); }
    revealPrevious() { this.signalR.sendGameAction('REVEAL_PREVIOUS', null); }
    finish() { this.signalR.sendGameAction('FINISH', null); }
}
