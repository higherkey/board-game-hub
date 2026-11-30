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
}

export interface BroadcastLine {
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

/** Each writer's own words (spare words belong to nobody), plus a bulletin that made it on air. */
export function writerCards(state: BreakingNewsState): WriterCard[] {
  return state.writers.map(id => {
    const words = state.slots
      .filter(s => s.ownerId === id && !s.isFallback && !!s.currentValue)
      .map(s => s.currentValue as string);
    const bulletinLine = state.broadcast.find(l => l.bulletinBy === id);
    return {
      id,
      name: nameOf(state, id),
      words,
      bulletin: bulletinLine ? bulletinLine.segments.map(s => s.text).join('') : ''
    };
  });
}

/** Everyone in seat order with their points, highest first. */
export function standings(state: BreakingNewsState): { id: string; name: string; points: number; story: number }[] {
  return state.playerOrder
    .map(id => ({ id, name: nameOf(state, id), points: state.points[id] ?? 0, story: state.storyPoints[id] ?? 0 }))
    .sort((a, b) => b.points - a.points);
}
