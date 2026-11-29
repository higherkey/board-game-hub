/**
 * Board rules shared by the Babble views, matching the server's check:
 * a word is traced through touching tiles (sideways or diagonal), each tile used once,
 * and a Q tile reads as "QU".
 */

/** The letters a tile adds to a word. */
export function tileLetters(char: string): string {
    const upper = char.toUpperCase();
    return upper === 'Q' ? 'QU' : upper;
}

/** True when tiles a and b touch on a size x size board, diagonals included. */
export function areTilesAdjacent(a: number, b: number, size: number): boolean {
    if (a === b || size <= 0) return false;
    const rowGap = Math.abs(Math.floor(a / size) - Math.floor(b / size));
    const colGap = Math.abs((a % size) - (b % size));
    return rowGap <= 1 && colGap <= 1;
}

/** The word spelled by a trace of tile indices. */
export function wordFromPath(path: readonly number[], grid: readonly string[]): string {
    return path.map(i => tileLetters(grid[i] ?? '')).join('');
}

/** One trace of tiles that spells the word, or null when the board can't make it. */
export function findWordPath(word: string, grid: readonly string[]): number[] | null {
    const target = word.trim().toUpperCase();
    const size = Math.round(Math.sqrt(grid.length));
    if (!target || size * size !== grid.length) return null;

    const used = new Array<boolean>(grid.length).fill(false);
    const path: number[] = [];

    const walk = (index: number, at: number): boolean => {
        const letters = tileLetters(grid[index]);
        if (!target.startsWith(letters, at)) return false;
        used[index] = true;
        path.push(index);
        const next = at + letters.length;
        if (next === target.length) return true;
        for (let i = 0; i < grid.length; i++) {
            if (!used[i] && areTilesAdjacent(index, i, size) && walk(i, next)) return true;
        }
        used[index] = false;
        path.pop();
        return false;
    };

    for (let i = 0; i < grid.length; i++) {
        if (walk(i, 0)) return [...path];
    }
    return null;
}
