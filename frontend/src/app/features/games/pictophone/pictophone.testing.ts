import { Room } from '../../../services/signalr.service';
import { PictophoneState } from './pictophone.models';

/** Test fixtures for Pictophone specs: three players, an optional Table, and books part way round. */
export const PNG = 'data:image/png;base64,iVBORw0KGgo=';

export function pictophoneState(overrides: Partial<PictophoneState> = {}): PictophoneState {
    return {
        phase: 'Drawing',
        seatOrder: ['p1', 'p2', 'p3'],
        names: { p1: 'Isaac', p2: 'Grandma', p3: 'Mia' },
        books: [
            { id: 'b1', ownerId: 'p1', currentHolderId: 'p2', pages: [{ type: 'Text', content: 'A shy volcano', authorId: 'p1', stars: [] }] },
            { id: 'b2', ownerId: 'p2', currentHolderId: 'p3', pages: [{ type: 'Text', content: 'Robot butler', authorId: 'p2', stars: [] }] },
            { id: 'b3', ownerId: 'p3', currentHolderId: 'p1', pages: [{ type: 'Text', content: 'Dragon at the dentist', authorId: 'p3', stars: [] }] }
        ],
        pendingNextPhase: [],
        roundIndex: 1,
        totalRounds: 3,
        drawSeconds: 60,
        writeSeconds: 30,
        scores: { p1: 0, p2: 0, p3: 0 },
        showcaseBookIndex: -1,
        showcasePageIndex: -1,
        ...overrides
    };
}

/** The books once everyone has written, drawn and guessed. */
export function revealState(overrides: Partial<PictophoneState> = {}): PictophoneState {
    const base = pictophoneState();
    base.books.forEach((book, i) => {
        const seat = base.seatOrder;
        book.pages.push(
            { type: 'Drawing', content: PNG, authorId: seat[(i + 1) % 3], stars: [] },
            { type: 'Text', content: `Guess ${i + 1}`, authorId: seat[(i + 2) % 3], stars: [] }
        );
        book.currentHolderId = book.ownerId;
    });
    return { ...base, phase: 'Reveal', roundIndex: 3, showcaseBookIndex: 0, showcasePageIndex: 0, ...overrides };
}

export function pictophoneRoom(state: PictophoneState, screen = true, endsAt?: string): Room {
    return {
        code: 'PICT', state: 'Playing', gameType: 'Pictophone', isPaused: false,
        players: [
            ...(screen ? [{ connectionId: 'tv', name: 'TV', score: 0, isHost: true, isReady: true, isScreen: true }] : []),
            { connectionId: 'p1', name: 'Isaac', score: 0, isHost: !screen, isReady: true, isScreen: false },
            { connectionId: 'p2', name: 'Grandma', score: 0, isHost: false, isReady: true, isScreen: false },
            { connectionId: 'p3', name: 'Mia', score: 0, isHost: false, isReady: true, isScreen: false }
        ],
        gameData: state, roundNumber: 1, roundEndTime: endsAt, settings: { timerDurationSeconds: 60 }
    } as unknown as Room;
}
