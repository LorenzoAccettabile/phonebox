// Notifications widget gestures (#1901): a sideways drag removes one row and leaves the rest, a tap shows a row's text
// in full, a title-only row does nothing, a vertical drag scrolls the list, and the keyboard does the same.
const { test, expect } = require('@playwright/test');

test.use({ hasTouch: true });

async function openPanel(page, pages, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ pages, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      rules: [],
      shortcuts: [],
      display: { language: 'en', theme: 'default', idleReturnSec: 0, notifySound: false, ...display },
      pages,
    }));
  }, { pages, display });
  await page.goto('/panel/');
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).pushVersion)).not.toBeNull();
  await page.addStyleTag({ content: '#toast { display: none !important; }' });
}

const inboxWidget = (widgets = {}) => ({ id: 'i', type: 'inbox', x: 0, y: 0, w: 12, h: 6, ...widgets });

async function send(page, notes) {
  await page.evaluate(async (notes) => {
    const main = await import('/panel/main.js');
    for (const n of notes) main.handleEvent({ kind: 'notify', data: { source: 'webhook', ...n } });
  }, notes);
}

const titles = (page) => page.locator('.inbox .ib-i b').evaluateAll((bs) => bs.map((b) => b.textContent));
const stored = (page) => page.evaluate(() => JSON.parse(localStorage.getItem('notes') || '[]').map((n) => n.title));
const active = (page) => page.locator('#dots i').evaluateAll((d) => d.findIndex((x) => x.classList.contains('on')));

// a mouse drag across the row, starting three quarters of the way along it
async function mouseDrag(page, row, dx, dy = 0) {
  const b = await row.boundingBox();
  const x = b.x + b.width * 0.75, y = b.y + b.height / 2;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + dx, y + dy, { steps: 8 });
  await page.mouse.up();
}

// a finger over the element, moved in steps and lifted; the browser decides what it does with it
async function touchDrag(page, locator, dx, dy = 0, startX = 0.75, steps = 10) {
  const b = await locator.boundingBox();
  const x = b.x + b.width * startX, y = b.y + b.height / 2;
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y, id: 1 }] });
  for (let i = 1; i <= steps; i++) {
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x + dx * i / steps, y: y + dy * i / steps, id: 1 }] });
    await page.waitForTimeout(16); // one frame apart, as a finger is
  }
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
}

const THREE = ['First', 'Second', 'Third'];
// a text longer than a row shows, so that the row has something to expand to
const LONG = 'A message that runs on for much longer than a single line of a row can show, '.repeat(4);

test('a sideways drag removes only that notification, and the rest survive a reload', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget()] }]);
  await send(page, THREE.map((title) => ({ title, text: 'Body of ' + title })));
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(3);
  expect(await titles(page)).toEqual(['Third', 'Second', 'First']);

  await mouseDrag(page, rows.nth(1), -0.5 * (await rows.nth(1).boundingBox()).width);
  await expect(rows).toHaveCount(2);
  expect(await titles(page)).toEqual(['Third', 'First']);
  await expect.poll(() => stored(page)).toEqual(['Third', 'First']);

  await page.reload();
  await expect(page.locator('.inbox .ib-i')).toHaveCount(2);
  expect(await titles(page)).toEqual(['Third', 'First']);
});

test('a drag that falls short springs back and removes nothing', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget()] }]);
  await send(page, THREE.map((title) => ({ title, text: 'Body of ' + title })));
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(3);
  await mouseDrag(page, rows.nth(0), -60);
  await expect(page.locator('.inbox .ib-wrap').nth(0)).not.toHaveClass(/dragging/);
  await expect(page.locator('.inbox .ib-wrap').nth(0)).toHaveCSS('transform', 'none');
  await expect(rows).toHaveCount(3);
  expect(await stored(page)).toEqual(['Third', 'Second', 'First']);
});

