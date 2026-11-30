import { Component, Input, Output, EventEmitter, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Room } from '../../../../services/signalr.service';
import {
    PictophonePage, PictophoneState, isDrawingPage, isFirstPage, isLastPage, nameOf, showcaseBook, showcasePage
} from '../pictophone.models';

/**
 * The showcase: one page of one book at a time, with its author and stars.
 * On the Table it is the big picture; on a phone beside a Table it is `compact`, just enough to star the page.
 */
@Component({
    selector: 'app-pictophone-results',
    standalone: true,
    imports: [CommonModule],
    templateUrl: './pictophone-results.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./pictophone-results.component.scss']
})
export class PictophoneResultsComponent {
    @Input() state: PictophoneState | null = null;
    @Input() room: Room | null = null;
    @Input() isHost = false;
    @Input() myConnectionId = '';
    /** A phone beside a Table: the page is small and the star is the main thing. */
    @Input() compact = false;
    /** The Table shows pages but has no star of its own. */
    @Input() canStar = true;

    @Output() revealNext = new EventEmitter<void>();
    @Output() revealPrevious = new EventEmitter<void>();
    @Output() finish = new EventEmitter<void>();
    @Output() starPage = new EventEmitter<{ bookIndex: number, pageIndex: number }>();

    protected readonly isDrawing = isDrawingPage;

    get page(): PictophonePage | null { return showcasePage(this.state); }
    get ownerName(): string {
        const book = showcaseBook(this.state);
        return book ? nameOf(this.state, book.ownerId, this.room) : '';
    }
    get authorName(): string { return this.page ? nameOf(this.state, this.page.authorId, this.room) : ''; }
    get pageCount(): number { return showcaseBook(this.state)?.pages.length ?? 0; }
    get isLast(): boolean { return isLastPage(this.state); }
    get isFirst(): boolean { return isFirstPage(this.state); }
    get isMine(): boolean { return this.page?.authorId === this.myConnectionId; }
    get hasStarred(): boolean { return !!this.page?.stars?.includes(this.myConnectionId); }
    get starCount(): number { return this.page?.stars?.length ?? 0; }

    toggleStar() {
        if (!this.state || !this.page || this.isMine) return;
        this.starPage.emit({ bookIndex: this.state.showcaseBookIndex, pageIndex: this.state.showcasePageIndex });
    }
}
