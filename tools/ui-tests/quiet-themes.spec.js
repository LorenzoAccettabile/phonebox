// The quiet themes (Umber, Slate, Paper) and the Font choice (Settings › Display). Contrast is measured from the
// colours the panel computes, not from a list typed here, so a palette edit that drops text below 4.5:1 fails.
const { test, expect } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

const FONT = fs.readFileSync(path.resolve(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'assets', 'www', 'fonts', 'JetBrainsMono.ttf'));
const loaded = (page) => page.evaluate(() => [...document.fonts].some((f) => f.family.replace(/"/g, '') === 'PB Custom' && f.status === 'loaded'));

async function show(page, { display = {}, customFont, widgets = [] } = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display, customFont, widgets }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], customFont,
      display: { idleReturnSec: 0, ...display },
      pages: [{ id: 'quiet', title: 'Quiet', widgets: [
        { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'gauge', type: 'gauge', x: 4, y: 0, w: 4, h: 3, options: { metric: 'gpu' } },
        { id: 'note', type: 'note', x: 8, y: 0, w: 4, h: 3, options: { text: 'Font sample' } },
        ...widgets,
      ] }] }));
  }, { display, customFont, widgets });
  await page.goto('/panel/');
  await expect(page.locator('.w-stat').first()).toBeVisible();
}

// Every colour the panel computes for a theme: the variables as rgba, so the test follows whatever the CSS says.
async function palette(page) {
  return page.evaluate(() => {
    const rgba = (expr) => {
      const probe = document.createElement('span');
      probe.style.color = expr;
      document.body.appendChild(probe);
      const c = getComputedStyle(probe).color;
      probe.remove();
      const [r, g, b, a = 1] = c.match(/[\d.]+/g).map(Number);
      return { r, g, b, a };
    };
    const css = getComputedStyle(document.body);
    const card = document.querySelector('.w-stat');
    return {
      bg: rgba('var(--bg)'), text: rgba('var(--text)'), muted: rgba('var(--muted)'), dim: rgba('var(--dim)'),
      card: rgba('var(--card)'), accent: rgba('var(--accent)'),
      cardPaint: getComputedStyle(card).backgroundColor, bodyBg: css.backgroundColor,
    };
  });
}

// A translucent colour laid over an opaque one, as the panel paints a card over the page.
function over(top, under) {
  return { r: top.r * top.a + under.r * (1 - top.a), g: top.g * top.a + under.g * (1 - top.a), b: top.b * top.a + under.b * (1 - top.a), a: 1 };
}

// WCAG contrast ratio of two opaque colours.
function ratio(a, b) {
  const lum = ({ r, g, b }) => {
    const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
    return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
  };
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

const THEMES = [
  { id: 'umber', dark: true, accent: 'rgb(214, 160, 110)' },
  { id: 'slate', dark: true, accent: 'rgb(122, 162, 196)' },
  { id: 'paper', dark: false, accent: 'rgb(15, 118, 110)' },
];

for (const theme of THEMES) {
  test(`${theme.id}: text stays readable on the page and on a card (4.5:1 body, 3:1 UI)`, async ({ page }) => {
    await show(page, { display: { theme: theme.id } });
    const p = await palette(page);
    const bg = p.bg;
    // the card's own paint is what the widget shows, so the measured surface is the one on screen, laid over the page
    const [r, g, b, a = 1] = p.cardPaint.match(/[\d.]+/g).map(Number);
    const onCard = over({ r, g, b, a }, bg);
    expect(ratio(p.text, bg)).toBeGreaterThanOrEqual(4.5);
    expect(ratio(p.text, onCard)).toBeGreaterThanOrEqual(4.5);
    expect(ratio(p.muted, bg)).toBeGreaterThanOrEqual(4.5);
    expect(ratio(p.muted, onCard)).toBeGreaterThanOrEqual(4.5);
    // the dim labels are normal-size text too: 4.5:1 on the page and on a card
    expect(ratio(p.dim, bg)).toBeGreaterThanOrEqual(4.5);
    expect(ratio(p.dim, onCard)).toBeGreaterThanOrEqual(4.5);
    // the accent colours controls and the page dots: 3:1, as for any UI part
    expect(ratio(p.accent, bg)).toBeGreaterThanOrEqual(3);
    // the card is a flat surface, no glow behind the pages
    expect(await page.evaluate(() => getComputedStyle(document.body, '::before').display)).toBe('none');
  });

  test(`${theme.id}: applies its palette, its own corners and the stock accent becomes its accent`, async ({ page }) => {
    await show(page, { display: { theme: theme.id } });
    if (theme.id === 'paper') {
      // Paper is drawn as the White theme with its own colours
      await expect(page.locator('body')).toHaveAttribute('data-theme', 'white');
      await expect(page.locator('body')).toHaveAttribute('data-palette', 'paper');
      await expect(page.locator('html')).toHaveAttribute('data-theme', 'white');
    } else {
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme.id);
      expect(await page.locator('body').getAttribute('data-palette')).toBeNull();
    }
    expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent'))).toBe(theme.accent);
    expect(await page.locator('.w-stat').first().evaluate((n) => getComputedStyle(n).borderTopLeftRadius)).toBe('10px');
  });

  test(`${theme.id}: a chosen accent colour is kept`, async ({ page }) => {
    await show(page, { display: { theme: theme.id, accent: '#ff8800' } });
    expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent'))).toBe('rgb(255, 136, 0)');
  });
}