test('a vertical drag scrolls the list and removes nothing, by touch too', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 3 })] }]);
  await send(page, Array.from({ length: 12 }, (_, i) => ({ title: 'Note ' + i, text: 'Body ' + i })));
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(12);
  const list = page.locator('.inbox');
  await touchDrag(page, rows.nth(0), 0, -120, 0.5);
  await expect.poll(() => list.evaluate((l) => l.scrollTop)).toBeGreaterThan(0);
  await expect(rows).toHaveCount(12);
  await expect(rows.nth(0)).toHaveCSS('transform', 'none');
  // a mouse drag up and down is left alone too
  await mouseDrag(page, rows.nth(0), 0, 90);
  await expect(rows).toHaveCount(12);
  await expect(rows.nth(0)).not.toHaveClass(/dragging/);
});

for (const pageSwipe of ['normal', 'long']) {
test(`a swipe on a row does not turn the page, and a swipe on the rest of the card still does (${pageSwipe})`, async ({ page }) => {
  await openPanel(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [
      { id: 'n', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Left half' } },
      inboxWidget({ x: 6, w: 6 }),
    ] },
    { id: 'two', title: 'Two', enabled: true, widgets: [{ id: 'm', type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: 'Page two' } }] },
  ], { pageSwipe });
  await send(page, [{ title: 'Kept', text: 'Body' }, { title: 'Swiped', text: 'Body' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(2);
  await expect.poll(() => active(page)).toBe(0);

  await touchDrag(page, rows.nth(0), -200, 0);
  await expect(rows).toHaveCount(1);
  expect(await titles(page)).toEqual(['Kept']);
  await page.waitForTimeout(400);
  expect(await active(page)).toBe(0);

  // the same finger movement on the note, outside the list, turns the page
  await touchDrag(page, page.locator('.w-note').first(), -300, 0, 0.8, 24); // more, smaller steps: the long hold needs a longer pan
  await expect.poll(() => active(page)).toBe(1);
});
}

test('the dismiss button removes only its row, does not expand it, and shows on hover', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Kept', text: 'stays' }, { title: 'Dismissed', text: 'goes' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(2);
  const x = page.locator('.inbox .ib-x');
  await expect(x.first()).toHaveAttribute('aria-label', 'Dismiss');
  // faint until it is hovered or focused (a touch screen keeps it a little more visible)
  expect(Number(await x.first().evaluate((b) => getComputedStyle(b).opacity))).toBeLessThan(1);
  await rows.nth(0).hover();
  await expect(x.first()).toHaveCSS('opacity', '1');
  await x.nth(0).click();
  await expect(rows).toHaveCount(1);
  expect(await titles(page)).toEqual(['Kept']);
  await expect(rows.nth(0)).not.toHaveClass(/open/);
  await expect.poll(() => stored(page)).toEqual(['Kept']);
});

