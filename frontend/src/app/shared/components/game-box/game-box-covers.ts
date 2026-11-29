/**
 * Cover pictures for game boxes, keyed by the game's catalogue id (Game.Id in the backend seed).
 *
 * To give a new game a picture, add one entry here:
 *   MyGame: { theme: 3, shapes: [rect(...), circle(...), poly(...), text(...)] }
 *
 * - Draw on a 100 x 100 grid with flat shapes; no outlines, gradients or images.
 * - `theme` (0 to 7) picks the box colours in styles/_game-themes.scss. Try one its neighbours on the shelf do not use.
 * - Fills are roles, not colours, so every theme keeps working: d = the game's colour, b and c = its two accents,
 *   w = white, n = navy, p = pink. Shapes paint in order, so put the background first.
 * - Keep it to one big, plain thing a small child can name (a cow, a potato, a lock), plus a detail or two.
 *
 * A game without an entry still gets a tangram cover in a stable colour, so a missing picture never breaks a card.
 */
/** Fill roles: d = game colour, b and c = accents, w = white, n = navy, p = pink. */
export type Fill = 'd' | 'b' | 'c' | 'w' | 'n' | 'p' | 'none';

export type BoxShape =
    | { kind: 'poly'; pts: string; f: Fill }
    | { kind: 'circle'; cx: number; cy: number; r: number; f: Fill; stroke?: Fill }
    | { kind: 'text'; x: number; y: number; t: string; f: Fill };

export interface BoxArt { theme: number; shapes: BoxShape[]; turn?: number }

const PIPS: Record<number, [number, number][]> = {
    1: [[0.5, 0.5]],
    2: [[0.27, 0.27], [0.73, 0.73]],
    3: [[0.27, 0.27], [0.5, 0.5], [0.73, 0.73]],
    5: [[0.27, 0.27], [0.73, 0.27], [0.5, 0.5], [0.27, 0.73], [0.73, 0.73]]
};

const square = (x: number, y: number, s: number) => `${x},${y} ${x + s},${y} ${x + s},${y + s} ${x},${y + s}`;
export const poly = (pts: string, f: Fill): BoxShape => ({ kind: 'poly', pts, f });
const rect = (x1: number, y1: number, x2: number, y2: number, f: Fill) => poly(`${x1},${y1} ${x2},${y1} ${x2},${y2} ${x1},${y2}`, f);
const round = (v: number) => Math.round(v * 10) / 10;

/** A star with `n` points, outer radius `r` and inner radius `ri`, point up. */
function star(cx: number, cy: number, r: number, ri: number, f: Fill, n = 5): BoxShape {
    const pts = Array.from({ length: n * 2 }, (_, i) => {
        const a = -Math.PI / 2 + (i * Math.PI) / n, rr = i % 2 ? ri : r;
        return `${round(cx + rr * Math.cos(a))},${round(cy + rr * Math.sin(a))}`;
    });
    return poly(pts.join(' '), f);
}

const circle = (cx: number, cy: number, r: number, f: Fill, stroke?: Fill): BoxShape => ({ kind: 'circle', cx, cy, r, f, stroke });

function dice(list: [number, number, number, number, Fill][]): BoxShape[] {
    return list.flatMap(([x, y, s, v, f]) => [
        poly(square(x, y, s), f),
        ...PIPS[v].map(([u, q]) => circle(x + u * s, y + q * s, s * 0.09, 'w'))
    ]);
}

function babble(): BoxShape[] {
    const shapes: BoxShape[] = [poly('0,0 100,0 100,100 0,100', 'd')];
    'BABLESORTWINGAME'.split('').forEach((t, i) => {
        const x = 4 + (i % 4) * 24, y = 4 + Math.floor(i / 4) * 24, hot = i >= 12;
        shapes.push(poly(square(x, y, 20), hot ? 'n' : 'w'));
        shapes.push({ kind: 'text', x: x + 10, y: y + 11, t, f: hot ? 'w' : 'n' });
    });
    return shapes;
}


