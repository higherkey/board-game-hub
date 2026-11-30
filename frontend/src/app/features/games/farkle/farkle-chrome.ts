import { TableauEntry } from '../../game-room/services/game-chrome.service';
import type { Room } from '../../../services/signalr.service';

/** The parts of Farkle's game data the shared chrome reads, on both Table and Hand. */
export interface FarkleChromeState {
    activePlayerId: string;
    phase: string;
    winningPlayerId?: string;
    playerStates: Record<string, { playerId: string; playerName: string; totalScore: number } | null>;
}

export function farkleStatus(state: FarkleChromeState | null | undefined, myId: string, room?: Room): string {
    if (!state) return '';
    const name = (id?: string) => (id && state.playerStates[id]?.playerName) || 'Someone';
    if (state.phase === 'GameOver') return `${name(state.winningPlayerId)} wins`;
    if (room?.players.some(p => p.connectionId === state.activePlayerId && p.isConnected === false))
        return `Waiting for ${name(state.activePlayerId)} to reconnect`;
    return state.activePlayerId === myId ? 'Your turn' : `${name(state.activePlayerId)}’s turn`;
}

export function farkleEntries(state: FarkleChromeState | null | undefined, myId: string): TableauEntry[] {
    if (!state?.playerStates) return [];
    return Object.values(state.playerStates)
        .filter(player => player !== null)
        .sort((a, b) => b.totalScore - a.totalScore)
        .map(p => ({ id: p.playerId, name: p.playerName, score: p.totalScore, active: p.playerId === state.activePlayerId, isMe: p.playerId === myId }));
}

export function canSkipFarkleTurn(room: Room, state: FarkleChromeState, myId: string): boolean {
    if (room.state !== 'Playing' || room.isPaused || state.phase !== 'Picking') return false;
    const mine = room.players.find(p => p.connectionId === myId);
    return !!mine && mine.isConnected !== false && (mine.isScreen || !!state.playerStates[myId]) &&
        !room.players.some(p => p.connectionId === state.activePlayerId && !p.isScreen && p.isConnected !== false) &&
        room.players.some(p => !p.isScreen && p.isConnected !== false && !!state.playerStates[p.connectionId]);
}