test('a tap shows the full text of a row with text, and a second tap hides it again', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  const long = 'A long message that goes on for quite a while, '.repeat(12);
  await send(page, [{ title: 'Title only', text: '' }, { title: 'With text', text: long }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(2);
  const withText = rows.nth(0), titleOnly = rows.nth(1);

  // collapsed: two lines of the text, the rest cut off
  const body = withText.locator('.ib-t');
  const collapsed = await body.evaluate((t) => ({ h: t.clientHeight, full: t.scrollHeight, fs: parseFloat(getComputedStyle(t).fontSize) }));
  expect(collapsed.full).toBeGreaterThan(collapsed.h);
  expect(collapsed.h).toBeLessThanOrEqual(collapsed.fs * 2 * 1.6 + 2);
  await expect(withText).toHaveAttribute('aria-expanded', 'false');

  await withText.click();
  await expect(withText).toHaveClass(/open/);
  await expect(withText).toHaveAttribute('aria-expanded', 'true');
  expect(await body.evaluate((t) => t.scrollHeight - t.clientHeight)).toBeLessThanOrEqual(1);
  expect(await body.evaluate((t) => t.getBoundingClientRect().height)).toBeGreaterThan(collapsed.h);

  await withText.click();
  await expect(withText).not.toHaveClass(/open/);
  await expect(withText).toHaveAttribute('aria-expanded', 'false');

  // a row with only a title keeps its look and does not expand
  const before = await titleOnly.boundingBox();
  await titleOnly.click();
  await expect(titleOnly).not.toHaveClass(/open/);
  expect(await titleOnly.getAttribute('aria-expanded')).toBeNull();
  expect(await titleOnly.boundingBox()).toEqual(before);
  await expect(titleOnly.locator('.ib-t')).toHaveCount(0);
});

test('the keyboard expands a row with Enter or Space, and removes one with Delete', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  // the newest is listed first: First, Second, Third
  await send(page, [{ title: 'Third', text: LONG }, { title: 'Second', text: LONG }, { title: 'First', text: LONG }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(3);
  await rows.nth(0).focus();
  await page.keyboard.press('Enter');
  await expect(rows.nth(0)).toHaveClass(/open/);
  await page.keyboard.press(' ');
  await expect(rows.nth(0)).not.toHaveClass(/open/);

  await page.keyboard.press('Delete');
  await expect(rows).toHaveCount(2);
  expect(await titles(page)).toEqual(['Second', 'Third']);
  // the focus moves on to the row that took the removed one's place
  await expect(rows.nth(0)).toBeFocused();
  await page.keyboard.press('Backspace');
  await expect(rows).toHaveCount(1);
  expect(await titles(page)).toEqual(['Third']);
  await expect.poll(() => stored(page)).toEqual(['Third']);
});

test('with reduced motion a swiped row is removed at once, with no slide', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget()] }]);
  await send(page, [{ title: 'Kept', text: 'b' }, { title: 'Swiped', text: 'a' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(2);
  await expect(page.locator('.inbox .ib-wrap').nth(0)).toHaveCSS('transition-duration', '0s');
  // the same synchronous task: the row is gone before the browser could draw a slide
  const left = await page.evaluate(() => {
    const row = document.querySelector('.inbox .ib-i');
    const r = row.getBoundingClientRect();
    const x0 = r.left + r.width * 0.75, y = r.top + r.height / 2;
    const at = (type, x) => row.dispatchEvent(new PointerEvent(type, { bubbles: true, cancelable: true, pointerId: 7, pointerType: 'mouse', button: 0, buttons: 1, clientX: x, clientY: y }));
    at('pointerdown', x0);
    for (let i = 1; i <= 6; i++) at('pointermove', x0 - r.width * 0.5 * i / 6);
    at('pointerup', x0 - r.width * 0.5);
    return document.querySelectorAll('.inbox .ib-i').length;
  });
  expect(left).toBe(1);
  await expect(rows).toHaveCount(1);
  expect(await titles(page)).toEqual(['Kept']);
});

test('removing the last notification hides a widget that hides when empty', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [
    { id: 'n', type: 'note', x: 0, y: 0, w: 8, h: 6, options: { text: 'left' } },
    inboxWidget({ x: 8, w: 4, options: { autoHide: true, giveTo: 'left' } }),
  ] }]);
  await expect(page.locator('.w-inbox')).toBeHidden();
  await send(page, [{ title: 'Only', text: 'one' }]);
  await expect(page.locator('.w-inbox')).toBeVisible();
  await mouseDrag(page, page.locator('.inbox .ib-i').first(), -200);
  await expect(page.locator('.w-inbox')).toBeHidden();
  expect(await stored(page)).toEqual([]);
});

test('the dismiss button is reached with Tab and removes its row with Enter', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Second', text: 'b' }, { title: 'First', text: 'a' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(2);
  await rows.nth(0).focus();
  await page.keyboard.press('Tab');
  await expect(page.locator('.inbox .ib-x').nth(0)).toBeFocused();
  await expect(page.locator('.inbox .ib-x').nth(0)).toHaveCSS('opacity', '1');
  await page.keyboard.press('Enter');
  await expect(rows).toHaveCount(1);
  expect(await titles(page)).toEqual(['Second']);
});

