import { Room } from '../../../services/signalr.service';
import { TableauEntry } from '../../game-room/services/game-chrome.service';

/** Mirrors PictureBingoState on the server. Times are server UTC ISO strings. */
export interface PictureBingoCard {
  playerName: string;
  buddyName: string;
  pictures: string[];
  marked: boolean[];
  stars: number;
  bingos: number;
  score: number;
  wildMarks: number;
  oopsUntil: string;
}

export type BingoPhase = 'Calling' | 'RoundOver' | 'GameOver';
export type BingoShape = 'Line' | 'Corners' | 'BigX';

export interface PictureBingoState {
  phase: BingoPhase;
  round: number;
  totalRounds: number;
  shape: BingoShape;
  calls: string[];
  callNumber: number;
  currentCall: string;
  currentCallGolden: boolean;
  calledAt: string;
  nextCallAt: string;
  tieGraceUntil: string;
  nextRoundAt: string;
  playerOrder: string[];
  cards: Record<string, PictureBingoCard>;
  roundWinnerIds: string[];
  winnerIds: string[];
  lastEvent: string;
}

export interface BingoPicture { emoji: string; name: string; }

/** Same ids as PictureBingoGameService.Pictures. Emoji draw the same on every device and need no artwork. */
export const BINGO_PICTURES: Record<string, BingoPicture> = {
  dog: { emoji: '🐶', name: 'Dog' },
  cat: { emoji: '🐱', name: 'Cat' },
  cow: { emoji: '🐮', name: 'Cow' },
  pig: { emoji: '🐷', name: 'Pig' },
  frog: { emoji: '🐸', name: 'Frog' },
  monkey: { emoji: '🐵', name: 'Monkey' },
  lion: { emoji: '🦁', name: 'Lion' },
  tiger: { emoji: '🐯', name: 'Tiger' },
  bear: { emoji: '🐻', name: 'Bear' },
  panda: { emoji: '🐼', name: 'Panda' },
  bunny: { emoji: '🐰', name: 'Bunny' },
  fox: { emoji: '🦊', name: 'Fox' },
  chicken: { emoji: '🐔', name: 'Chicken' },
  penguin: { emoji: '🐧', name: 'Penguin' },
  elephant: { emoji: '🐘', name: 'Elephant' },
  giraffe: { emoji: '🦒', name: 'Giraffe' },
  turtle: { emoji: '🐢', name: 'Turtle' },
  octopus: { emoji: '🐙', name: 'Octopus' },
  butterfly: { emoji: '🦋', name: 'Butterfly' },
  bee: { emoji: '🐝', name: 'Bee' },
  apple: { emoji: '🍎', name: 'Apple' },
  banana: { emoji: '🍌', name: 'Banana' },
  strawberry: { emoji: '🍓', name: 'Strawberry' },
  watermelon: { emoji: '🍉', name: 'Watermelon' },
  grapes: { emoji: '🍇', name: 'Grapes' },
  carrot: { emoji: '🥕', name: 'Carrot' },
  pizza: { emoji: '🍕', name: 'Pizza' },
  cheese: { emoji: '🧀', name: 'Cheese' },
  cookie: { emoji: '🍪', name: 'Cookie' },
  icecream: { emoji: '🍦', name: 'Ice cream' }
};

export function picture(id: string | null | undefined): BingoPicture {
  return (id && BINGO_PICTURES[id]) || { emoji: '❔', name: '' };
}

/** The squares each shape needs on a 4×4 card, for the shape preview. A Line is any one row, column or diagonal; the preview shows the top row. */
export const BINGO_SHAPES: Record<BingoShape, { label: string; hint: string; cells: number[] }> = {
  Line: { label: 'A line', hint: 'Any row, column or corner to corner', cells: [0, 1, 2, 3] },
  Corners: { label: 'Four corners', hint: 'All four corners of your card', cells: [0, 3, 12, 15] },
  BigX: { label: 'Big X', hint: 'Both lines from corner to corner', cells: [0, 3, 5, 6, 9, 10, 12, 15] }
};

/** Matches the server's timing. The picture comes into focus over REVEAL_MS; a tap in the first STAR_MS earns a star. */
export const REVEAL_MS = 5000;
export const STAR_MS = 3000;
/** A device asks again this often if the server has not moved on yet. */
export const ASK_AGAIN_MS = 2000;

