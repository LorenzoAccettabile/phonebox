// Swipe to turn the page (#1875): how far a finger slides sideways before the page starts to turn. "short" and
// "long" hold the native pan back (cancel the touchmove) until the finger has slid that far, so a tap whose finger
// slips stays a tap; up-and-down moves and sliders are left alone. "normal", the default, is the browser's pan as
// before. "off" keeps the pager to up-and-down pans and stops the wrap.
// A real touch pan can't be driven reliably in a desktop browser (see list-swipe.spec.js), so this checks what decides
// it: whether the panel cancels the move, the click a slipped tap gets, the pager's touch-action and the wrap.
const { test, expect } = require('@playwright/test');

const SHORTCUTS = [{ id: 'k', label: 'Key', icon: '🔘', color: '#6b7280', cmd: 'builtin:keys' }];

async function open(page, pageSwipe) {
  await page.setViewportSize({ width: 800, height: 400 });
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: SHORTCUTS, display: { idleReturnSec: 0, ...(pageSwipe ? { pageSwipe } : {}) },
    pages: [
      { id: 'home', title: 'Home', widgets: [{ id: 'n', type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: 'Home' } }] },
      { id: 'keys', title: 'Keys', widgets: [
        { id: 'b', type: 'button', x: 0, y: 0, w: 6, h: 6, options: { id: 'k' } },
        { id: 'v', type: 'volume', x: 6, y: 0, w: 6, h: 6 },
      ] },
    ],
  }));
  await page.goto('/panel/');
  await expect(page.locator('body')).not.toHaveClass(/night/);
  await page.evaluate(() => window.onAndroidKey('next')); // Home → Keys, the last page
  await expect.poll(() => active(page)).toBe(1);
}
const active = (page) => page.locator('#dots i').evaluateAll((d) => d.findIndex((x) => x.classList.contains('on')));

/**
 * Touches down on the element's centre, moves by each [dx, dy] in turn and lifts; says which moves the panel
 * cancelled, and counts the clicks the key gets in the next half second.
 */
const slide = (page, selector, moves) => page.locator(selector).first().evaluate(async (node, moves) => {
  const r = node.getBoundingClientRect();
  const x0 = r.left + r.width / 2, y0 = r.top + r.height / 2;
  let clicks = 0;
  const count = () => { clicks++; };
  node.addEventListener('click', count);
  const mk = (type, x, y) => {
    const e = new Event(type, { bubbles: true, cancelable: true });
    const t = { clientX: x, clientY: y };
    e.touches = type === 'touchend' ? [] : [t];
    e.changedTouches = [t];
    return e;
  };
  node.dispatchEvent(mk('touchstart', x0, y0));
  const cancelled = moves.map(([dx, dy]) => { const e = mk('touchmove', x0 + dx, y0 + dy); node.dispatchEvent(e); return e.defaultPrevented; });
  const [lx, ly] = moves[moves.length - 1];
  node.dispatchEvent(mk('touchend', x0 + lx, y0 + ly));
  await new Promise((done) => setTimeout(done, 500));
  node.removeEventListener('click', count);
  return { cancelled, clicks };
}, moves);

const KEY = '[data-id="keys"] .w-button .key';

test('normal (the default) leaves every move to the browser, as before', async ({ page }) => {
  await open(page);
  expect((await slide(page, KEY, [[-6, 0], [-20, 0], [-40, 0]])).cancelled).toEqual([false, false, false]);
  await expect(page.locator('body')).not.toHaveClass(/no-page-swipe/);
});

test("short holds back about 3 mm, then the slide is the browser's", async ({ page }) => {
  await open(page, 'short');
  // short: 800 / 24 = 33 px
  expect((await slide(page, KEY, [[-6, 1], [-30, 2], [-36, 2]])).cancelled).toEqual([true, true, false]);
});

test('long holds back a sideways slip, then lets a long slide turn the page', async ({ page }) => {
  await open(page, 'long');
  // a sixth of the 800 px page is 133 px: the slip is held back, the move past it and after are the browser's
  expect((await slide(page, KEY, [[-6, 2], [-40, 4], [-120, 6], [-140, 6], [-200, 6]])).cancelled).toEqual([true, true, true, false, false]);
});

test('a tap whose finger slides a little on a key stays one tap', async ({ page }) => {
  await open(page, 'long');
  const { cancelled, clicks } = await slide(page, KEY, [[-8, 1], [-24, 2]]);
  expect(cancelled).toEqual([true, true]);
  expect(clicks).toBe(1);
  expect(await active(page)).toBe(1);
});

test("the browser's own click arriving after the panel's for a slipped tap is dropped", async ({ page }) => {
  await open(page, 'long');
  const key = page.locator(KEY).first();
  await key.evaluate((node) => {
    window.__keyClicks = 0;
    node.addEventListener('click', () => { window.__keyClicks++; });
    const r = node.getBoundingClientRect();
    const x = r.left + r.width / 2, y = r.top + r.height / 2;
    const mk = (type, dx) => { const e = new Event(type, { bubbles: true, cancelable: true }); const t = { clientX: x + dx, clientY: y }; e.touches = type === 'touchend' ? [] : [t]; e.changedTouches = [t]; return e; };
    node.dispatchEvent(mk('touchstart', 0)); node.dispatchEvent(mk('touchmove', -10)); node.dispatchEvent(mk('touchend', -10));
  });
  await expect.poll(() => page.evaluate(() => window.__keyClicks)).toBe(1); // the panel's click
  const box = await key.boundingBox();
  // a late trusted click on the same key, with no new touch in between: the browser's own click for the same tap
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  await page.waitForTimeout(100);
  expect(await page.evaluate(() => window.__keyClicks)).toBe(1);
});

