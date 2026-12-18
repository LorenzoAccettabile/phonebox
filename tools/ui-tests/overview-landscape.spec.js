// The page overview on a landscape phone (#1943): long labels and five header buttons must not squeeze the hint into a
// column one word wide or the page tiles into strips. The header wraps, and the tiles keep a readable height (the grid
// scrolls when 16 pages do not fit).
const { test, expect } = require('@playwright/test');

test.use({ viewport: { width: 806, height: 360 } });

async function openOverview(page, language) {
  await page.goto('/panel/style.css');
  await page.evaluate((lang) => {
    localStorage.clear();
    const pages = Array.from({ length: 16 }, (_, i) => ({ id: 'p' + i, title: 'Page ' + (i + 1), enabled: true, widgets: [
      { id: 'n' + i, type: 'note', x: 0, y: 0, w: 6, h: 3, options: { text: 'x', color: '#fbbf24' } },
    ] }));
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: lang }, pages }));
  }, language);
  await page.goto('/panel/');
  await page.waitForFunction(() => typeof window.openOverview === 'function' && document.querySelectorAll('#pager > .page').length === 16);
  await page.evaluate(() => {
    window.openOverview();
    // the buttons the app and the agent switch on; all five at once is the widest header there is
    for (const id of ['ovRules', 'ovAod', 'ovPhoneMedia', 'ovConn', 'ovGfx']) {
      const b = document.getElementById(id);
      b.hidden = false;
      if (!b.textContent.trim()) b.textContent = id === 'ovGfx' ? 'Graphics: Automatic' : 'Wi-Fi';
    }
  });
  await expect(page.locator('#overview')).toBeVisible();
}

const box = (page, sel) => page.locator(sel).first().evaluate((el) => { const r = el.getBoundingClientRect(); return { w: Math.round(r.width), h: Math.round(r.height) }; });

for (const language of ['en', 'es']) {
  test(`landscape, ${language}: the header stays short, the hint keeps a readable width and the tiles keep their height`, async ({ page }) => {
    await openOverview(page, language);
    const head = await box(page, '.ov-head');
    expect(head.h).toBeLessThan(100); // it was 160 px and more with the hint in a column 40 px wide
    expect((await box(page, '.ov-head small')).w).toBeGreaterThan(150);
    expect((await box(page, '.ov-tile')).h).toBeGreaterThanOrEqual(60); // the page's name is not cut
    // no header button runs off the right edge of the screen
    const outside = await page.locator('.ov-head > button:visible').evaluateAll((bs) => bs.filter((b) => b.getBoundingClientRect().right > window.innerWidth).length);
    expect(outside).toBe(0);
  });
}

test('landscape: the page grid scrolls when the tiles do not all fit, and the last page can be reached', async ({ page }) => {
  await openOverview(page, 'es');
  const grid = page.locator('#ovGrid');
  expect(await grid.evaluate((el) => el.scrollHeight > el.clientHeight)).toBe(true);
  await grid.evaluate((el) => { el.scrollTop = el.scrollHeight; });
  const last = page.locator('.ov-tile').last();
  await expect(last).toBeInViewport();
  expect((await box(page, '.ov-tile:last-child')).h).toBeGreaterThanOrEqual(60);
});
