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
const text = (x: number, y: number, t: string, f: Fill): BoxShape => ({ kind: 'text', x, y, t, f });
const round = (v: number) => Math.round(v * 10) / 10;

/** A star with `n` points, outer radius `r` and inner radius `ri`, point up. */
function star(cx: number, cy: number, r: number, ri: number, f: Fill, n = 5): BoxShape {
    const pts = Array.from({ length: n * 2 }, (_, i) => {
        const a = -Math.PI / 2 + (i * Math.PI) / n, rr = i % 2 ? ri : r;
        return `${round(cx + rr * Math.cos(a))},${round(cy + rr * Math.sin(a))}`;
    });
    return poly(pts.join(' '), f);
}

/** A pie slice from angle `a0` to `a1` in degrees (0 = right, 270 = straight up). */
function wedge(cx: number, cy: number, r: number, a0: number, a1: number, f: Fill): BoxShape {
    const steps = Math.max(2, Math.ceil((a1 - a0) / 6));
    const pts = [`${cx},${cy}`];
    for (let i = 0; i <= steps; i++) {
        const a = ((a0 + ((a1 - a0) * i) / steps) * Math.PI) / 180;
        pts.push(`${round(cx + r * Math.cos(a))},${round(cy + r * Math.sin(a))}`);
    }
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
    },

    // Word and party games
    BreakingNews: {
        theme: 0, shapes: [
            poly('42,14 48,14 32,2', 'd'), poly('52,14 58,14 68,2', 'd'),
            rect(6, 14, 94, 74, 'd'), rect(12, 20, 88, 66, 'w'),
            circle(50, 36, 8, 'n'), poly('38,48 62,48 66,62 34,62', 'n'), poly('20,54 80,54 84,66 16,66', 'b'),
            circle(80, 28, 4, 'c'),
            rect(6, 80, 94, 94, 'c'), rect(12, 85, 30, 89, 'w'), rect(36, 85, 60, 89, 'w'), rect(66, 85, 88, 89, 'w')
        ]
    },
    Deepfake: {
        theme: 1, shapes: [
            rect(48, 10, 52, 24, 'c'), circle(50, 9, 5, 'p'),
            rect(10, 40, 20, 62, 'b'), rect(80, 40, 90, 62, 'b'),
            rect(20, 24, 80, 78, 'd'),
            rect(30, 36, 46, 52, 'w'), rect(54, 36, 70, 52, 'w'), circle(38, 44, 4, 'n'), circle(62, 44, 4, 'n'),
            rect(32, 62, 68, 68, 'b'),
            circle(78, 26, 8, 'p'), poly('72,30 80,30 76,46', 'p'), circle(24, 76, 5, 'p'),
            poly('8,92 52,86 54,92 10,98', 'c'), poly('52,86 64,84 66,94 54,92', 'p')
        ]
    },
    LostInTranslation: {
        theme: 4, shapes: [
            rect(6, 8, 64, 46, 'd'), poly('16,46 30,46 12,60', 'd'), text(35, 27, 'HELLO', 'w'),
            rect(36, 54, 94, 90, 'c'), poly('84,90 70,90 88,100', 'c'), text(65, 72, 'JELLO', 'n'),
            circle(20, 80, 11, 'b'), text(20, 80, '?', 'w'),
            poly('74,18 86,18 86,10 96,22 86,34 86,26 74,26', 'b')
        ]
    },
    Courtship: {
        theme: 2, shapes: [
            circle(42, 14, 9, 'p'), circle(58, 14, 9, 'p'), poly('33.5,17 66.5,17 50,34', 'p'),
            rect(6, 38, 94, 92, 'b'), poly('6,92 50,62 94,92', 'w'), poly('6,38 94,38 50,70', 'd'),
            circle(50, 68, 6, 'c')
        ]
    },
    OneAndOnly: {
        theme: 2, shapes: [
            poly('6,30 30,24 38,80 14,86', 'b'), poly('94,30 70,24 62,80 86,86', 'c'),
            rect(30, 12, 70, 90, 'd'), rect(36, 18, 64, 84, 'w'),
            star(50, 51, 16, 7, 'd'), circle(50, 24, 2.5, 'p'), circle(50, 78, 2.5, 'p')
        ]
    },
    Poppycock: {
        theme: 7, shapes: [
            circle(50, 15, 13, 'b'), text(50, 15, '?', 'w'),
            poly('4,86 50,94 96,86 96,92 50,100 4,92', 'd'),
            poly('6,32 48,38 48,90 6,84', 'w'), poly('52,38 94,32 94,84 52,90', 'w'),
            rect(12, 48, 40, 51, 'd'), rect(12, 58, 40, 61, 'd'), rect(12, 68, 32, 71, 'd'),
            rect(60, 48, 88, 51, 'd'), rect(60, 58, 88, 61, 'c'), rect(60, 68, 80, 71, 'd')
        ]
    },
    Scatterbrain: {
        theme: 0, shapes: [
            poly('34,2 66,12 56,44 24,34', 'd'), text(45, 23, 'S', 'w'),
            rect(8, 50, 72, 96, 'w'),
            rect(14, 57, 22, 65, 'c'), rect(26, 59, 64, 63, 'b'),
            rect(14, 70, 22, 78, 'c'), rect(26, 72, 58, 76, 'b'),
            rect(14, 83, 22, 91, 'c'), rect(26, 85, 62, 89, 'b'),
            poly('78,90 88,40 96,42 86,92', 'c'), poly('78,90 86,92 80,100', 'n')
        ]
    },
    Wisecrack: {
        theme: 2, shapes: [
            rect(6, 10, 90, 60, 'd'), poly('20,60 38,60 14,80', 'd'),
            text(32, 27, 'HA', 'w'), text(62, 44, 'HA!', 'b'),
            circle(76, 82, 13, 'c'), circle(70, 82, 2.5, 'w'), circle(76, 82, 2.5, 'w'), circle(82, 82, 2.5, 'w'),
            star(88, 8, 8, 3.5, 'p')
        ]
    },
    FoleyArtist: {
        theme: 6, shapes: [
            poly('20,18 14,30 20,42 16,42 10,30 16,18', 'p'), poly('80,18 86,30 80,42 84,42 90,30 84,18', 'p'),
            poly('10,10 4,30 10,50 6,50 0,30 6,10', 'p'), poly('90,10 96,30 90,50 94,50 100,30 94,10', 'p'),
            rect(24, 28, 30, 60, 'c'), rect(70, 28, 76, 60, 'c'), rect(24, 56, 76, 62, 'c'),
            circle(50, 30, 20, 'd'),
            ...[40, 50, 60].flatMap(x => [22, 32, 42].map(y => circle(x, y, 2.5, 'b'))),
            rect(47, 62, 53, 84, 'c'), poly('28,84 72,84 78,94 22,94', 'c')
        ]
    },
    Symbology: {
        theme: 1, shapes: [
            rect(2, 2, 98, 98, 'd'),
            rect(8, 8, 46, 46, 'w'), rect(54, 8, 92, 46, 'w'), rect(8, 54, 46, 92, 'w'), rect(54, 54, 92, 92, 'w'),
            circle(27, 27, 9, 'p'), poly('27,12 30,16 24,16', 'p'), poly('27,42 30,38 24,38', 'p'),
            poly('12,27 16,24 16,30', 'p'), poly('42,27 38,24 38,30', 'p'),
            poly('58,40 70,18 78,32 82,26 88,40', 'c'),
            circle(21, 67, 7, 'p'), circle(33, 67, 7, 'p'), poly('14,70 40,70 27,86', 'p'),
            circle(73, 68, 10, 'b'), rect(68, 76, 78, 86, 'n')
        ]
    },
    Spectrum: {
        theme: 3, shapes: [
            wedge(50, 74, 46, 180, 216, 'b'), wedge(50, 74, 46, 216, 252, 'w'), wedge(50, 74, 46, 252, 288, 'd'),
            wedge(50, 74, 46, 288, 324, 'p'), wedge(50, 74, 46, 324, 360, 'b'),
            poly('47,72 53,76 82,40', 'n'), circle(50, 74, 7, 'n'),
            rect(2, 78, 98, 88, 'c'), poly('8,92 20,88 20,96', 'd'), poly('92,92 80,88 80,96', 'd')
        ]
    },

    // Team, strategy and hidden-role games
    CodeBreaker: {
        theme: 5, shapes: [
            circle(14, 9, 5, 'c'), circle(38, 9, 5, 'b'), circle(62, 9, 5, 'w'), circle(86, 9, 5, 'n'),
            circle(50, 44, 20, 'none', 'c'),
            rect(22, 46, 78, 96, 'd'),
            circle(50, 64, 6, 'w'), poly('46,66 54,66 50,82', 'w')
        ]
    },
    GreatMinds: {
        theme: 4, shapes: [
            star(22, 22, 16, 7, 'b'),
            rect(6, 56, 34, 96, 'd'), text(20, 70, '1', 'w'),
            rect(36, 42, 64, 96, 'c'), text(50, 56, '2', 'w'),
            rect(66, 28, 94, 96, 'n'), text(80, 42, '3', 'w')
        ]
    },
    SilentHeist: {
        theme: 5, shapes: [
            poly('0,14 4,10 100,58 96,62', 'c'), poly('100,14 96,10 0,58 4,62', 'c'),
            poly('32,24 68,24 82,40 18,40', 'b'), poly('18,40 50,40 50,80', 'w'), poly('50,40 82,40 50,80', 'd'),
            poly('40,24 50,40 60,24', 'w'),
            rect(26, 84, 74, 96, 'n')
        ]
    },
    Terminal: {
        theme: 4, shapes: [
            rect(6, 8, 94, 72, 'd'), rect(12, 14, 88, 64, 'n'),
            text(23, 27, '>', 'c'), rect(30, 32, 40, 35, 'c'),
            rect(20, 42, 70, 45, 'w'), rect(20, 51, 56, 54, 'w'),
            circle(80, 22, 4, 'b'),
            poly('42,72 58,72 62,84 38,84', 'd'), rect(24, 84, 76, 92, 'd')
        ]
    },
    UniversalTranslator: {
        theme: 3, shapes: [
            poly('34,18 36,20 20,4 18,6', 'd'), poly('66,18 64,20 80,4 82,6', 'd'), circle(19, 5, 4, 'p'), circle(81, 5, 4, 'p'),
            poly('50,12 78,24 84,48 66,80 50,88 34,80 16,48 22,24', 'd'),
            poly('20,40 32,40 46,50 42,60 30,58', 'n'), poly('80,40 68,40 54,50 58,60 70,58', 'n'),
            circle(30, 46, 2.5, 'w'), circle(70, 46, 2.5, 'w'), poly('40,68 60,68 56,74 44,74', 'b'),
            rect(70, 80, 98, 98, 'w'), poly('72,80 80,80 70,72', 'w'), rect(75, 86, 93, 89, 'c'), rect(75, 92, 87, 95, 'c')
        ]
    },
    SushiTrain: {
        theme: 0, shapes: [
            poly('8,8 72,24 72,28 8,12', 'd'), poly('14,2 76,16 76,20 14,6', 'd'),
            circle(28, 50, 15, 'b'), circle(72, 50, 15, 'b'),
            rect(18, 46, 38, 58, 'w'), poly('16,42 40,40 40,48 16,48', 'c'),
            circle(72, 50, 10, 'n'), circle(72, 50, 6.5, 'w'), circle(72, 50, 3, 'c'),
            rect(4, 66, 96, 80, 'd'), circle(14, 73, 4, 'w'), circle(50, 73, 4, 'w'), circle(86, 73, 4, 'w'),
            poly('36,84 46,90 36,96', 'b'), poly('52,84 62,90 52,96', 'b')
        ]
    }
};