test('long: a slip whose finger lifts far from where it came down gets no click', async ({ page }) => {
  await open(page, 'long');
  // the last move is still within the 133 px hold, but the finger lifts 160 px away: no tap, so no key
  const clicks = await page.locator(KEY).first().evaluate(async (node) => {
    let n = 0;
    node.addEventListener('click', () => { n++; });
    const r = node.getBoundingClientRect();
    const x = r.left + r.width / 2, y = r.top + r.height / 2;
    const mk = (type, dx) => { const e = new Event(type, { bubbles: true, cancelable: true }); const t = { clientX: x + dx, clientY: y }; e.touches = type === 'touchend' ? [] : [t]; e.changedTouches = [t]; return e; };
    node.dispatchEvent(mk('touchstart', 0)); node.dispatchEvent(mk('touchmove', -10)); node.dispatchEvent(mk('touchend', -160));
    await new Promise((done) => setTimeout(done, 300));
    return n;
  });
  expect(clicks).toBe(0);
});

/** Slips a tap on the key so the panel clicks it, and waits for that click. */
async function slippedTap(page) {
  await page.locator(KEY).first().evaluate((node) => {
    window.__keyClicks = 0;
    node.addEventListener('click', () => { window.__keyClicks++; });
    const r = node.getBoundingClientRect();
    const x = r.left + r.width / 2, y = r.top + r.height / 2;
    const mk = (type, dx) => { const e = new Event(type, { bubbles: true, cancelable: true }); const t = { clientX: x + dx, clientY: y }; e.touches = type === 'touchend' ? [] : [t]; e.changedTouches = [t]; return e; };
    node.dispatchEvent(mk('touchstart', 0)); node.dispatchEvent(mk('touchmove', -10)); node.dispatchEvent(mk('touchend', -10));
  });
  await expect.poll(() => page.evaluate(() => window.__keyClicks)).toBe(1);
}

test("right after the panel's click for a slipped tap, a click on something else still counts", async ({ page }) => {
  await open(page, 'long');
  await slippedTap(page);
  const dot = page.locator('#dots i').first();
  await dot.evaluate((d) => { window.__dotClicks = 0; d.addEventListener('click', () => { window.__dotClicks++; }); });
  await dot.click();
  expect(await page.evaluate(() => window.__dotClicks)).toBe(1);
});

test("after the panel's click for a slipped tap, a new touch on the same key counts again", async ({ page }) => {
  await open(page, 'long');
  await slippedTap(page);
  await page.evaluate(() => window.dispatchEvent(new Event('touchstart'))); // the next finger comes down
  const box = await page.locator(KEY).first().boundingBox();
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  expect(await page.evaluate(() => window.__keyClicks)).toBe(2);
});

test('a second tap on the same key 40 ms after a slipped tap lifts counts too', async ({ page }) => {
  await open(page, 'long');
  const key = page.locator(KEY).first();
  const box = await key.boundingBox();
  await key.evaluate(async (node) => {
    window.__keyClicks = 0;
    node.addEventListener('click', () => { window.__keyClicks++; });
    const r = node.getBoundingClientRect();
    const x = r.left + r.width / 2, y = r.top + r.height / 2;
    const mk = (type, dx) => { const e = new Event(type, { bubbles: true, cancelable: true }); const t = { clientX: x + dx, clientY: y }; e.touches = type === 'touchend' ? [] : [t]; e.changedTouches = [t]; return e; };
    node.dispatchEvent(mk('touchstart', 0)); node.dispatchEvent(mk('touchmove', -10)); node.dispatchEvent(mk('touchend', -10));
    await new Promise((done) => setTimeout(done, 40));
    node.dispatchEvent(mk('touchstart', 0)); // the second tap comes down before the panel has clicked for the first
  });
  await expect.poll(() => page.evaluate(() => window.__keyClicks)).toBe(1); // the panel's click for the slipped tap
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);   // the second tap's own trusted click
  expect(await page.evaluate(() => window.__keyClicks)).toBe(2);
});

test('long lets an up-and-down move go at once, so lists still scroll', async ({ page }) => {
  await open(page, 'long');
  expect((await slide(page, KEY, [[2, -4], [3, -30], [-60, -40]])).cancelled).toEqual([true, false, false]);
});

test('long never holds back a move on a slider', async ({ page }) => {
  await open(page, 'long');
  expect((await slide(page, '[data-id="keys"] .vb', [[-6, 0], [-40, 0]])).cancelled).toEqual([false, false]);
});

test('long: a quick 80 px swipe at the last page no longer wraps, a 160 px one does', async ({ page }) => {
  await open(page, 'long');
  await slide(page, KEY, [[-80, 0]]);
  expect(await active(page)).toBe(1);
  await slide(page, KEY, [[-160, 0]]);
  await expect.poll(() => active(page)).toBe(0);
});

test('off keeps the pager to up-and-down pans and stops the wrap; the keys still turn the page', async ({ page }) => {
  await open(page, 'off');
  await expect(page.locator('body')).toHaveClass(/no-page-swipe/);
  expect(await page.locator('#pager').evaluate((e) => getComputedStyle(e).touchAction)).toBe('pan-y');
  await slide(page, KEY, [[-200, 0]]);
  expect(await active(page)).toBe(1);
  await page.evaluate(() => window.onAndroidKey('prev'));
  await expect.poll(() => active(page)).toBe(0);
});
