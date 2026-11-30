import {
    PictophoneTicker, TICK_GRACE_MS, favouritePage, isLastPage, pictophoneEntries, pictophoneProgress,
    pictophoneStatus, previousPage, secondsLeft
} from './pictophone.models';
import { pictophoneRoom, pictophoneState, revealState } from './pictophone.testing';

describe('pictophone models', () => {
    it('gives each player the last page of the book they hold', () => {
        expect(previousPage(pictophoneState(), 'p2')?.content).toBe('A shy volcano');
        expect(previousPage(pictophoneState(), 'nobody')).toBeNull();
    });

    it('describes the phase and the page count for the game bar', () => {
        expect(pictophoneStatus(pictophoneState())).toBe('Draw it');
        expect(pictophoneProgress(pictophoneState())).toBe('Page 2 of 3');
        expect(pictophoneStatus(revealState({ showcaseBookIndex: 1 }))).toBe("Grandma's book");
        expect(pictophoneProgress(revealState({ showcaseBookIndex: 1 }))).toBe('Book 2 of 3');
    });

    it('names the most starred players when the game is over', () => {
        const state = revealState({ phase: 'GameOver', scores: { p1: 2, p2: 2, p3: 0 } });
        expect(pictophoneStatus(state)).toBe('Most stars: Isaac and Grandma');
        expect(pictophoneStatus(revealState({ phase: 'GameOver' }))).toBe('Game over');
        expect(pictophoneEntries(state).map(e => e.id)).toEqual(['p1', 'p2', 'p3']);
    });

    it('knows the last page of the last book', () => {
        expect(isLastPage(revealState())).toBeFalse();
        expect(isLastPage(revealState({ showcaseBookIndex: 2, showcasePageIndex: 2 }))).toBeTrue();
    });

    it('picks the page with the most stars', () => {
        const state = revealState();
        state.books[1].pages[1].stars = ['p1', 'p3'];
        state.books[0].pages[2].stars = ['p2'];
        expect(favouritePage(state)?.page.authorId).toBe('p3');
        expect(favouritePage(revealState())).toBeNull();
    });

    it('counts down by the server clock and stops while paused', () => {
        const now = Date.parse('2026-11-29T20:00:00Z');
        const room = pictophoneRoom(pictophoneState(), true, new Date(now + 10_500).toISOString());
        expect(secondsLeft(room, now)).toBe(11);
        room.isPaused = true;
        expect(secondsLeft(room, now)).toBeNull();
    });

    it('ticks only after the grace, and not twice in a row', () => {
        const now = Date.parse('2026-11-29T20:00:00Z');
        const room = pictophoneRoom(pictophoneState(), true, new Date(now).toISOString());
        const ticker = new PictophoneTicker();
        expect(ticker.due(room, now + 1000)).toBeFalse();
        expect(ticker.due(room, now + TICK_GRACE_MS)).toBeTrue();
        expect(ticker.due(room, now + TICK_GRACE_MS + 500)).toBeFalse();
        expect(ticker.due(room, now + TICK_GRACE_MS + 2500)).toBeTrue();
        expect(new PictophoneTicker().due(pictophoneRoom(revealState(), true, new Date(now).toISOString()), now + 60_000)).toBeFalse();
    });
});
