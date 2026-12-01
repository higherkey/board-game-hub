export type BreakingNewsPhase = 'Writing' | 'Broadcast' | 'Voting' | 'Results' | 'GameOver';

/** One blank in the script. Every device gets the whole state, so the screens hide other writers' words until the broadcast. */
export interface ScriptSlot {
  id: number;
  /** What the writer is asked for, like "An animal". */
  type: string;
  ownerId: string;
  currentValue: string | null;
  /** True when nobody filled it and the newsroom's spare word went in. */
  isFallback: boolean;
}

export interface BroadcastSegment {
  text: string;
  /** The writer whose word this is; empty for the script's own words and spare words. */
  authorId: string;
  isBlank: boolean;
  /** False when the word attaches to the one before, like "'s" after a blank. */
  spaceBefore?: boolean;
  /** The writer who swapped this word live, or empty. */
  editedBy?: string;
  /** What the word said before its first live edit. */
  original?: string;
}

export interface BroadcastLine {
  id?: number;
  segments: BroadcastSegment[];
  /** Set when the line is a writer's surprise bulletin. */
  bulletinBy: string | null;
}

/** Mirrors BreakingNewsState on the server. Merge patches can leave removed keys as null, so maps allow null. */
export interface BreakingNewsState {
  phase: BreakingNewsPhase;
  playerOrder: string[];
  names: Record<string, string | null>;
  storyNumber: number;
  totalStories: number;
  writingSeconds: number;
  anchorConnectionId: string;
  scriptTitle: string;
  scriptIcon: string;
  scriptIndex: number;
  scriptLines: string[];
  slots: ScriptSlot[];
  usedScripts: number[];
  writers: string[];
  doneWriters: string[];
  bulletins: Record<string, string | null>;
  bulletinsPlayed: string[];
  broadcast: BroadcastLine[];
  currentLine: number;
  msPerWord?: number;
  editsLeft?: Record<string, number | null>;
  /** "lineId:playerId" for every laugh this story. */
  laughs?: string[];
  laughsEarned?: Record<string, number | null>;
  breakingEarned?: string[];
  votes: Record<string, string | null>;
  straightFace: Record<string, boolean | null>;
  storyPoints: Record<string, number | null>;
  points: Record<string, number | null>;
  winnerIds: string[];
}

/** A writer's words in the story that just aired, for the vote and the results. */
export interface WriterCard {
  id: string;
  name: string;
  words: string[];
  bulletin: string;
}

export function nameOf(state: BreakingNewsState, id: string | null | undefined): string {
  return (id && state.names[id]) || 'Someone';
}

/** A line's words with the spacing the script had. */
export function lineText(line: BroadcastLine): string {
  return line.segments.map((s, i) => (i > 0 && s.spaceBefore !== false ? ' ' : '') + s.text).join('');
}

/** Each writer's own words (spare words belong to nobody), plus a bulletin that made it on air. */
export function writerCards(state: BreakingNewsState): WriterCard[] {
  return state.writers.map(id => {
    const words = state.slots
      .filter(s => s.ownerId === id && !s.isFallback && !!s.currentValue)
      .map(s => s.currentValue as string);
    // Words they swapped in live count too.
    const swaps = state.broadcast.filter(l => !l.bulletinBy).flatMap(l => l.segments).filter(s => s.editedBy === id).map(s => s.text);
    const bulletinLine = state.broadcast.find(l => l.bulletinBy === id);
    return {
      id,
      name: nameOf(state, id),
      words: [...words, ...swaps],
      bulletin: bulletinLine ? lineText(bulletinLine) : ''
    };
  });
}

/** Everyone in seat order with their points, highest first. */
export function standings(state: BreakingNewsState): { id: string; name: string; points: number; story: number }[] {
  return state.playerOrder
    .map(id => ({ id, name: nameOf(state, id), points: state.points[id] ?? 0, story: state.storyPoints[id] ?? 0 }))
    .sort((a, b) => b.points - a.points);
}


// ---------- Teleprompter timing (mirrors BreakingNewsGameService) ----------

/** Matches BreakingNewsGameService: shortest time on screen for a line, and how many lines past the current one are locked. */
export const MIN_LINE_MS = 2500;
export const LOCKED_AHEAD = 1;
export const LAUGHS_FOR_BREAKING = 2;

export function lineMs(state: BreakingNewsState, line: BroadcastLine): number {
  const words = line.segments.reduce((n, s) => n + s.text.split(' ').filter(Boolean).length, 0);
  return Math.max(MIN_LINE_MS, words * (state.msPerWord || 450));
}

export function totalMs(state: BreakingNewsState): number {
  return state.broadcast.reduce((n, line) => n + lineMs(state, line), 0);
}

/** A .NET TimeSpan as sent over the wire ("[-][d.]hh:mm:ss[.fffffff]") in milliseconds. */
export function timeSpanMs(value: string | null | undefined): number | null {
  const m = /^(-)?(?:(\d+)\.)?(\d+):(\d+):(\d+(?:\.\d+)?)$/.exec(value ?? '');
  if (!m) return null;
  const ms = ((+(m[2] ?? 0) * 24 + +m[3]) * 60 + +m[4]) * 60000 + parseFloat(m[5]) * 1000;
  return m[1] ? -ms : ms;
}

/**
 * How far into the broadcast the teleprompter is, in ms (negative during the countdown). The room's
 * roundEndTime is when the last line ends; while paused the clock stands at the time that was left.
 */
export function broadcastElapsedMs(
  state: BreakingNewsState,
  room: { isPaused?: boolean; roundEndTime?: string; timeRemainingWhenPaused?: string } | null | undefined,
  now: number
): number | null {
  if (!room?.roundEndTime) return null;
  const total = totalMs(state);
  const paused = room.isPaused ? timeSpanMs(room.timeRemainingWhenPaused) : null;
  const remaining = paused ?? (Date.parse(room.roundEndTime) - now);
  return total - remaining;
}

/** Where the teleprompter is: the line on air and how far through it (0 to 1). */
export function scrollPosition(state: BreakingNewsState, elapsed: number): { line: number; progress: number } {
  if (elapsed < 0) return { line: 0, progress: 0 };
  let at = 0;
  for (let i = 0; i < state.broadcast.length; i++) {
    const ms = lineMs(state, state.broadcast[i]);
    if (elapsed < at + ms) return { line: i, progress: (elapsed - at) / ms };
    at += ms;
  }
  return { line: Math.max(0, state.broadcast.length - 1), progress: 1 };
}
