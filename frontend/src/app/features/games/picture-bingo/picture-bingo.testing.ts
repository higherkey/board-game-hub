import { Room } from '../../../services/signalr.service';
import { BINGO_PICTURES, PictureBingoState } from './picture-bingo.models';

/** Test fixtures for Picture Bingo specs: a two-card game with an optional Table. */
export const T0 = Date.parse('2026-11-29T20:00:00Z');
export const iso = (ms: number) => new Date(ms).toISOString();

export function bingoState(overrides: Partial<PictureBingoState> = {}): PictureBingoState {
  const pictures = Object.keys(BINGO_PICTURES).slice(0, 16);
  return {
    phase: 'Calling', round: 1, totalRounds: 3, shape: 'Line',
    calls: ['dog'], callNumber: 1, currentCall: 'dog', currentCallGolden: false,
    calledAt: iso(T0), nextCallAt: iso(T0 + 8000), tieGraceUntil: iso(0), nextRoundAt: iso(0),
    playerOrder: ['p1', 'p2'],
    cards: {
      p1: { playerName: 'Isaac', buddyName: '', pictures, marked: pictures.map(() => false), stars: 1, bingos: 0, score: 1, wildMarks: 0, oopsUntil: iso(0) },
      p2: { playerName: 'Grandma', buddyName: 'Mia', pictures: [...pictures].reverse(), marked: pictures.map(() => false), stars: 0, bingos: 1, score: 5, wildMarks: 0, oopsUntil: iso(0) }
    },
    roundWinnerIds: [], winnerIds: [], lastEvent: '',
    ...overrides
  };
}

export function bingoRoom(state: PictureBingoState, screen = true): Room {
  return {
    code: 'TEST', state: 'Playing', gameType: 'PictureBingo', isPaused: false,
    players: [
      ...(screen ? [{ connectionId: 'tv', name: 'TV', score: 0, isHost: true, isReady: true, isScreen: true }] : []),
      { connectionId: 'p1', name: 'Isaac', score: 1, isHost: false, isReady: true, isScreen: false },
      { connectionId: 'p2', name: 'Grandma', score: 5, isHost: false, isReady: true, isScreen: false }
    ],
    gameData: state, roundNumber: 1, settings: { timerDurationSeconds: 0 }
  } as unknown as Room;
}
