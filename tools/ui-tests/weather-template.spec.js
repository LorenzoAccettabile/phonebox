// The Weather page template (#1899): one more entry in the "New page" list. Its five widgets sit where the issue puts
// them: current conditions, sun times and air quality down the left, the daily and the hourly forecast on the right.
const { test, expect } = require('@playwright/test');

test('the Weather template makes a page with five widgets in their places', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.getByRole('button', { name: /New page$/ }).click();
  await page.getByRole('button', { name: /^Weather Current weather/ }).click();
  await page.locator('#save').click();
  await expect(page.locator('#toast')).toHaveText(/^Saved/);

  const added = await page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).pages.at(-1));
  expect(added.title).toBe('Weather');
  expect(added.icon).toBe('⛅');
  const places = added.widgets.map((w) => [w.type, w.x, w.y, w.w, w.h, w.options?.humidity ?? null, w.options?.mode ?? null]);
  expect(places).toEqual([
    ['weather', 0, 0, 4, 2, true, null],
    ['sun', 0, 2, 4, 2, null, null],
    ['air', 0, 4, 4, 2, null, null],
    ['forecast', 4, 0, 8, 3, null, 'daily'],
    ['forecast', 4, 3, 8, 3, null, 'hourly'],
  ]);

  await page.goto('/panel/');
  const panel = page.locator(`#pager > [data-id="${added.id}"]`);
  await expect(panel).toBeAttached();
  await page.evaluate(async (id) => (await import('/panel/main.js')).gotoPageRef(id), added.id);

  const weather = panel.locator('.w-weather');
  const sun = panel.locator('.w-sun');
  const air = panel.locator('.w-air');
  const forecasts = panel.locator('.w-forecast');
  await expect(weather).toHaveCount(1);
  await expect(sun).toHaveCount(1);
  await expect(air).toHaveCount(1);
  await expect(forecasts).toHaveCount(2);

  // left column: the three stack from the top; the right column starts to the right of them
  const w = await weather.boundingBox();
  const s = await sun.boundingBox();
  const a = await air.boundingBox();
  expect(w.y).toBeLessThan(s.y);
  expect(s.y).toBeLessThan(a.y);
  expect(Math.abs(w.x - s.x)).toBeLessThan(2);
  expect(Math.abs(s.x - a.x)).toBeLessThan(2);
  const daily = await forecasts.nth(0).boundingBox();
  const hourly = await forecasts.nth(1).boundingBox();
  expect(daily.x).toBeGreaterThan(w.x + w.width - 2);
  expect(Math.abs(daily.x - hourly.x)).toBeLessThan(2);
  expect(daily.y).toBeLessThan(hourly.y);
});
