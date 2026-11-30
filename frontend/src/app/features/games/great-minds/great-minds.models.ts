/** Mirrors the server's GreatMindsGameState (camelCase over SignalR). */
export type GreatMindsPhase = 'Focus' | 'Playing' | 'GameOver';

export type GreatMindsMoment =
    | 'None' | 'LevelStart' | 'Played' | 'Miss' | 'SyncProposed' | 'SyncDeclined' | 'Synced' | 'LevelCleared' | 'Won' | 'Lost';

export interface GreatMindsMiss {
    playedBy: string;
    playedCard: number;
    discarded: Record<string, number[]>;
}

export interface GreatMindsSyncProposal {
    proposedBy: string;
    agreed: string[];
}

export interface GreatMindsState {
    phase: GreatMindsPhase;
    currentLevel: number;
    lives: number;
    syncTokens: number;
    levelsCleared: number;
    won: boolean;
    playerOrder: string[];
    names: Record<string, string>;
    playerHands: Record<string, number[]>;
    playerHandCounts?: Record<string, number>;
    readyIds: string[];
    topCard: number;
    playedCards: number[];
    syncProposal?: GreatMindsSyncProposal | null;
    lastMiss?: GreatMindsMiss | null;
    lastSync?: Record<string, number> | null;
    rewardForLevel?: number | null;
    lastMoment: GreatMindsMoment;
    lastMomentBy?: string | null;
    momentId: number;
}

export const FINAL_LEVEL = 12;
export const REWARD_LEVELS = [3, 6, 9];

/** One seat at the table, as the screens draw it. */
export interface MindSeat {
    id: string;
    name: string;
    cardsLeft: number;
    ready: boolean;
    agreed: boolean;
    isMe: boolean;
}

export function seatsFor(state: GreatMindsState, myId: string): MindSeat[] {
    return state.playerOrder.map(id => ({
        id,
        name: state.names[id] ?? 'Player',
        cardsLeft: state.playerHandCounts?.[id] ?? state.playerHands[id]?.length ?? 0,
        ready: state.readyIds.includes(id),
        agreed: !!state.syncProposal?.agreed.includes(id),
        isMe: id === myId
    }));
}

/**
 * A card's colour runs from cool blue (1) to warm pink (100), so players get a feel for where a number sits
 * before they read it. Flat colour only, to match the brand look.
 */
export function cardColor(card: number): string {
    if (!card) return 'var(--bg-surface-2)';
    const clamped = Math.min(100, Math.max(1, card));
    const hue = 230 + (clamped - 1) * (100 / 99);
    return `oklch(58% 0.15 ${Math.round(hue)})`;
}

/** "Ada", "Ada and Sam", "Ada, Sam and Lee". */
export function listNames(names: string[]): string {
    if (names.length <= 1) return names[0] ?? '';
    return `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`;
}
