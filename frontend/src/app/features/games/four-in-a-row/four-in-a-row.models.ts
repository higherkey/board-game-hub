export interface FourInARowCell { column: number; row: number; }
export interface FourInARowState {
    phase: 'Playing' | 'GameOver';
    grid: number[][];
    playerOrder: string[];
    currentPlayerId: string;
    winnerId: string;
    moveCount: number;
    lastMove: FourInARowCell | null;
    winningCells: FourInARowCell[];
    /** Who moved first this match; rematches between the same seats alternate it. */
    openerId?: string;
    /** 1 for a new pairing, then counts rematches. */
    matchNumber?: number;
    /** Drawn matches in this run of rematches. */
    draws?: number;
    /** The winner claimed the match after the other player left. */
    wonByForfeit?: boolean;
}
export interface FourInARowPlayer {
    connectionId: string;
    name: string;
    isScreen?: boolean;
    isConnected?: boolean;
    /** When the player dropped off (UTC, ISO); absent while connected. */
    disconnectedAt?: string | null;
    /** Matches won in this run of rematches. */
    score?: number;
}
export interface FourInARowRoom {
    gameData?: FourInARowState;
    players: FourInARowPlayer[];
    isPaused?: boolean;
    state?: string;
    roundNumber?: number;
}

/** How long a seat must be empty before the other player may claim the win; matches the server. */
export const CLAIM_WIN_GRACE_MS = 30_000;

/** The seated player who is not `id`, if both seats are filled. */
export function opponentOf(room: FourInARowRoom | undefined, id: string): FourInARowPlayer | undefined {
    const order = room?.gameData?.playerOrder ?? [];
    const otherId = order.length === 2 && order.includes(id) ? order.find(seat => seat !== id) : undefined;
    return otherId ? room?.players.find(p => p.connectionId === otherId) : undefined;
}

/** A seated player who has dropped off during a match in progress. */
export function absentPlayer(room: FourInARowRoom | undefined): FourInARowPlayer | undefined {
    if (room?.gameData?.phase !== 'Playing') return undefined;
    return room.gameData.playerOrder
        .map(id => room.players.find(p => p.connectionId === id))
        .find(p => p?.isConnected === false);
}
