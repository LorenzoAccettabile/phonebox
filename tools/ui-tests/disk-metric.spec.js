const { test, expect } = require('@playwright/test');

// The disk metric (#1884) on the Metric tile, Gauge and Chart: used percentage and "used / total GB" from pc.disks,
// on the drive the Drive option picks (empty = the system drive). The demo reports C: 612/1000, D: 1450/2000 and
// E: 310/4000 GB.
async function show(page, widgets, display) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ widgets, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], ...(display ? { display } : {}),
      pages: [{ id: 'disks', title: 'Disks', widgets }] }));
  }, { widgets, display });
  await page.goto('/panel/');
}

/** A state from the agent with these disks; its ts stays ahead of the demo's own states. */
const report = (page, disks) => page.evaluate(async (disks) => {
  const m = await import('/panel/main.js');
  m.applyState({ ...m.D.state, ts: Date.now() + 8000, pc: { ...m.D.state.pc, disks, seq: (m.D.state.pc.seq || 0) + 1000 } });
}, disks);

test('the disk tile shows the system drive used percentage and used / total GB', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · C:');
  await expect(tile.locator('.t-val')).toHaveText('61%');
  await expect(tile.locator('.t-sub')).toHaveText('612 / 1000 GB');
});

test('the Drive option picks the disk, and a drive that is gone shows no data instead of another one', async ({ page }) => {
  await show(page, [
    { id: 'd', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: 'D:' } },
    { id: 'g', type: 'gauge', x: 3, y: 0, w: 2, h: 3, options: { metric: 'disk', drive: 'E:' } },
    { id: 'c', type: 'chart', x: 5, y: 0, w: 6, h: 3, options: { metrics: ['disk'], drive: 'D:' } },
  ]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · D:');
  await expect(tile.locator('.t-val')).toHaveText('73%');
  await expect(tile.locator('.t-sub')).toHaveText('1450 / 2000 GB');
  const gauge = page.locator('.w-gauge');
  await expect(gauge.locator('.g-label')).toHaveText('DISK · E:');
  await expect(gauge.locator('.g-val')).toHaveText('8%');
  await expect(gauge.locator('.g-sub')).toHaveText('310 / 4000 GB');
  const chart = page.locator('.w-chart');
  await expect(chart.locator('.s-label')).toHaveText('Disk');
  await expect(chart.locator('.s-name')).toHaveText('D:');
  await expect(chart.locator('.s-main b')).toHaveText('73');

  await report(page, [{ name: 'C:', usedGb: 500, totalGb: 1000 }]);
  await expect(tile.locator('.t-val b')).toHaveText('—');
  await expect(tile.locator('.t-sub')).toHaveText('No disk data');
  await expect(tile.locator('.t-label')).toHaveText('DISK');
});

test('the system drive is the one the agent marks, even when it is not C:', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  await report(page, [{ name: 'C:', usedGb: 900, totalGb: 1000 }, { name: 'D:', usedGb: 250, totalGb: 500, isSystem: true }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · D:');
  await expect(tile.locator('.t-val')).toHaveText('50%');
  await expect(tile.locator('.t-sub')).toHaveText('250 / 500 GB');
});

test('without the mark (an older agent), the system drive is /, and the label stays plain', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  await report(page, [{ name: 'home', usedGb: 90, totalGb: 100 }, { name: '/', usedGb: 120, totalGb: 480 }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-val')).toHaveText('25%');
  await expect(tile.locator('.t-sub')).toHaveText('120 / 480 GB');
  await expect(tile.locator('.t-label')).toHaveText('DISK');
});

test('the disk tile is translated', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: 'Z:' } }], { language: 'pt-BR' });
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-sub')).toHaveText('Sem dados do disco');
});

test('the widget editor offers the Drive picker with the system drive and the listed disks', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'disk-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'ram' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  const field = (label) => inspector.locator('.field', { has: page.getByText(label, { exact: true }) }).locator('select');
  await expect(field('Drive')).toHaveCount(0);
  await field('Metric').selectOption('disk');
  const drive = field('Drive');
  await expect(drive.locator('option')).toHaveText(['System drive (C:)', 'C:', 'D:', 'E:']);
  await expect(drive).toHaveValue('');
  await drive.selectOption('D:');
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options)).toMatchObject({ metric: 'disk', drive: 'D:' });
});

test('every language has the disk metric strings', async ({ page }) => {
  await page.goto('/panel/');
  const missing = await page.evaluate(() => {
    const I = window.PhoneBoxI18n;
    return I.LANGUAGES.flatMap(({ code }) => [
      ...['Disk used', 'Disk', 'Drive'].filter((k) => !I.CATALOG[code]?.[k]).map((k) => `${code} catalog: ${k}`),
      // English panel text is its own key
      ...(code === 'en' ? [] : ['Disk', 'No disk data']).filter((k) => !I.PANEL[code]?.[k]).map((k) => `${code} panel: ${k}`),
    ]);
  });
  expect(missing).toEqual([]);
});