// the title of the row (or the row of the dismiss button) that has keyboard focus, or null
const focusedTitle = (page) => page.evaluate(() => {
  const el = document.activeElement;
  return el?.closest?.('.ib-wrap')?.querySelector('.ib-h b')?.textContent ?? null;
});
const focusedIsDismiss = (page) => page.evaluate(() => !!document.activeElement?.classList?.contains('ib-x'));

test('a row expands only when its text is cut off: a long text with no title, a title-only row that is not, a short text that fits', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  const long = 'A message without a title that runs on for much longer than one line can show, '.repeat(4);
  // the newest is listed first: Short text, Long text, Plain title
  await send(page, [{ title: 'Plain title', text: '' }, { title: '', text: long }, { title: '', text: 'Short' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(3);
  const shortText = rows.nth(0), longText = rows.nth(1), titleOnly = rows.nth(2);
  // a short message fits its line: nothing to show in full, so no expansion
  expect(await shortText.getAttribute('aria-expanded')).toBeNull();
  await shortText.click();
  await expect(shortText).not.toHaveClass(/open/);
  // the long one is cut off with an ellipsis: a tap shows all of it
  await expect(longText).toHaveAttribute('aria-expanded', 'false');
  await expect(longText.locator('.ib-h b')).toHaveCSS('white-space', 'nowrap');
  await longText.click();
  await expect(longText).toHaveClass(/open/);
  await expect(longText).toHaveAttribute('aria-expanded', 'true');
  await expect(longText.locator('.ib-h b')).toHaveCSS('white-space', 'normal');
  await longText.click();
  await expect(longText).not.toHaveClass(/open/);
  // a title-only row with nothing hidden keeps its look and does not expand
  const before = await titleOnly.boundingBox();
  await titleOnly.click();
  await expect(titleOnly).not.toHaveClass(/open/);
  expect(await titleOnly.getAttribute('aria-expanded')).toBeNull();
  expect(await titleOnly.boundingBox()).toEqual(before);
});

test('after a press is let go outside its row, the next tap on that row still works', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Second', text: LONG }, { title: 'First', text: LONG }]);
  const row = page.locator('.inbox .ib-i').nth(0);
  const b = await row.boundingBox();
  const x = b.x + b.width / 2, y = b.y + b.height / 2;
  // a vertical move (a scroll) that leaves the row, then a release outside it: no pointerup reaches the row
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x, y + 80, { steps: 4 });
  await page.mouse.up();
  await row.click();
  await expect(row).toHaveClass(/open/);
});

test('keyboard focus stays on its notification when a new one arrives', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Third', text: 'c' }, { title: 'Second', text: 'b' }, { title: 'First', text: 'a' }]);
  const rows = page.locator('.inbox .ib-i');
  await expect(rows).toHaveCount(3);
  await rows.nth(1).focus();
  await send(page, [{ title: 'Newest', text: 'n' }]);
  await expect(rows).toHaveCount(4);
  expect(await focusedTitle(page)).toBe('Second');
});

test('keyboard focus on a dismiss button stays on its notification when a new one arrives', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Second', text: 'b' }, { title: 'First', text: 'a' }]);
  await page.locator('.inbox .ib-i').nth(1).focus();
  await page.keyboard.press('Tab');
  await expect(page.locator('.inbox .ib-x').nth(1)).toBeFocused();
  await send(page, [{ title: 'Newest', text: 'n' }]);
  await expect(page.locator('.inbox .ib-i')).toHaveCount(3);
  expect(await focusedTitle(page)).toBe('Second');
  expect(await focusedIsDismiss(page)).toBe(true);
});

