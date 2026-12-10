// Forecast (daily): the title says "7-day forecast" only when seven days fit. A narrow widget shows as many days as its
// width allows (about 50 px each), and a model with a shorter forecast stops early: the title then says "Forecast".
const { test, expect } = require('@playwright/test');

const DAYS = ['2026-01-01', '2026-01-02', '2026-01-03', '2026-01-04', '2026-01-05', '2026-01-06', '2026-01-07'];
const FORECAST = (max) => ({
  current: { temperature_2m: 12.4, apparent_temperature: 10.2, weather_code: 0, is_day: 1, time: '2026-01-01T12:00' },
  hourly: { time: [], temperature_2m: [], weather_code: [], precipitation_probability: [], is_day: [] },
  daily: { time: DAYS, weather_code: DAYS.map(() => 3), temperature_2m_max: max, temperature_2m_min: DAYS.map(() => 2) },
});

async function open(page, w, max = DAYS.map(() => 14), display = {}) {
  await page.route('https://api.open-meteo.com/**', (route) => route.fulfill({ json: FORECAST(max) }));
  await page.goto('/panel/style.css');
  await page.evaluate(([w, display]) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0, ...display },
      weather: { city: 'Testville', lat: 1.5, lon: 2.5, unit: 'celsius', model: '' },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'fc', type: 'forecast', x: 0, y: 0, w, h: 3, options: { mode: 'daily' } }] }],
    }));
  }, [w, display]);
  await page.goto('/panel/');
  const box = page.locator('.fc').first().locator('..');
  await expect(box.locator('.fc-i').first()).toBeVisible();
  return box;
}

test('a wide widget shows seven days under "7-day forecast"', async ({ page }) => {
  const box = await open(page, 12);
  await expect(box.locator('.fc-i')).toHaveCount(7);
  await expect(box.locator('.w-title')).toContainText('7-day forecast');
});

test('a narrow widget with fewer days says "Forecast", not "7-day"', async ({ page }) => {
  const box = await open(page, 4);
  const n = await box.locator('.fc-i').count();
  expect(n).toBeLessThan(7);
  await expect(box.locator('.w-title')).not.toContainText('7-day');
  await expect(box.locator('.w-title')).toContainText('Forecast');
});

test('a model with a shorter forecast says "Forecast" too', async ({ page }) => {
  const box = await open(page, 12, [14, 13, 12, 11, null, null, null]);
  await expect(box.locator('.fc-i')).toHaveCount(4);
  await expect(box.locator('.w-title')).not.toContainText('7-day');
  await expect(box.locator('.w-title')).toContainText('Forecast');
});

// "Forecast" is a panel title here, so each language needs it in its panel dictionary, not only among the widget names
for (const [language, text] of [['pt-BR', 'Previsão'], ['de', 'Vorhersage'], ['tr', 'Tahmin']]) {
  test(`with fewer days the title is translated (${language})`, async ({ page }) => {
    const box = await open(page, 4, undefined, { language });
    await expect(box.locator('.w-title')).toContainText(text);
  });
}
