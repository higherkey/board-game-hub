import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { GameDefinition } from '../../../services/game-data.service';
import { BoxArt, BoxShape, COVERS, Fill, poly } from './game-box-covers';

export type { BoxShape };

/** The seven pieces of a tangram square, on the 100 x 100 art grid. */
const TANGRAM = ['0,0 100,0 50,50', '0,0 50,50 0,100', '100,0 100,50 75,75 75,25', '75,25 75,75 50,50',
    '50,50 75,75 50,100 25,75', '25,75 50,100 0,100', '100,50 100,100 50,100'];
const TANGRAM_FILLS: Fill[][] = [
    ['d', 'b', 'n', 'p', 'w', 'c', 'd'],
    ['b', 'd', 'c', 'w', 'n', 'p', 'b'],
    ['d', 'n', 'b', 'c', 'p', 'w', 'n'],
    ['n', 'd', 'p', 'b', 'c', 'd', 'w']
];

function hash(id: string): number {
    let h = 0;
    for (const ch of id) h = (h * 31 + (ch.codePointAt(0) ?? 0)) >>> 0;
    return h;
}

export const GAME_BOX_THEMES = 8;

/** Colour theme (0 to 7) for a game, shared by its box and anything that previews it, such as playlist spines. */
export function gameBoxTheme(id: string): number {
    return COVERS[id]?.theme ?? hash(id) % GAME_BOX_THEMES;
}

export function gameBoxArt(id: string): BoxArt {
    const cover = COVERS[id];
    if (cover) return cover;
    const h = hash(id);
    // Unsigned shifts: the hash can exceed 2^31, and a signed shift would make the index negative.
    const fills = TANGRAM_FILLS[(h >>> 3) % TANGRAM_FILLS.length];
    return { theme: h % GAME_BOX_THEMES, turn: ((h >>> 5) % 4) * 90, shapes: TANGRAM.map((pts, i) => poly(pts, fills[i])) };
}

export function playerRange(game: Pick<GameDefinition, 'minPlayers' | 'maxPlayers'>): string {
    return game.minPlayers === game.maxPlayers
        ? `${game.minPlayers} players`
        : `${game.minPlayers} to ${game.maxPlayers} players`;
}

/** A game's box: its colour on the title band and edge, a tangram cover, and the player count. */
@Component({
    selector: 'app-game-box',
    standalone: true,
    // A box is a printed object: it looks the same on a dark shelf as on a light one.
    host: { class: 'theme-light' },
    templateUrl: './game-box.component.html',
    styleUrls: ['./game-box.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class GameBoxComponent {
    readonly game = input.required<Pick<GameDefinition, 'id' | 'name' | 'minPlayers' | 'maxPlayers'>>();

    protected readonly art = computed(() => gameBoxArt(this.game().id));
    protected readonly players = computed(() => playerRange(this.game()));
    protected readonly turn = computed(() => {
        const turn = this.art().turn;
        return turn ? `rotate(${turn} 50 50)` : null;
    });
}