test('when the focused notification is removed, focus moves to the one that took its place', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Third', text: 'c' }, { title: 'Second', text: 'b' }, { title: 'First', text: 'a' }]);
  const rows = page.locator('.inbox .ib-i');
  await rows.nth(1).focus();
  await page.keyboard.press('Delete');
  await expect(rows).toHaveCount(2);
  await expect.poll(() => focusedTitle(page)).toBe('Third');
  // a notification that arrives while the row is still sliding out does not take the focus from the row's neighbour
  await rows.nth(0).focus();
  await page.keyboard.press('Delete');
  await send(page, [{ title: 'Newest', text: 'n' }]);
  await expect(rows).toHaveCount(3);
  await expect.poll(() => focusedTitle(page)).toBe('Third');
});

test('the dismiss button has a visible focus outline, and its hover reveal is a rule of its own', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Only', text: 'one' }]);
  await page.locator('.inbox .ib-i').first().focus();
  await page.keyboard.press('Tab');
  const x = page.locator('.inbox .ib-x').first();
  await expect(x).toBeFocused();
  const outline = await x.evaluate((b) => ({ style: getComputedStyle(b).outlineStyle, color: getComputedStyle(b).outlineColor }));
  expect(outline.style).toBe('solid');
  expect(outline.color).not.toMatch(/^(transparent|rgba\(0, 0, 0, 0\))$/);
  // a selector list with :focus-visible is dropped whole by Chromium before 86, so the hover reveal must not share one
  const selectors = await page.evaluate(() => {
    const out = [];
    for (const sheet of document.styleSheets) {
      let rules;
      try { rules = sheet.cssRules; } catch (_) { continue; }
      for (const r of rules) if (r.selectorText) out.push(r.selectorText);
    }
    return out;
  });
  const hover = selectors.filter((s) => /\.ib-wrap:hover \.ib-x/.test(s));
  expect(hover.length).toBeGreaterThan(0);
  for (const s of hover) expect(s).not.toMatch(/focus-visible/);
  expect(selectors.some((s) => /\.ib-wrap:focus-within \.ib-x/.test(s) && !/focus-visible/.test(s))).toBe(true);
});

test('a title-only notification does not expand, even when its long title is cut off', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Long title '.repeat(30), text: '' }]);
  const row = page.locator('.inbox .ib-i').first();
  await expect(row).toHaveCount(1);
  // the heading is ellipsized, but there is no text behind it: nothing to expand to
  expect(await row.getAttribute('aria-expanded')).toBeNull();
  await row.click();
  await expect(row).not.toHaveClass(/open/);
  await row.focus();
  await page.keyboard.press('Enter');
  await expect(row).not.toHaveClass(/open/);
  await page.keyboard.press(' ');
  await expect(row).not.toHaveClass(/open/);
});

test('a notification arriving while the mouse is held on an open row leaves its state as it was', async ({ page }) => {
  await openPanel(page, [{ id: 'one', title: 'One', enabled: true, widgets: [inboxWidget({ h: 6 })] }]);
  await send(page, [{ title: 'Expanded', text: LONG }]);
  const rowNamed = (title) => page.locator('.inbox .ib-i').filter({ hasText: title }).first();
  let row = rowNamed('Expanded');
  await row.click();
  await expect(row).toHaveClass(/open/);
  // press on the open row, then a notification redraws the list under the held button
  const b = await row.boundingBox();
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
  await page.mouse.down();
  await send(page, [{ title: 'Arrived', text: 'new' }]);
  await expect(page.locator('.inbox .ib-i')).toHaveCount(2);
  await page.mouse.up();
  // the replacement row shows the stored state, and the release changed nothing
  row = rowNamed('Expanded');
  await expect(row).toHaveClass(/open/);
  await expect(row).toHaveAttribute('aria-expanded', 'true');
  // the next tap on the visible row toggles it exactly once
  await row.click();
  await expect(row).not.toHaveClass(/open/);
  await page.waitForTimeout(300);
  await expect(row).not.toHaveClass(/open/);
  await row.click();
  await expect(row).toHaveClass(/open/);
});
