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
/** A stretch of game time where the script moves at `speed` times normal (matches the server's SpeedSegment). */
export interface SpeedSegment {
  startMs: number;
  endMs: number;
  speed: number;
}

export interface BreakingNewsState {
  phase: BreakingNewsPhase;
  playerOrder: string[];
  names: Record<string, string | null>;
  storyNumber: number;
  totalStories: number;
  writingSeconds: number;
  anchorConnectionId: string;
  scriptTitle: string;
  /** Legacy emoji for older clients. New clients render scriptIconClass. */
  scriptIcon: string;
  scriptIconClass?: string;
  scriptIndex: number;
  scriptLines: string[];
  /** Game time left in the broadcast, from the start of the lines. The room's roundEndTime is this, from now. */
  broadcastGameMs?: number;
  /** Speed windows in game time. Outside them the script moves at normal speed. */
  speedSegments?: SpeedSegment[];
  /** The writers' shared sabotage meter at sabotageMeterUpdatedAt. It refills over real time. */
  sabotageMeter?: number;
  sabotageMeterUpdatedAt?: string | null;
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
/** Matches BreakingNewsGameService's sabotage constants. */
export const SPEED_FAST = 1.5;
export const SPEED_SLOW = 0.6;
export const SPEED_COST = 50;
export const SABOTAGE_METER_MAX = 100;
export const SABOTAGE_REFILL_PER_SECOND = 5;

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

/** How far the script has moved, at normal speed, after this much game time (mirrors BreakingNewsGameService.NormalMsAt). */
export function normalMsAt(state: BreakingNewsState, gameMs: number): number {
  if (gameMs <= 0) return gameMs;
  let moved = 0;
  let cursor = 0;
  for (const seg of [...(state.speedSegments ?? [])].sort((a, b) => a.startMs - b.startMs)) {
    if (seg.startMs > cursor) {
      const gap = Math.min(gameMs, seg.startMs) - cursor;
      moved += gap;
      cursor += gap;
    }
    if (cursor >= gameMs) break;
    const span = Math.min(gameMs, seg.endMs) - cursor;
    if (span > 0) {
      moved += span * seg.speed;
      cursor += span;
    }
    if (cursor >= gameMs) break;
  }
  return moved + (gameMs - cursor);
}

/** The speed window on right now, if any (game time from the start of the lines). */
export function activeSpeedWindow(state: BreakingNewsState, gameMs: number): SpeedSegment | null {
  return (state.speedSegments ?? []).find(s => gameMs >= s.startMs && gameMs < s.endMs) ?? null;
}

/** The sabotage meter now: its last value plus the refill since, up to the maximum. */
export function sabotageMeterAt(state: BreakingNewsState, now: number): number {
  const base = state.sabotageMeter ?? SABOTAGE_METER_MAX;
  const since = state.sabotageMeterUpdatedAt ? Date.parse(state.sabotageMeterUpdatedAt) : NaN;
  if (Number.isNaN(since) || now <= since) return base;
  return Math.min(SABOTAGE_METER_MAX, base + ((now - since) / 1000) * SABOTAGE_REFILL_PER_SECOND);
}

/**
 * How far the script has moved, in ms at normal speed (negative during the countdown). The room's roundEndTime
 * is when the broadcast's game time runs out; while paused the clock stands at the time that was left.
 */
export function broadcastGameElapsedMs(
  state: BreakingNewsState,
  room: { isPaused?: boolean; roundEndTime?: string; timeRemainingWhenPaused?: string } | null | undefined,
  now: number
): number | null {
  if (!room?.roundEndTime) return null;
  const paused = room.isPaused ? timeSpanMs(room.timeRemainingWhenPaused) : null;
  const remaining = paused ?? (Date.parse(room.roundEndTime) - now);
  return (state.broadcastGameMs ?? totalMs(state)) - remaining;
}

export function broadcastElapsedMs(
  state: BreakingNewsState,
  room: { isPaused?: boolean; roundEndTime?: string; timeRemainingWhenPaused?: string } | null | undefined,
  now: number
): number | null {
  const gameMs = broadcastGameElapsedMs(state, room, now);
  return gameMs === null ? null : normalMsAt(state, gameMs);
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
