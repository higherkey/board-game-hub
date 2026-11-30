import { ComponentFixture, TestBed } from '@angular/core/testing';
import { GameBoxComponent, gameBoxArt, gameBoxTheme, playerRange } from './game-box.component';
import { COVERS } from './game-box-covers';
import { BUNDLED_GAME_CATALOGUE } from '../../../data/game-catalogue.generated';

describe('GameBoxComponent', () => {
    let fixture: ComponentFixture<GameBoxComponent>;

    beforeEach(async () => {
        await TestBed.configureTestingModule({ imports: [GameBoxComponent] }).compileComponents();
        fixture = TestBed.createComponent(GameBoxComponent);
    });

    it('shows the name, the player count and the drawn cover for a known game', () => {
        fixture.componentRef.setInput('game', { id: 'Farkle', name: 'Farkle', minPlayers: 1, maxPlayers: 8 });
        fixture.detectChanges();
        const el: HTMLElement = fixture.nativeElement;
        expect(el.querySelector('.gb-title')?.textContent?.trim()).toBe('Farkle');
        expect(el.querySelector('.gb-meta')?.textContent?.trim()).toBe('1 to 8 players');
        expect(el.querySelector('.gb')?.classList).toContain('gb--t0');
        // Five dice: five squares plus their pips.
        expect(el.querySelectorAll('.gb-cover polygon').length).toBe(5);
    });

    it('gives every game on the shelf its own drawn cover', () => {
        const ids = BUNDLED_GAME_CATALOGUE.games.map(g => g.id);
        expect(ids.length).toBeGreaterThan(0);
        for (const id of ids) {
            expect(COVERS[id]).withContext(`${id} has no cover in game-box-covers.ts`).toBeDefined();
            expect(gameBoxArt(id)).toBe(COVERS[id]);
        }
    });

    it('gives a game without a drawn cover a stable tangram in one of the eight colours', () => {
        const first = gameBoxArt('BrandNewGame');
        expect(gameBoxArt('BrandNewGame')).toEqual(first);
        expect(first.shapes.length).toBe(7);
        for (const id of ['BrandNewGame', 'AnotherGame', 'Mystery', 'x']) {
            const theme = gameBoxTheme(id);
            expect(theme).toBeGreaterThanOrEqual(0);
            expect(theme).toBeLessThan(8);
            expect(gameBoxArt(id).theme).toBe(theme);
        }
    });

    it('draws letters, outlined rings and turned tangrams', () => {
        const render = (id: string) => {
            fixture.componentRef.setInput('game', { id, name: id, minPlayers: 2, maxPlayers: 4 });
            fixture.detectChanges();
            return fixture.nativeElement as HTMLElement;
        };
        expect([...render('Babble').querySelectorAll('.gb-letter')].map(t => t.textContent).join('')).toBe('BABLESORTWINGAME');
        expect(render('Warships').querySelector('circle.s-c')).not.toBeNull();

        const turned = ['BrandNewGame', 'AnotherGame', 'Mystery', 'Placeholder', 'Unknown', 'NotYetDrawn', 'x', 'y']
            .find(id => gameBoxArt(id).turn);
        expect(turned).toBeDefined();
        expect(render(turned!).querySelector('.gb-cover g')?.getAttribute('transform')).toMatch(/^rotate\(\d+ 50 50\)$/);
    });

    it('reads the player range plainly', () => {
        expect(playerRange({ minPlayers: 2, maxPlayers: 2 })).toBe('2 players');
        expect(playerRange({ minPlayers: 3, maxPlayers: 6 })).toBe('3 to 6 players');
    });
});
