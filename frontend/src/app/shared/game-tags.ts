import { GameDefinition } from '../services/game-data.service';

/**
 * Tag for games little kids can play (no reading needed, or an adult can help).
 * To tag a game, add "Kids" to its Tags in AppDbContext seeds (with a migration),
 * then run npm run catalogue:generate. The shelf picks it up from there.
 */
export const KIDS_TAG = 'Kids';

/** A game's tags, split from the comma-separated seed string. */
export function gameTags(game: Pick<GameDefinition, 'tags'>): string[] {
    return (game.tags ?? '').split(',').map(t => t.trim()).filter(Boolean);
}

/** True when the game has any of the given tags. */
export function hasTag(game: Pick<GameDefinition, 'tags'>, ...tags: string[]): boolean {
    return gameTags(game).some(t => tags.includes(t));
}

/** True for games tagged for little kids. */
export function isKidsGame(game: Pick<GameDefinition, 'tags'>): boolean {
    return hasTag(game, KIDS_TAG);
}
