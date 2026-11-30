import { Room } from '../../../services/signalr.service';

/** Mirrors DeepfakeState in DeepfakeGameService.cs (enums arrive as strings). */
export type DeepfakePhase = 'Drawing' | 'Voting' | 'Guessing' | 'Results';
export type DeepfakeOutcome = 'None' | 'Escaped' | 'Guessed' | 'Caught' | 'Abandoned';

export interface DeepfakeStroke {
    ownerId: string;
    color: string;
    /** "x,y;x,y;…" with each value 0–1 across and down the 4:3 canvas. */
    pathData: string;
}

export interface DeepfakeState {
    category: string;
    prompt: string;
    aiConnectionId: string;
    playerOrder: string[];
    names: Record<string, string>;
    colors: Record<string, string>;
    strokes: DeepfakeStroke[];
    totalRounds: number;
    lap: number;
    seatIndex: number;
    currentTurnIndex: number;
    currentDrawerId: string;
    phase: DeepfakePhase;
    votes: Record<string, string>;
    votedIds?: string[];
    accusedId: string;
    aiCaught: boolean;
    aiWon: boolean;
    aiGuess: string;
    outcome: DeepfakeOutcome;
    roundPoints: Record<string, number>;
}

export interface Point { x: number; y: number; }

/** The canvas is always 4 wide by 3 tall, so a stroke lands in the same place on every screen. */
export const CANVAS_ASPECT = 4 / 3;
export const MAX_STROKE_POINTS = 600;
/** Points closer than this (as a fraction of the canvas) are dropped, which keeps a stroke small. */
const MIN_STEP = 0.003;

export function pointsToPath(points: Point[]): string {
    return points.slice(0, MAX_STROKE_POINTS)
        .map(p => `${clamp01(p.x).toFixed(4)},${clamp01(p.y).toFixed(4)}`)
        .join(';');
}

export function pathToPoints(pathData: string): Point[] {
    if (!pathData) return [];
    return pathData.split(';').map(pair => {
        const [x, y] = pair.split(',').map(Number);
        return { x, y };
    }).filter(p => Number.isFinite(p.x) && Number.isFinite(p.y));
}

/** Add a point to a stroke unless it is right on top of the last one or the stroke is full. */
export function addPoint(points: Point[], point: Point): boolean {
    if (points.length >= MAX_STROKE_POINTS) return false;
    const last = points.at(-1);
    if (last && Math.hypot(point.x - last.x, point.y - last.y) < MIN_STEP) return false;
    points.push({ x: clamp01(point.x), y: clamp01(point.y) });
    return true;
}

function clamp01(value: number): number {
    return Math.min(1, Math.max(0, value));
}

export function playerName(state: DeepfakeState | null | undefined, room: Room | null | undefined, id: string): string {
    return room?.players.find(p => p.connectionId === id)?.name || state?.names?.[id] || 'Someone';
}

export function isConnected(room: Room | null | undefined, id: string): boolean {
    const player = room?.players.find(p => p.connectionId === id) as { isConnected?: boolean } | undefined;
    return !!player && player.isConnected !== false;
}

/** Votes each player got, highest first. */
export function voteTally(state: DeepfakeState): { id: string; votes: number }[] {
    const counts = new Map<string, number>();
    for (const accused of Object.values(state.votes ?? {})) counts.set(accused, (counts.get(accused) ?? 0) + 1);
    return state.playerOrder
        .map(id => ({ id, votes: counts.get(id) ?? 0 }))
        .sort((a, b) => b.votes - a.votes);
}

export function outcomeHeadline(state: DeepfakeState, aiName: string): string {
    switch (state.outcome) {
        case 'Escaped': return state.accusedId ? `${aiName} got away with it!` : `A tied vote! ${aiName} slipped away.`;
        case 'Guessed': return `${aiName} was caught but guessed the word!`;
        case 'Caught': return `The artists caught ${aiName}!`;
        case 'Abandoned': return 'This round was called off.';
        default: return '';
    }
}
