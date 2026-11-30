import { Room } from '../../../services/signalr.service';
import { TableauEntry } from '../../game-room/services/game-chrome.service';
import { serverNow } from '../../../shared/server-clock';

/** Mirrors PictophoneState in PictophoneService.cs. */
export type PictophonePhase = 'Lobby' | 'Prompting' | 'Drawing' | 'Guessing' | 'Reveal' | 'GameOver';

export interface PictophonePage {
    type: 'Text' | 'Drawing' | number;
    /** Text, or an image data URL. Empty when nothing was drawn. */
    content: string;
    authorId: string;
    stars: string[];
}

export interface PictophoneBook {
    id: string;
    ownerId: string;
    currentHolderId: string;
    pages: PictophonePage[];
}

export interface PictophoneState {
    phase: PictophonePhase;
    seatOrder: string[];
    names: Record<string, string>;
    books: PictophoneBook[];
    pendingNextPhase: string[];
    roundIndex: number;
    totalRounds: number;
    drawSeconds: number;
    writeSeconds: number;
    scores: Record<string, number>;
    showcaseBookIndex: number;
    showcasePageIndex: number;
}

/** How long after the clock runs out a phone waits before asking the server to hand in everyone's pages. */
export const TICK_GRACE_MS = 3500;

export function isMakingPages(phase: PictophonePhase | undefined): boolean {
    return phase === 'Prompting' || phase === 'Drawing' || phase === 'Guessing';
}

export function isDrawingPage(page: PictophonePage | null | undefined): boolean {
    return page?.type === 'Drawing' || page?.type === 1;
}

export function nameOf(state: PictophoneState | null | undefined, id: string, room?: Room | null): string {
    return state?.names?.[id] || room?.players?.find(p => p.connectionId === id)?.name || 'Someone';
}

export function isSeated(state: PictophoneState | null | undefined, id: string): boolean {
    return !!state?.seatOrder?.includes(id);
}

export function heldBook(state: PictophoneState | null | undefined, id: string): PictophoneBook | null {
    return state?.books?.find(b => b.currentHolderId === id) ?? null;
}

/** The page a player is answering: the last page of the book in their hands. */
export function previousPage(state: PictophoneState | null | undefined, id: string): PictophonePage | null {
    const book = heldBook(state, id);
    return book?.pages?.length ? book.pages[book.pages.length - 1] : null;
}

export function hasHandedIn(state: PictophoneState | null | undefined, id: string): boolean {
    return !!state?.pendingNextPhase?.includes(id);
}

export function showcaseBook(state: PictophoneState | null | undefined): PictophoneBook | null {
    if (!state || state.showcaseBookIndex < 0) return null;
    return state.books?.[state.showcaseBookIndex] ?? null;
}

export function showcasePage(state: PictophoneState | null | undefined): PictophonePage | null {
    const book = showcaseBook(state);
    if (!book || !state || state.showcasePageIndex < 0) return null;
    return book.pages?.[state.showcasePageIndex] ?? null;
}

/** True once the showcase is on the last page of the last book. */
export function isLastPage(state: PictophoneState | null | undefined): boolean {
    if (!state?.books?.length) return true;
    const book = showcaseBook(state);
    return state.showcaseBookIndex >= state.books.length - 1 && state.showcasePageIndex >= (book?.pages.length ?? 1) - 1;
}

export function isFirstPage(state: PictophoneState | null | undefined): boolean {
    return !state || (state.showcaseBookIndex <= 0 && state.showcasePageIndex <= 0);
}

/** What the current phase asks for, in a few words. */
export function phaseTitle(phase: PictophonePhase | undefined): string {
    switch (phase) {
        case 'Prompting': return 'Write a prompt';
        case 'Drawing': return 'Draw it';
        case 'Guessing': return 'Guess the drawing';
        case 'Reveal': return 'The books';
        case 'GameOver': return 'Game over';
        default: return 'Get ready';
    }
}

export function pictophoneStatus(state: PictophoneState | null | undefined, room?: Room | null): string {
    if (!state) return '';
    if (state.phase === 'Reveal') {
        const book = showcaseBook(state);
        return book ? `${nameOf(state, book.ownerId, room)}'s book` : 'The books';
    }
    if (state.phase === 'GameOver') {
        const top = topScorers(state);
        return top.length && (state.scores[top[0]] ?? 0) > 0
            ? `Most stars: ${top.map(id => nameOf(state, id, room)).join(' and ')}`
            : 'Game over';
    }
    return phaseTitle(state.phase);
}

export function pictophoneProgress(state: PictophoneState | null | undefined): string {
    if (!state) return '';
    if (isMakingPages(state.phase)) return `Page ${state.roundIndex + 1} of ${state.totalRounds}`;
    if (state.phase === 'Reveal' && state.books.length) return `Book ${state.showcaseBookIndex + 1} of ${state.books.length}`;
    return '';
}

/** Seated players with the stars their pages have earned, most first. */
export function pictophoneEntries(state: PictophoneState | null | undefined, room?: Room | null, myId?: string): TableauEntry[] {
    if (!state?.seatOrder) return [];
    return state.seatOrder
        .map(id => ({ id, name: nameOf(state, id, room), score: state.scores?.[id] ?? 0, isMe: id === myId }))
        .sort((a, b) => (b.score as number) - (a.score as number));
}

export function topScorers(state: PictophoneState): string[] {
    const best = Math.max(0, ...state.seatOrder.map(id => state.scores?.[id] ?? 0));
    return state.seatOrder.filter(id => (state.scores?.[id] ?? 0) === best);
}

/** The page with the most stars, for the last screen. Earlier pages win ties. */
export function favouritePage(state: PictophoneState | null | undefined): { book: PictophoneBook; page: PictophonePage } | null {
    let best: { book: PictophoneBook; page: PictophonePage } | null = null;
    for (const book of state?.books ?? []) {
        for (const page of book.pages) {
            if (page.stars.length > 0 && (!best || page.stars.length > best.page.stars.length)) best = { book, page };
        }
    }
    return best;
}

/** Seconds left on this page's clock, by the server's time. */
export function secondsLeft(room: Room | null | undefined, now = serverNow()): number | null {
    if (!room?.roundEndTime || room.isPaused) return null;
    return Math.max(0, Math.ceil((new Date(room.roundEndTime).getTime() - now) / 1000));
}

/**
 * Asks the server to hand in everyone's pages once time and its grace are up, so a phone that dropped
 * can't stall the table. At most once every two seconds; the server ignores early or repeated ticks.
 */
export class PictophoneTicker {
    private lastSentAt = 0;

    due(room: Room | null | undefined, now = serverNow()): boolean {
        const state = room?.gameData as PictophoneState | undefined;
        if (!room?.roundEndTime || room.isPaused || !isMakingPages(state?.phase)) return false;
        if (now < new Date(room.roundEndTime).getTime() + TICK_GRACE_MS) return false;
        if (now - this.lastSentAt < 2000) return false;
        this.lastSentAt = now;
        return true;
    }
}
