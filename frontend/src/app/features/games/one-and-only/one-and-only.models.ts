import { Room } from '../../../services/signalr.service';
import { TableauEntry } from '../../game-room/services/game-chrome.service';

/** Mirrors OneAndOnlyState in the backend (camelCase over the wire). */
export type OneAndOnlyPhase = 'Picking' | 'Writing' | 'Checking' | 'Guessing' | 'Reveal' | 'GameOver';

/** How many words each card holds; the guesser picks one by number. */
export const OPTION_COUNT = 5;
export type OneAndOnlyResult = '' | 'Correct' | 'Wrong' | 'Passed';

export interface OneAndOnlyClue {
  playerId: string;
  /** The typed word. Empty for a drawn clue. */
  text: string;
  /** A PNG data URL when the clue is a drawing, otherwise empty. */
  drawing?: string;
  /** Crossed out by the rules: another clue is the same word. */
  duplicate: boolean;
  /** Who crossed it out by hand during the check, or empty. */
  struckBy: string;
  /** A clue giver asking a host to cross it out, or empty. */
  proposedBy?: string;
}

export interface OneAndOnlyCardResult {
  word: string;
  guesserId: string;
  guess: string;
  result: OneAndOnlyResult;
  cluesShown: number;
}

export interface OneAndOnlyState {
  phase: OneAndOnlyPhase;
  playerOrder: string[];
  names: Record<string, string>;
  cardNumber: number;
  totalCards: number;
  cardsUsed: number;
  turn: number;
  /** True when clue givers draw their clue instead of typing one word. Set when the game starts. */
  drawClues?: boolean;
  /** The card's five words. Never shown to the guesser or on the Table. */
  options?: string[];
  /** The number the guesser picked (1 to 5), or 0 while picking. */
  pickedNumber?: number;
  /** Empty until the guesser picks. */
  word: string;
  guesserId: string;
  clues: OneAndOnlyClue[];
  /** Host Hands who approve cross-outs this card. Empty: clue givers cross out directly. */
  approvers?: string[];
  guess: string;
  result: OneAndOnlyResult;
  burnedCard: boolean;
  correct: number;
  missed: number;
  passed: number;
  history: OneAndOnlyCardResult[];
}

export const MAX_CLUE_LENGTH = 24;
export const MAX_GUESS_LENGTH = 40;
/** Matches OneAndOnlyService.MaxDrawingLength: a drawn clue must fit one SignalR frame. */
export const MAX_DRAWING_LENGTH = 30_000;
/** The longest side a drawn clue is shrunk to before it is sent. Clue art is small, and this keeps it under the limit. */
export const DRAWING_SIDE = 200;
/** Matches OneAndOnlyService.MinPartLength: a clue this long that sits inside the word is a piece of it. */
const MIN_PART_LENGTH = 3;

/** Lower-case letters and digits only, accents removed. Matches OneAndOnlyService.Key. */
export function wordKey(text: string | null | undefined): string {
  return (text ?? '')
    .normalize('NFD')
    .replace(/\p{Mn}/gu, '')
    .replace(/[^\p{L}\p{N}]/gu, '')
    .toLowerCase();
}

/** A light plural strip, matching OneAndOnlyService.Stem. */
export function stem(key: string): string {
  if (key.length > 4 && key.endsWith('ies')) return key.slice(0, -3) + 'y';
  if (key.length > 3 && key.endsWith('es')) {
    const root = key.slice(0, -2);
    if (/(s|x|z|ch|sh)$/.test(root)) return root;
  }
  if (key.length > 3 && key.endsWith('s') && !key.endsWith('ss')) return key.slice(0, -1);
  return key;
}

/** Why a clue can't be used, or null when it is fine. The server checks the same rules. */
export function clueProblem(clue: string, word: string): string | null {
  const text = clue.trim();
  if (!text) return 'Write a clue first.';
  if (text.length > MAX_CLUE_LENGTH) return 'Keep it short: one word.';
  if (/\s/.test(text)) return 'Just one word, no spaces.';
  const key = wordKey(text);
  if (!key) return 'Use letters or numbers.';
  const target = wordKey(word);
  if (stem(key) === stem(target)) return "That's the mystery word!";
  if (key.includes(target) || (key.length >= MIN_PART_LENGTH && target.includes(key))) return 'No pieces of the mystery word.';
  return null;
}