test('the default theme and the older themes keep their colours', async ({ page }) => {
  const expected = {
    default: 'rgb(6, 8, 11)', graphite: 'rgb(22, 24, 28)', amoled: 'rgb(0, 0, 0)', white: 'rgb(255, 255, 255)',
  };
  for (const [id, bg] of Object.entries(expected)) {
    await show(page, { display: { theme: id } });
    expect(await page.evaluate(() => getComputedStyle(document.body).backgroundColor), id).toBe(bg);
  }
  // the default keeps its teal accent, and no quiet theme leaks into it
  await show(page, { display: { theme: 'default' } });
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent'))).toBe('rgb(45, 212, 191)');
  expect(await page.locator('body').getAttribute('data-palette')).toBeNull();
});

test('Font: System keeps the panel font, and each choice sets the panel font variable', async ({ page }) => {
  await show(page, { display: { fontStyle: 'system' } });
  await expect(page.locator('html')).toHaveAttribute('data-font-style', 'system');
  expect(await page.locator('body').evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^Roboto/);
  expect(await page.locator('.w-note').first().evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^Roboto/);

  await show(page, { display: { fontStyle: 'serif' } });
  await expect(page.locator('html')).toHaveAttribute('data-font-style', 'serif');
  expect(await page.locator('.w-note').first().evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^"?Noto Serif"?, Georgia/);

  await show(page, { display: { fontStyle: 'mono' } });
  expect(await page.locator('.w-note').first().evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^"?Roboto Mono"?, "Droid Sans Mono"/);

  await show(page, { display: { fontStyle: 'rounded' } });
  expect(await page.locator('.w-note').first().evaluate((n) => getComputedStyle(n).fontFamily)).toContain('Trebuchet MS');
});

test('Font: a widget with a font of its own keeps it over the Font choice', async ({ page }) => {
  await show(page, { display: { fontStyle: 'serif' }, widgets: [
    { id: 'mono-note', type: 'note', x: 0, y: 3, w: 4, h: 3, options: { text: 'Mono' }, appearance: { font: 'mono' } },
  ] });
  expect(await page.locator('.w-note').nth(0).evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/Noto Serif/);
  expect(await page.locator('.w-note').nth(1).evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^"?Roboto Mono"?/);
});

test('Font: an uploaded font still wins where a widget chooses Custom font', async ({ page }) => {
  await page.route('**/agent/api/font*', (route) => route.fulfill({ body: FONT, contentType: 'font/ttf' }));
  await show(page, { display: { fontStyle: 'serif' }, customFont: { rev: '11', variable: true }, widgets: [
    { id: 'custom-note', type: 'note', x: 0, y: 3, w: 4, h: 3, options: { text: 'Uploaded' }, appearance: { font: 'custom' } },
  ] });
  await expect.poll(() => loaded(page)).toBe(true);
  expect(await page.locator('.w-note').nth(1).evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/^"?PB Custom"?/);
  expect(await page.locator('.w-note').nth(0).evaluate((n) => getComputedStyle(n).fontFamily)).toMatch(/Noto Serif/);
});

