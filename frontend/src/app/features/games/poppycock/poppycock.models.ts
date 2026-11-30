import { Room } from '../../../services/signalr.service';
import { TableauEntry } from '../../game-room/services/game-chrome.service';

/** Mirrors PoppycockState on the server. Enums arrive as their names. */
export type PoppycockPhase = 'Faking' | 'Voting' | 'Result';
export type PoppycockKind = 'Words' | 'Movies' | 'Laws' | 'Initials' | 'People';

export interface PoppycockPrompt {
  word: string;
  realDefinition: string;
  /** The question everyone answers, such as "What does it mean?". */
  category: string;
  kind: PoppycockKind;
}

export interface PoppycockOption {
  /** REAL, or the connection id of the first Hand to write this fake. */
  id: string;
  text: string;
  authorIds: string[];
}

export interface PoppycockState {
  phase: PoppycockPhase;
  currentPrompt: PoppycockPrompt;
  dasherId: string | null;
  category: PoppycockKind;
  playerSubmissions: Record<string, string>;
  votes: Record<string, string>;
  correctSubmissions: string[];
  options: PoppycockOption[];
  voterIds: string[];
  dasherBonus: boolean;
  scored: boolean;
  usedWords: string[];
}

export const REAL_ID = 'REAL';
export const MAX_BLUFF_LENGTH = 160;
export const POINTS = { truth: 2, fooled: 1, spotOn: 3, stumped: 3 } as const;

export const KINDS: Record<PoppycockKind, { label: string; emoji: string }> = {
  Words: { label: 'Weird word', emoji: '📖' },
  Movies: { label: 'Strange film', emoji: '🎬' },
  Laws: { label: 'Odd law', emoji: '⚖️' },
  Initials: { label: 'Mystery letters', emoji: '🔤' },
  People: { label: 'Unlikely person', emoji: '🎩' }
};

export interface PoppycockSeat { id: string; name: string; done: boolean; spotOn?: boolean; connected: boolean; }

export interface PoppycockRevealRow {
  letter: string;
  text: string;
  isReal: boolean;
  authors: string[];
  voters: string[];
}

export function poppycockState(room: Room | null | undefined): PoppycockState | null {
  const data = room?.gameData as PoppycockState | undefined;
  return data && data.currentPrompt ? data : null;
}

export function kindOf(state: PoppycockState | null): { label: string; emoji: string } {
  return KINDS[state?.currentPrompt?.kind ?? state?.category ?? 'Words'] ?? KINDS.Words;
}

export function letter(index: number): string {
  return String.fromCodePoint(65 + index);
}

export function nameOf(room: Room | null | undefined, id: string | null | undefined): string {
  return room?.players?.find(p => p.connectionId === id)?.name ?? 'Someone';
}

export function hands(room: Room | null | undefined) {
  return (room?.players ?? []).filter(p => !p.isScreen);
}

/** The server sends isConnected on every player; the shared Player type doesn't declare it yet. */
function isConnected(player: unknown): boolean {
  return (player as { isConnected?: boolean } | undefined)?.isConnected !== false;
}

/** Everyone who writes this round, with a tick once their fake is in. */
export function writers(room: Room, state: PoppycockState): PoppycockSeat[] {
  return hands(room)
    .filter(p => p.connectionId !== state.dasherId)
    .map(p => ({
      id: p.connectionId,
      name: p.name,
      done: p.connectionId in (state.playerSubmissions ?? {}),
      spotOn: state.correctSubmissions?.includes(p.connectionId) ?? false,
      connected: isConnected(p)
    }));
}

/** Everyone who votes this round, with a tick once they have. */
export function voters(room: Room, state: PoppycockState): PoppycockSeat[] {
  return (state.voterIds ?? []).map(id => ({
    id,
    name: nameOf(room, id),
    done: id in (state.votes ?? {}),
    connected: isConnected(room.players.find(p => p.connectionId === id))
  }));
}

export function allWritten(room: Room, state: PoppycockState): boolean {
  const seats = writers(room, state).filter(s => s.connected);
  return seats.length > 0 && seats.every(s => s.done);
}

/** Each choice in the order the server shuffled them, with who wrote it and who fell for it. */
export function revealRows(room: Room, state: PoppycockState): PoppycockRevealRow[] {
  return (state.options ?? []).map((option, i) => ({
    letter: letter(i),
    text: option.text,
    isReal: option.id === REAL_ID,
    authors: option.authorIds.map(id => nameOf(room, id)),
    voters: Object.entries(state.votes ?? {}).filter(([, target]) => target === option.id).map(([voter]) => nameOf(room, voter))
  }));
}

export function spotOnNames(room: Room, state: PoppycockState): string[] {
  return (state.correctSubmissions ?? []).map(id => nameOf(room, id));
}

export function roundPoints(room: Room, id: string): number {
  return room.roundScores?.[id] ?? 0;
}

/** Hands by total score, highest first, for the room's scoreboard. */
export function scoreEntries(room: Room, myId: string): TableauEntry[] {
  const state = poppycockState(room);
  return hands(room)
    .map(p => ({ id: p.connectionId, name: p.name, score: p.score, active: p.connectionId === state?.dasherId, isMe: p.connectionId === myId }))
    .sort((a, b) => (b.score as number) - (a.score as number));
}

/** Can this device run the round: open the vote or reveal the answer? The Dasher can, and so can the host. */
export function canRun(room: Room, state: PoppycockState | null, myId: string): boolean {
  if (!state || !myId) return false;
  return state.dasherId === myId || !!room.players.find(p => p.connectionId === myId)?.isHost;
}

export function statusLine(room: Room, state: PoppycockState | null): string {
  if (!state) return '';
  const dasher = nameOf(room, state.dasherId);
  switch (state.phase) {
    case 'Faking': {
      const seats = writers(room, state);
      const waiting = seats.filter(s => !s.done).length;
      return waiting > 0 ? `Writing fakes: ${seats.length - waiting} of ${seats.length} in` : `All in. ${dasher} opens the vote`;
    }
    case 'Voting': {
      const seats = voters(room, state);
      return `Voting: ${seats.filter(s => s.done).length} of ${seats.length}`;
    }
    default:
      return 'The truth is out';
  }
}
