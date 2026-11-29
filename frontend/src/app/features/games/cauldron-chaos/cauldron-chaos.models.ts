/** Mirrors CauldronChaosState on the server (camelCase, enums as names). */
export type CauldronPhase = 'Setup' | 'Brewing' | 'LevelUp' | 'GameOver';
export type CauldronPreset = 'Mixed' | 'Readers' | 'Pictures';
export type CauldronControlKind = 'Button' | 'Switch' | 'Dial' | 'Picture';

export interface CauldronControl {
    id: string;
    kind: CauldronControlKind;
    label: string;
    emoji?: string;
    color: string;
    value: number;
}

export interface CauldronOrder {
    id: string;
    controlId: string;
    ownerId: string;
    kind: CauldronControlKind;
    label: string;
    emoji?: string;
    color: string;
    targetValue: number;
    isPictureOrder: boolean;
    seconds: number;
    issuedAt: string;
    expiresAt: string;
}

export interface CauldronSeat {
    playerId: string;
    readsText: boolean;
    hasChosen: boolean;
    controls: CauldronControl[];
    order?: CauldronOrder | null;
}

export interface CauldronState {
    phase: CauldronPhase;
    preset: CauldronPreset;
    level: number;
    progress: number;
    target: number;
    stability: number;
    maxStability: number;
    completed: number;
    missed: number;
    levelsCleared: number;
    boiledOver: boolean;
    levelUpUntil?: string | null;
    seats: CauldronSeat[];
}

export interface CauldronPlayer {
    connectionId: string;
    name: string;
    isScreen?: boolean;
    isHost?: boolean;
    isConnected?: boolean;
}

export interface CauldronRoom {
    gameData?: CauldronState;
    players: CauldronPlayer[];
    isPaused?: boolean;
    state?: string;
}

/** Matches CauldronRules on the server. */
export const DIAL_MAX = 3;
export const MIN_PLAYERS = 2;
export const FRIENDLY_LEVELS = 3;

export const PRESETS: { id: CauldronPreset; label: string; hint: string }[] = [
    { id: 'Mixed', label: 'Mixed ages', hint: 'Each player picks reading or pictures' },
    { id: 'Readers', label: 'Everyone reads', hint: 'Named switches and dials, faster orders' },
    { id: 'Pictures', label: 'Everyone pictures', hint: 'Big picture buttons and slow timers' }
];

/** Whether this seat sees words; the presets override each player's own choice. */
export function seatReads(state: CauldronState, seat: CauldronSeat): boolean {
    if (state.preset === 'Readers') return true;
    if (state.preset === 'Pictures') return false;
    return seat.readsText;
}

/** What a reader calls out for an order. Picture players see the picture instead. */
export function orderText(order: CauldronOrder): string {
    switch (order.kind) {
        case 'Switch': return `Switch the ${order.label} ${order.targetValue === 1 ? 'ON' : 'OFF'}`;
        case 'Dial': return `Turn the ${order.label} to ${order.targetValue}`;
        case 'Picture': return `Tap the ${order.emoji ?? ''} ${order.label}`.replace('  ', ' ');
        default: return `Tap the ${order.label}`;
    }
}