// A live Font change re-measures the Stocks columns: the name and price widths were fitted in the old font, and a
// price drawn wider in the new one must not run into the percentage column.
test('Font: a live change refits the Stocks name and price columns', async ({ page }) => {
  const fixture = { quotes: [
    { code: 'sh000001', name: 'Shanghai Composite Index Extended Market Name', price: 1234567.89, changePct: 0.8, change: 26.7 },
    { code: 'hk00700', name: 'Tencent', price: 410.8, changePct: -0.29, change: -1.2 },
  ] };
  await page.addInitScript(() => {
    const config = JSON.stringify({
      display: { language: 'en', fontStyle: 'serif' }, night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'markets', title: 'Markets', widgets: [
        { id: 'list', type: 'stocks', x: 0, y: 0, w: 3, h: 3 },
      ] }],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  });
  await page.goto('/panel/');
  await expect(page.locator('.fx-list .fx-i')).toHaveCount(2);
  // the demo installs its own fetch when it starts, so the fixture goes in after it, in front of it
  await page.evaluate((fixture) => {
    const demoFetch = window.fetch;
    window.fetch = (input, ...rest) => (String(input).endsWith('/api/stocks')
      ? Promise.resolve(Response.json(fixture)) : demoFetch(input, ...rest));
  }, fixture);
  // a layout change rebuilds the pages, so the Stocks widget loads its quotes through the fixture
  await page.evaluate(async () => {
    const { config, version } = await (await fetch('/api/config')).json();
    const next = { ...config, display: { ...config.display, showSeconds: !config.display?.showSeconds } };
    const res = await fetch('/api/settings', { method: 'PUT', headers: { 'X-Config-Version': String(version), 'Content-Type': 'application/json' }, body: JSON.stringify(next) });
    if (!res.ok) throw new Error('save failed ' + res.status);
  });
  await expect(page.locator('.fx-list .fx-v').first()).toHaveText('1,234,567.89', { timeout: 20000 });
  const overlaps = () => page.evaluate(() => [...document.querySelectorAll('.fx-list .fx-i')].map((row) => {
    // the text, not its grid cell: a price wider than its track overflows the cell and the box stays put
    const range = document.createRange();
    range.selectNodeContents(row.querySelector('.fx-v'));
    return range.getBoundingClientRect().right - row.children[2].getBoundingClientRect().left; // above 0: runs into the percentage column
  }));
  expect(Math.max(...await overlaps())).toBeLessThanOrEqual(0);
  // change only the font through the agent, as Settings does; the widgets are not rebuilt
  await page.evaluate(async () => {
    const { config, version } = await (await fetch('/api/config')).json();
    const next = { ...config, display: { ...config.display, fontStyle: 'mono' } };
    const res = await fetch('/api/settings', { method: 'PUT', headers: { 'X-Config-Version': String(version), 'Content-Type': 'application/json' }, body: JSON.stringify(next) });
    if (!res.ok) throw new Error('save failed ' + res.status);
  });
  await expect(page.locator('html')).toHaveAttribute('data-font-style', 'mono', { timeout: 20000 });
  await expect.poll(async () => Math.max(...await overlaps())).toBeLessThanOrEqual(0);
});

// The Font choice also reaches the Terminal and Instrument themes, which set their own family: with System they keep it.
// The sample Shortcuts page of the demo has keys with labels that those themes style.
test('Font: Terminal and Instrument keep their own family with System and follow the Font choice otherwise', async ({ page }) => {
  test.setTimeout(120_000);
  const labelFont = async (theme, fontStyle) => {
    // the demo's own sample config, with only the display choices changed
    await page.goto('/panel/');
    await expect(page.locator('.w').first()).toBeVisible();
    await page.evaluate(({ theme, fontStyle }) => {
      const c = JSON.parse(localStorage.getItem('pb-demo-config'));
      c.display = { ...(c.display || {}), theme, fontStyle };
      localStorage.setItem('pb-demo-config', JSON.stringify(c));
    }, { theme, fontStyle });
    await page.reload();
    await expect(page.locator('.w').first()).toBeVisible();
    // the Shortcuts page is the seventh; the arrow keys flip pages as the volume keys do
    for (let k = 0; k < 6; k++) { await page.keyboard.press('ArrowRight'); await page.waitForTimeout(400); }
    const key = page.locator('.key .k-label').first();
    await expect(key).toBeVisible();
    return key.evaluate((n) => getComputedStyle(n).fontFamily);
  };
  expect(await labelFont('terminal', 'system')).toMatch(/PB Term/);
  expect(await labelFont('terminal', 'serif')).toMatch(/Noto Serif|Georgia/);
  expect(await labelFont('instrument', 'system')).toMatch(/Roboto Condensed/);
  expect(await labelFont('instrument', 'mono')).toMatch(/Roboto Mono/);
});

