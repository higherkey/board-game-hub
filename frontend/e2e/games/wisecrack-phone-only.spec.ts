import { test, expect, Page } from '@playwright/test';
import { MultiplayerTestHelper, selectGame, setReady } from '../helpers/multiplayer';

// Needs the API on :5109 and the dev server on :4200. Three phones and no Table play a whole Wisecrack round.
test('Wisecrack plays a full round with phones only', async ({ browser }) => {
    test.setTimeout(120_000);
    const helper = new MultiplayerTestHelper(browser);
    const host = await helper.createHost('Ann', { isTable: false });
    await host.page.setViewportSize({ width: 390, height: 844 });
    const guests = [
        await helper.createGuest(host.roomCode, 'Bo', { isMobile: true }),
        await helper.createGuest(host.roomCode, 'Cy', { isMobile: true })
    ];
    const phones: Page[] = [host.page, ...guests.map(g => g.page)];

    await selectGame(host.page, 'Wisecrack');
    for (const page of phones) await setReady(page);
    const start = host.page.getByRole('button', { name: /START GAME/ });
    await expect(start).toBeEnabled({ timeout: 10_000 });
    await start.click();

    // Writing: every phone answers every prompt it was given.
    for (const page of phones) {
        const boxes = page.getByLabel('Your response to prompt');
        await expect(boxes.first()).toBeVisible({ timeout: 15_000 });
        for (let left = await boxes.count(); left > 0; left--) {
            await boxes.first().fill(`Joke ${left}`);
            await page.getByRole('button', { name: 'Submit Answer' }).first().click();
            await expect(boxes).toHaveCount(left - 1, { timeout: 10_000 });
        }
    }

    // Battles: phones show the answers, the audience votes, and the host's phone moves on.
    for (let battle = 0; battle < 10; battle++) {
        const next = host.page.getByRole('button', { name: /Next battle/ });
        const over = host.page.getByText('Round finished');
        await expect(next.or(over).or(host.page.getByRole('button', { name: /^Vote for:/ })).first()).toBeVisible({ timeout: 15_000 });
        if (await over.isVisible()) break;
        for (const page of phones) {
            const vote = page.locator('button[aria-label^="Vote for:"]:enabled').first();
            if (await vote.count()) await vote.click();
        }
        await expect(next).toBeVisible({ timeout: 15_000 });
        await expect(host.page.getByText(/wins!|It's a tie!/)).toBeVisible();
        if (battle === 0) await host.page.screenshot({ path: 'test-results/wisecrack-phone-only-battle.png' });
        await next.click();
    }

    for (const page of phones) {
        await expect(page.getByText('Round finished')).toBeVisible({ timeout: 15_000 });
        await expect(page.locator('ol.list-group li')).toHaveCount(3);
    }
    await host.page.screenshot({ path: 'test-results/wisecrack-phone-only-result.png' });

    // The room's own NEXT ROUND button on the host's phone starts round 2 with no Table.
    await host.page.getByRole('button', { name: 'NEXT ROUND' }).click();
    for (const page of phones) await expect(page.getByLabel('Your response to prompt').first()).toBeVisible({ timeout: 15_000 });

    await host.context.close();
    for (const g of guests) await g.context.close();
});
