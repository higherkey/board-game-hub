import { test, expect, Page } from '@playwright/test';
import { MultiplayerTestHelper, selectGame, setReady } from '../helpers/multiplayer';

// Needs the API on :5109 and the dev server on :4200. Three players and no Table play a whole Wisecrack round,
// once on phones and once each on their own computer.
for (const device of ['phone', 'computer'] as const) {
test(`Wisecrack plays a full round with no Table, every player on a ${device}`, async ({ browser }) => {
    test.setTimeout(120_000);
    const isMobile = device === 'phone';
    const helper = new MultiplayerTestHelper(browser);
    const host = await helper.createHost('Ann', { isTable: false });
    if (isMobile) await host.page.setViewportSize({ width: 390, height: 844 });
    const guests = [
        await helper.createGuest(host.roomCode, 'Bo', { isMobile }),
        await helper.createGuest(host.roomCode, 'Cy', { isMobile })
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
        // Not `next`: the last battle's button can linger for a moment after it is pressed.
        await expect(over.or(host.page.locator('button[aria-label^="Vote for:"]')).first()).toBeVisible({ timeout: 15_000 });
        if (await over.isVisible()) break;
        // Wait for every screen to reach the open battle before anyone votes: the last vote ends it.
        for (const page of phones) {
            await expect(page.locator('button[aria-label^="Vote for:"]').first()).toBeVisible({ timeout: 10_000 });
        }
        for (const page of phones) {
            const vote = page.locator('button[aria-label^="Vote for:"]:enabled').first();
            if (await vote.count()) await vote.click();
        }
        await expect(next).toBeVisible({ timeout: 15_000 });
        await expect(host.page.getByText(/wins!|It's a tie!/)).toBeVisible();
        if (battle === 0) await host.page.screenshot({ path: `test-results/wisecrack-no-table-${device}-battle.png` });
        await next.click();
    }

    for (const page of phones) {
        await expect(page.getByText('Round finished')).toBeVisible({ timeout: 15_000 });
        await expect(page.locator('ol.list-group li')).toHaveCount(3);
    }
    await host.page.screenshot({ path: `test-results/wisecrack-no-table-${device}-result.png` });

    // The room's own NEXT ROUND button on the host's phone starts round 2 with no Table.
    await host.page.getByRole('button', { name: 'NEXT ROUND' }).click();
    for (const page of phones) await expect(page.getByLabel('Your response to prompt').first()).toBeVisible({ timeout: 15_000 });

    await host.context.close();
    for (const g of guests) await g.context.close();
});
}

test('a computer joining a room defaults to Player', async ({ browser }) => {
    const helper = new MultiplayerTestHelper(browser);
    const host = await helper.createHost('Ann', { isTable: true });
    const laptop = await browser.newContext({ viewport: { width: 1280, height: 720 } });
    const page = await laptop.newPage();
    await page.goto(`/game/${host.roomCode}`);
    await expect(page.locator('#joinPlayer')).toBeChecked();
    await laptop.close();
    await host.context.close();
});