// A widget's own Appearance font wins over the Font choice and the theme's family, also on the inner labels and
// figures that the themes style themselves (Instrument keys, Terminal quota figures). Priority: Appearance font, then
// the Font choice, then the theme's own family.
test('Font: a widget Appearance font beats the Font choice on the inner labels of Instrument and Terminal', async ({ page }) => {
  test.setTimeout(120_000);
  // the demo's own sample config, with the display choices and the page's widgets' Appearance changed before the panel starts
  const innerFont = async (theme, pageTitle, selector) => {
    // the demo's own sample config, with the display choices and the page's widgets' Appearance changed
    await page.goto('/panel/');
    await expect(page.locator('.w').first()).toBeVisible();
    await page.evaluate(({ theme, pageTitle }) => {
      const c = JSON.parse(localStorage.getItem('pb-demo-config'));
      c.display = { ...(c.display || {}), theme, fontStyle: 'serif' };
      for (const p of c.pages) if (p.title === pageTitle) for (const w of p.widgets) w.appearance = { ...(w.appearance || {}), font: 'mono' };
      localStorage.setItem('pb-demo-config', JSON.stringify(c));
    }, { theme, pageTitle });
    await page.reload();
    await expect(page.locator('.w').first()).toBeVisible();
    // the arrow keys flip pages as the volume keys do, from the Home page (the first)
    const index = await page.evaluate((pageTitle) => JSON.parse(localStorage.getItem('pb-demo-config')).pages.findIndex((p) => p.title === pageTitle), pageTitle);
    for (let k = 0; k < index; k++) { await page.keyboard.press('ArrowRight'); await page.waitForTimeout(400); }
    // the widget the Appearance font was set on (a page can hold other widgets of the same kind)
    const el = page.locator(selector).first();
    await expect(el).toBeVisible();
    return el.evaluate((n) => getComputedStyle(n).fontFamily);
  };
  // Instrument: the key label is a span inside the key button, styled by the theme itself
  expect(await innerFont('instrument', 'Shortcuts', '.w.has-widget-font .key .k-label')).toMatch(/^"?Roboto Mono"?/);
  // Terminal: an AI quota figure, styled by the theme itself
  expect(await innerFont('terminal', 'AI quotas', '.w.has-widget-font .q-pct')).toMatch(/^"?Roboto Mono"?/);
});

// The Terminal clock with seconds and AM/PM in a narrow widget: a Font choice or a widget's own font can have wider digits, and
// the whole time must still sit inside the widget (the clock row does not wrap, and the widget hides what overflows).
// "wider" adds letter spacing to the clock as a stand-in for a face with wider digits, to show the fit is not a measure of this machine's fonts.
for (const [name, fontStyle, widgetFont, wider] of [
  ['Terminal with the Mono Font choice', 'mono', null, false],
  ['Terminal with a widget Mono font', 'system', 'mono', false],
  ['Terminal with the Mono Font choice and wider digits', 'mono', null, true],
]) {
  test(`Font: the clock keeps its seconds and AM/PM inside a narrow widget (${name})`, async ({ page }) => {
    await page.addInitScript(({ fontStyle, widgetFont }) => {
      const cfg = {
        display: { language: 'en', theme: 'terminal', fontStyle, hour12: true, showSeconds: true }, night: { enabled: false }, rules: [], shortcuts: [],
        pages: [{ id: 'clock', title: 'Clock', widgets: [
          { id: 'clk', type: 'clock', x: 0, y: 0, w: 2, h: 3, options: {}, appearance: widgetFont ? { font: widgetFont } : undefined },
        ] }],
      };
      localStorage.setItem('cfg', JSON.stringify(cfg));
      localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
    }, { fontStyle, widgetFont });
    await page.goto('/panel/');
    const clock = page.locator('.clock');
    await expect(clock).toBeVisible();
    if (wider) await page.addStyleTag({ content: '.clock { letter-spacing: .1em !important; }' });
    const fit = await clock.evaluate((c) => {
      const box = c.closest('.w').getBoundingClientRect();
      const parts = [...c.children].filter((k) => k.textContent.trim() !== '');
      return {
        scroll: c.scrollWidth, client: c.clientWidth,
        // every part of the time, the seconds and the AM/PM included, sits inside the widget
        outside: parts.filter((k) => k.getBoundingClientRect().right > box.right + 0.5).map((k) => k.className),
        ampm: c.querySelector('.ap').textContent.trim(), seconds: c.querySelector('.sec').textContent.trim(),
      };
    });
    expect(fit.ampm).toMatch(/^(am|pm)$/);
    expect(fit.seconds).toMatch(/^\d\d$/);
    expect(fit.scroll).toBeLessThanOrEqual(fit.client);
    expect(fit.outside).toEqual([]);
  });
}
