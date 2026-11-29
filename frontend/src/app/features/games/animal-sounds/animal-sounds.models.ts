export type AnimalSoundsPhase = 'Performing' | 'Reveal' | 'GameOver';
export type AnimalSoundsLevel = 'Little' | 'Big';

export interface AnimalCard { id: string; name: string; emoji: string; }
export interface AnimalTwist { id: string; text: string; emoji: string; }

/** Mirrors the server's AnimalSoundsState. */
export interface AnimalSoundsState {
    phase: AnimalSoundsPhase;
    turnOrder: string[];
    turnIndex: number;
    totalTurns: number;
    noisemakerId: string;
    animal?: AnimalCard | null;
    twist?: AnimalTwist | null;
    swapUsed: boolean;
    levels: Record<string, AnimalSoundsLevel>;
    options: Record<string, AnimalCard[]>;
    guesses: Record<string, string>;
    lastCorrect: string[];
    lastPoints: Record<string, number>;
    barnCount: number;
    barnGoal: number;
    barnFull: boolean;
    barn: string[];
}

export interface AnimalSoundsPlayer {
    connectionId: string;
    name: string;
    score?: number;
    isScreen?: boolean;
    isConnected?: boolean;
}

export interface AnimalSoundsRoom {
    gameData?: AnimalSoundsState;
    players: AnimalSoundsPlayer[];
    state?: string;
    isPaused?: boolean;
}

/** Phone players other than the noisemaker who are still here. */
export function guessersOf(room: AnimalSoundsRoom | undefined): AnimalSoundsPlayer[] {
    const state = room?.gameData;
    return (room?.players ?? []).filter(p => !p.isScreen && p.isConnected !== false && p.connectionId !== state?.noisemakerId);
}

/** Share of the barn filled, 0 to 100. */
export function barnPercent(state: AnimalSoundsState | undefined): number {
    if (!state?.barnGoal) return 0;
    return Math.min(100, Math.round((state.barnCount / state.barnGoal) * 100));
}
