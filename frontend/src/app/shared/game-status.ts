import type { GameDefinition } from '../services/game-data.service';

export type GameStatus = GameDefinition['status'];

export interface GameStatusInfo {
    /** What players see on the badge. */
    label: string;
    /** One line on what the label means, for the legend and tooltips. */
    blurb: string;
    /** Order on the shelf when sorting by status: ready to play first. */
    rank: number;
}

/**
 * How each catalogue status reads to players. The badge, the shelf legend and the
 * game pages all take their words from here, so a status never reads two ways.
 */
export const GAME_STATUS: Record<GameStatus, GameStatusInfo> = {
    Deployed: { label: 'Live', blurb: 'Finished and ready to play.', rank: 0 },
    Testing: { label: 'Beta', blurb: 'Ready to play, still getting polish.', rank: 1 },
    InDevelopment: { label: 'Under construction', blurb: 'Being built. Try it early, but expect rough edges.', rank: 2 },
    Backlog: { label: 'Coming soon', blurb: 'On the way. Not playable yet.', rank: 3 }
};

export const GAME_STATUS_ORDER: GameStatus[] = ['Deployed', 'Testing', 'InDevelopment', 'Backlog'];

export const statusInfo = (status: string): GameStatusInfo =>
    GAME_STATUS[status as GameStatus] ?? GAME_STATUS.Backlog;

/** Live and Beta games can be hosted for real. */
export const isPlayable = (g: Pick<GameDefinition, 'status'>): boolean =>
    g.status === 'Deployed' || g.status === 'Testing';

/** Everything but Coming soon can be started from the host screen. */
export const canHost = (g: Pick<GameDefinition, 'status'>): boolean =>
    isPlayable(g) || g.status === 'InDevelopment';

export const statusRank = (g: Pick<GameDefinition, 'status'>): number => statusInfo(g.status).rank;
