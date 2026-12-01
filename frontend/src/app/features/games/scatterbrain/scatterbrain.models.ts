import { Player, Room } from '../../../services/signalr.service';

export type ScatterbrainPhase = 'Writing' | 'Validation' | 'Result';
export type ScatterbrainMark = 'Empty' | 'Unique' | 'Duplicate' | 'WrongLetter' | 'Vetoed';

export interface ScatterbrainAnswerResult { points: number; mark: ScatterbrainMark | number; }

export interface ScatterbrainChallenge {
  targetPlayerId: string;
  categoryIndex: number;
  challengerId: string;
  votes: Record<string, boolean>;
}

export interface ScatterbrainState {
  phase: ScatterbrainPhase | number;
  currentLetter?: string | null;
  categories: string[];
  listId?: number | null;
  vetoes?: Record<string, number[]>;
  activeChallenge?: ScatterbrainChallenge | null;
  results?: Record<string, ScatterbrainAnswerResult[]>;
  finalizedHands?: string[];
}

/** One player's answer to one category, as the checking and results screens show it. */
export interface AnswerRow {
  playerId: string;
  name: string;
  answer: string;
  mark: ScatterbrainMark;
  points: number;
  isMe: boolean;
}

export interface Standing {
  playerId: string;
  name: string;
  round: number;
  total: number;
  isMe: boolean;
}

const PHASES: ScatterbrainPhase[] = ['Writing', 'Validation', 'Result'];
const MARKS: ScatterbrainMark[] = ['Empty', 'Unique', 'Duplicate', 'WrongLetter', 'Vetoed'];

export const MARK_LABELS: Record<ScatterbrainMark, string> = {
  Empty: 'Blank',
  Unique: 'Scores',
  Duplicate: 'Matched',
  WrongLetter: 'Wrong letter',
  Vetoed: 'Thrown out'
};

export function stateOf(room: Room | null | undefined): ScatterbrainState | null {
  return (room?.gameData as ScatterbrainState) ?? null;
}

export function phaseOf(room: Room | null | undefined): ScatterbrainPhase {
  const value = stateOf(room)?.phase;
  if (typeof value === 'number') return PHASES[value] ?? 'Writing';
  return PHASES.includes(value as ScatterbrainPhase) ? value as ScatterbrainPhase : 'Writing';
}

export function markOf(result: ScatterbrainAnswerResult | undefined): ScatterbrainMark {
  const value = result?.mark;
  if (typeof value === 'number') return MARKS[value] ?? 'Empty';
  return MARKS.includes(value as ScatterbrainMark) ? value as ScatterbrainMark : 'Empty';
}

/** The players who write answers: everyone but the Table screens. */
export function writers(room: Room | null | undefined): Player[] {
  return (room?.players ?? []).filter(p => !p.isScreen);
}

/** Players whose vote a challenge waits for. Dropped players don't hold it up. */
export function voters(room: Room | null | undefined): Player[] {
  return writers(room).filter(p => (p as Player & { isConnected?: boolean }).isConnected !== false);
}

export function answerOf(room: Room | null | undefined, playerId: string, index: number): string {
  return room?.playerAnswers?.[playerId]?.[index]?.trim() ?? '';
}

export function filledCount(room: Room | null | undefined, playerId: string): number {
  return (room?.playerAnswers?.[playerId] ?? []).filter(a => !!a?.trim()).length;
}

export function isVetoed(room: Room | null | undefined, playerId: string, index: number): boolean {
  return stateOf(room)?.vetoes?.[playerId]?.includes(index) ?? false;
}

export function rowsFor(room: Room | null | undefined, index: number, myId: string): AnswerRow[] {
  const results = stateOf(room)?.results ?? {};
  return writers(room).map(p => {
    const result = results[p.connectionId]?.[index];
    return {
      playerId: p.connectionId,
      name: p.name,
      answer: answerOf(room, p.connectionId, index),
      mark: result ? markOf(result) : 'Empty',
      points: result?.points ?? 0,
      isMe: p.connectionId === myId
    };
  });
}

/** Standings by total, then by this round's points. */
export function standingsFor(room: Room | null | undefined, myId: string): Standing[] {
  return writers(room)
    .map(p => ({ playerId: p.connectionId, name: p.name, round: room?.roundScores?.[p.connectionId] ?? 0, total: p.score ?? 0, isMe: p.connectionId === myId }))
    .sort((a, b) => b.total - a.total || b.round - a.round || a.name.localeCompare(b.name));
}

export function progressFor(room: Room | null | undefined): string {
  if (!room) return '';
  const total = room.totalRounds ?? room.settings?.totalRounds;
  return total ? `Round ${room.roundNumber} of ${total}` : `Round ${room.roundNumber}`;
}

export function statusFor(room: Room | null | undefined): string {
  const state = stateOf(room);
  if (!state) return '';
  switch (phaseOf(room)) {
    case 'Writing': return state.currentLetter ? `Letter ${state.currentLetter}` : 'Get writing';
    case 'Validation': {
      const challenge = state.activeChallenge;
      return challenge ? `Vote on "${answerOf(room, challenge.targetPlayerId, challenge.categoryIndex)}"` : 'Checking answers';
    }
    default: return 'Round results';
  }
}
