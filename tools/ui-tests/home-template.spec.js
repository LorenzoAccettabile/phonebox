// The Home template (templates.json): Clock, Now playing, Synced lyrics and Notifications, the last two hidden while
// they have nothing to show, so Now playing takes their cells, and a notification brings the bottom strip back.
const { test, expect } = require('@playwright/test');

async function openHome(page) {
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.clear()); // no saved layout: the demo builds its pages from templates.json
  await page.goto('/panel/');
  // the settings (and the template they are built from) load apart from the push; wait for them, and for the page to draw
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).cfgVersion)).not.toBeNull();
  await expect(page.locator('#pager > .page[data-id="home"] .w-clock')).toBeVisible();
  // no poll and no late answer may put the demo's own data back while the spec sets its own
  await page.evaluate(async () => { window.onAppPause(true); await (await import('/panel/main.js')).loadWork(); });
}

const HOME = '#pager > .page[data-id="home"]';
const homeWidgets = (page) => page.evaluate(async () => (await import('/panel/main.js')).cfg.pages.find((p) => p.id === 'home').widgets);
const area = (page, cls) => page.locator(`${HOME} ${cls}`).first().evaluate((el) => el.style.gridArea.replace(/\s/g, ''));

test('a Home page made from the template has the clock, the player, the lyrics, the memory and disks, the notifications and four tiles', async ({ page }) => {
  await openHome(page);
  const ws = await homeWidgets(page);
  expect(ws.map((w) => w.type)).toEqual(['clock', 'media', 'lyrics', 'meters', 'inbox', 'stat', 'stat', 'stat', 'stat']);
  expect(ws.filter((w) => w.type === 'lyrics' || w.type === 'inbox').map((w) => [w.options.autoHide, w.options.giveTo])).toEqual([[true, 'left'], [true, 'left']]);
  // the new widgets only hide: the lyrics lookup, which sends the track to LRCLIB, stays off
  const lookup = ws.find((w) => w.type === 'lyrics').options.lookup;
  expect(lookup === undefined || lookup === false).toBe(true);
});

test('with no lyrics and no notification the player and the memory card fill the right two thirds, a notification takes its corner back', async ({ page }) => {
  await openHome(page);
  await expect(page.locator(`${HOME} .w-lyrics`)).toBeHidden(); // nothing with words is playing in the demo
  await expect(page.locator(`${HOME} .w-inbox`)).toBeHidden();
  // the player (x 4, 4 wide) takes the lyrics' columns, the memory and disks card (x 4, 4 wide) the empty notifications'
  expect(await area(page, '.w-media')).toBe('1/5/span4/span8');
  expect(await area(page, '.w-meters')).toBe('5/5/span2/span8');
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.handleEvent({ kind: 'notify', data: { title: 'Hello', text: 'x', source: 'computer' } });
  });
  await expect(page.locator(`${HOME} .w-inbox`)).toBeVisible();
  expect(await area(page, '.w-meters')).toBe('5/5/span2/span4');
  expect(await area(page, '.w-inbox')).toBe('5/9/span2/span4');
});