export function displayName(card: Pick<PictureBingoCard, 'playerName' | 'buddyName'> | undefined): string {
  if (!card) return 'Someone';
  return card.buddyName ? `${card.buddyName} and ${card.playerName}` : card.playerName;
}

function names(state: PictureBingoState, ids: string[]): string {
  const list = ids.map(id => displayName(state.cards[id]));
  if (list.length <= 1) return list[0] ?? 'Nobody';
  return `${list.slice(0, -1).join(', ')} and ${list.at(-1)}`;
}

export function bingoStatus(state: PictureBingoState | null | undefined, myId: string): string {
  if (!state) return '';
  if (state.phase === 'GameOver') {
    if (state.winnerIds.length === 0) return 'Game over';
    return state.winnerIds.length > 1 ? `${names(state, state.winnerIds)} tie` : `${names(state, state.winnerIds)} wins`;
  }
  if (state.phase === 'RoundOver') {
    if (state.roundWinnerIds.length === 0) return 'No bingo this round';
    return state.roundWinnerIds.includes(myId) ? 'Bingo!' : `Bingo for ${names(state, state.roundWinnerIds)}`;
  }
  return `Find ${BINGO_SHAPES[state.shape]?.label.toLowerCase() ?? 'a line'}`;
}

export function bingoProgress(state: PictureBingoState | null | undefined): string {
  if (!state || state.phase === 'GameOver') return '';
  return `Round ${state.round} of ${state.totalRounds}`;
}

export function bingoEntries(state: PictureBingoState | null | undefined, myId: string): TableauEntry[] {
  if (!state?.cards) return [];
  return state.playerOrder
    .filter(id => state.cards[id])
    .map(id => ({ id, name: displayName(state.cards[id]), score: state.cards[id].score, active: state.roundWinnerIds.includes(id), isMe: id === myId }))
    .sort((a, b) => Number(b.score) - Number(a.score));
}

export type BingoRequest = { type: 'NEXT_CALL'; payload: { callNumber: number } } | { type: 'NEXT_ROUND'; payload: { round: number } };

/**
 * Asks the server for the next call or round when its time comes. The server checks the time and ignores repeats,
 * so this only keeps the requests few: the Table asks, or, with no Table in the room, the first Hand.
 */
export class BingoPacer {
  private lastKey = '';
  private lastAt = 0;

  static isPacer(room: Room | null | undefined, myId: string, isTable: boolean): boolean {
    if (!room) return false;
    if (isTable) return true;
    const connected = room.players.filter(p => (p as { isConnected?: boolean }).isConnected !== false);
    if (connected.some(p => p.isScreen)) return false;
    return connected.find(p => !p.isScreen)?.connectionId === myId;
  }

  next(room: Room | null | undefined, now = Date.now()): BingoRequest | null {
    const state = room?.gameData as PictureBingoState | undefined;
    if (!room || !state || room.state !== 'Playing' || room.isPaused) return null;
    let request: BingoRequest | null = null;
    if (state.phase === 'Calling' && now >= Date.parse(state.nextCallAt)) {
      request = { type: 'NEXT_CALL', payload: { callNumber: state.callNumber } };
    } else if (state.phase === 'RoundOver' && now >= Date.parse(state.nextRoundAt)) {
      request = { type: 'NEXT_ROUND', payload: { round: state.round } };
    }
    if (!request) return null;
    const key = `${request.type}:${state.round}:${state.callNumber}`;
    if (key === this.lastKey && now - this.lastAt < ASK_AGAIN_MS) return null;
    this.lastKey = key;
    this.lastAt = now;
    return request;
  }
}

/**
 * How far into its reveal the current picture is, in ms, so the blur starts where it should.
 * A call this device watched arrive starts from 0; a call already showing when the page opened uses the server time.
 */
export class PeekTracker {
  private seenCall = -1;
  private seenAt = 0;

  elapsed(state: PictureBingoState | null | undefined, now = Date.now()): number {
    if (!state?.currentCall) return REVEAL_MS;
    if (state.callNumber !== this.seenCall) {
      const firstLook = this.seenCall === -1;
      this.seenCall = state.callNumber;
      const fromServer = Math.max(0, now - Date.parse(state.calledAt));
      this.seenAt = firstLook && Number.isFinite(fromServer) ? now - Math.min(fromServer, REVEAL_MS) : now;
    }
    return Math.min(REVEAL_MS, now - this.seenAt);
  }
}