export const COVERS: Record<string, BoxArt> = {
    Farkle: { theme: 0, shapes: dice([[4, 6, 28, 5, 'd'], [68, 6, 28, 1, 'p'], [36, 36, 28, 3, 'b'], [4, 66, 28, 2, 'b'], [68, 66, 28, 5, 'd']]) },
    Yacht: {
        theme: 1, shapes: [
            poly('48,6 48,62 10,62', 'd'), poly('53,20 53,62 88,62', 'b'), poly('48,2 48,10 60,6', 'p'),
            poly('4,68 96,68 82,86 18,86', 'n'), poly('10,92 42,92 48,98 16,98', 'b'), poly('56,92 84,92 90,98 62,98', 'b'),
            circle(30, 77, 4, 'w'), circle(50, 77, 4, 'w'), circle(70, 77, 4, 'w')
        ]
    },
    Babble: { theme: 2, shapes: babble() },
    CloverMinded: {
        theme: 3, shapes: [
            poly('50,4 68,22 50,40 32,22', 'd'), poly('72,26 90,44 72,62 54,44', 'b'), poly('50,48 68,66 50,84 32,66', 'd'),
            poly('28,26 46,44 28,62 10,44', 'b'), poly('54,86 64,86 80,100 70,100', 'c')
        ]
    },
    FourInARow: {
        theme: 4, shapes: [
            poly('8,32 92,32 92,98 8,98', 'd'), poly('52,20 64,20 58,27', 'd'), circle(58, 10, 8, 'b'),
            ...([[23, 49, 'w'], [42, 49, 'w'], [61, 49, 'w'], [80, 49, 'b'], [23, 65, 'w'], [42, 65, 'c'], [61, 65, 'b'], [80, 65, 'c'],
            [23, 81, 'b'], [42, 81, 'b'], [61, 81, 'c'], [80, 81, 'c']] as [number, number, Fill][]).map(([x, y, f]) => circle(x, y, 7, f))
        ]
    },
    Warships: {
        theme: 5, shapes: [
            poly('4,64 96,64 84,80 16,80', 'd'), poly('34,42 56,42 56,64 34,64', 'n'), poly('56,64 56,48 72,64', 'n'),
            poly('14,56 30,56 30,64 8,64', 'n'), poly('12,88 46,88 52,94 18,94', 'b'), poly('60,88 80,88 86,94 66,94', 'b'),
            circle(80, 20, 13, 'none', 'c'), circle(80, 20, 4, 'c')
        ]
    },
    Pictophone: {
        theme: 6, shapes: [
            poly('18,4 86,4 86,56 18,56', 'd'), poly('24,10 80,10 80,50 24,50', 'w'), poly('28,48 44,26 60,48', 'n'),
            poly('50,48 62,34 76,48', 'd'), poly('14,66 70,66 70,84 14,84', 'd'), poly('70,66 94,75 70,84', 'b'),
            poly('87,72 94,75 87,78', 'n'), poly('4,66 14,66 14,84 4,84', 'p'), circle(70, 20, 5, 'p')
        ]
    },
    NomDeCode: {
        theme: 7, shapes: [
            poly('6,30 26,10 46,30 26,50', 'd'), poly('44,26 94,26 94,34 44,34', 'd'), poly('74,34 82,34 82,44 74,44', 'b'),
            poly('86,34 94,34 94,48 86,48', 'c'), poly('30,62 60,62 60,94 30,94', 'b'), poly('64,62 94,62 94,94 64,94', 'c'),
            circle(26, 30, 6, 'w')
        ]
    },

    // Family games
    AnimalSounds: {
        theme: 3, shapes: [
            poly('4,22 26,24 18,42', 'd'), poly('96,22 74,24 82,42', 'd'),
            poly('28,24 32,6 40,22', 'c'), poly('60,22 68,6 72,24', 'c'),
            poly('24,22 76,22 84,50 72,82 28,82 16,50', 'w'), poly('24,22 44,22 38,40 20,40', 'c'), poly('70,46 80,46 76,60', 'c'),
            circle(38, 48, 4.5, 'n'), circle(62, 48, 4.5, 'n'),
            poly('30,62 70,62 78,74 68,90 32,90 22,74', 'p'), circle(42, 75, 3.5, 'n'), circle(58, 75, 3.5, 'n')
        ]
    },
    HotPotato: {
        theme: 6, shapes: [
            poly('26,36 28,18 36,24 42,4 52,20 60,8 64,24 74,14 78,36', 'p'), poly('38,32 42,20 48,26 54,16 58,30', 'b'),
            poly('22,40 40,28 70,28 88,44 88,70 68,88 38,90 16,74 12,54', 'd'),
            circle(36, 46, 3, 'b'), circle(70, 42, 3, 'b'), circle(74, 70, 3.5, 'b'), circle(30, 72, 3, 'b'),
            circle(44, 56, 4, 'n'), circle(62, 56, 4, 'n'), poly('44,68 62,68 53,76', 'n'),
            rect(0, 48, 8, 52, 'c'), rect(2, 60, 8, 64, 'c'), rect(0, 72, 6, 76, 'c')
        ]
    },
    PictureBingo: {
        theme: 1, shapes: [
            rect(4, 4, 96, 96, 'd'),
            ...[12, 40, 68].flatMap(x => [12, 40, 68].map(y => rect(x, y, x + 24, y + 24, 'w'))),
            circle(24, 24, 9, 'p'), circle(52, 52, 9, 'p'), circle(80, 80, 9, 'p'),
            poly('52,16 62,32 42,32', 'c'), circle(80, 24, 7, 'b'), rect(17, 45, 31, 59, 'b'),
            star(80, 52, 9, 4, 'c'), poly('24,72 32,80 24,88 16,80', 'c'), rect(45, 75, 59, 85, 'b')
        ]
    },
    CauldronChaos: {
        theme: 7, shapes: [
            circle(40, 24, 7, 'c'), circle(60, 16, 5, 'c'), circle(50, 6, 3.5, 'w'), circle(28, 10, 3, 'c'),
            poly('74,18 78,26 74,34 70,26', 'b'),
            poly('14,34 86,34 88,42 12,42', 'c'), rect(6, 40, 94, 50, 'd'),
            poly('12,50 88,50 82,78 66,90 34,90 18,78', 'n'), poly('28,88 36,88 30,98', 'n'), poly('64,88 72,88 70,98', 'n'),
            circle(32, 64, 4, 'w')
        ]
    }
};