/** True when this player crosses clues out directly and can show the clues: a host, or anyone when no host is approving. */
export function canApprove(state: OneAndOnlyState | null | undefined, id: string): boolean {
  const approvers = state?.approvers ?? [];
  return approvers.length === 0 || approvers.includes(id);
}

export function isShown(clue: OneAndOnlyClue): boolean {
  return !clue.duplicate && !clue.struckBy;
}

/** A clue's words for labels and screen readers: the typed word, or a description of the drawing. */
export function clueLabel(clue: OneAndOnlyClue, byName: string): string {
  return clue.drawing ? `Drawing by ${byName}` : clue.text;
}

export function shownClues(state: OneAndOnlyState | null | undefined): OneAndOnlyClue[] {
  return (state?.clues ?? []).filter(isShown);
}

export function nameOf(state: OneAndOnlyState | null | undefined, room: Room | null | undefined, id: string): string {
  return state?.names?.[id] ?? room?.players?.find(p => p.connectionId === id)?.name ?? 'Someone';
}

export function isConnectedHand(room: Room | null | undefined, id: string): boolean {
  const player = room?.players?.find(p => p.connectionId === id) as { isScreen: boolean; isConnected?: boolean } | undefined;
  return !!player && !player.isScreen && player.isConnected !== false;
}

/** Everyone but the guesser, in seat order. */
export function clueGivers(state: OneAndOnlyState | null | undefined): string[] {
  return (state?.playerOrder ?? []).filter(id => id !== state?.guesserId);
}

/** Connected clue givers who haven't written a clue yet. */
export function stillWriting(room: Room | null | undefined, state: OneAndOnlyState | null | undefined): string[] {
  if (!state || state.phase !== 'Writing') return [];
  return clueGivers(state).filter(id => isConnectedHand(room, id) && !state.clues.some(c => c.playerId === id));
}

/** True when the server should already have moved on, for example after the last writer dropped out. */
export function needsSync(room: Room | null | undefined, state: OneAndOnlyState | null | undefined): boolean {
  return !!state && state.phase === 'Writing' && state.clues.length > 0 && stillWriting(room, state).length === 0;
}

export function isLastCard(state: OneAndOnlyState | null | undefined): boolean {
  return !!state && state.cardsUsed >= state.totalCards;
}

export function resultHeadline(state: { result?: OneAndOnlyResult } | null | undefined): string {
  switch (state?.result) {
    case 'Correct': return 'Got it!';
    case 'Wrong': return 'Not quite';
    case 'Passed': return 'Passed';
    default: return '';
  }
}

/** A friendly word for the team's final score. */
export function rating(correct: number, total: number): string {
  if (total <= 0) return '';
  const share = correct / total;
  if (share >= 1) return 'Perfect score! You are one mind.';
  if (share >= 0.8) return 'Amazing teamwork!';
  if (share >= 0.6) return 'Great game!';
  if (share >= 0.4) return 'Not bad at all.';
  if (share > 0) return 'A good warm-up. Play again?';
  return 'Tough stack! Play again?';
}

export function statusFor(state: OneAndOnlyState | null | undefined, room: Room | null | undefined, myId: string, isViewer: boolean): string {
  if (!state) return '';
  const guesser = nameOf(state, room, state.guesserId);
  const iGuess = !isViewer && state.guesserId === myId;
  switch (state.phase) {
    case 'Picking': return iGuess ? 'Pick a number' : `${guesser} is picking a word`;
    case 'Writing': return iGuess ? 'You are guessing' : `Write a clue for ${guesser}`;
    case 'Checking': return iGuess ? 'Clues are being checked' : 'Check the clues';
    case 'Guessing': return iGuess ? 'Make your guess' : `${guesser} is guessing`;
    case 'Reveal': return resultHeadline(state);
    case 'GameOver': return `${state.correct} of ${state.totalCards} right`;
  }
}

export function progressFor(state: OneAndOnlyState | null | undefined): string {
  if (!state || state.phase === 'GameOver') return '';
  return `Card ${Math.min(state.cardNumber, state.totalCards)} of ${state.totalCards}`;
}

/** One & Only is a team game, so the scoreboard is the team's tally. */
export function teamEntries(state: OneAndOnlyState | null | undefined): TableauEntry[] | null {
  if (!state) return null;
  return [{ id: 'team', name: 'Team', score: `${state.correct} of ${state.totalCards}` }];
}
