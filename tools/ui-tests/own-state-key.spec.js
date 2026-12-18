// Keys that read their on / off state from the computer (mute, screens, phone mic): choosing one drops the state key
// and off action the editor stops showing, which the agent would otherwise still use.
const { test, expect } = require('@playwright/test');

const LAMP = { id: 'lamp', label: 'Lamp', icon: '💡', color: '#6b7280', cmd: 'lamp.exe', toggle: true,
  stateKey: 'lamp-on', offCmd: 'lamp-off.exe', offArgs: '--now' };

async function editor(page) {
  await page.setViewportSize({ width: 1280, height: 860 });
  await page.addInitScript((config) => { if (!localStorage.getItem('pb-demo-config')) localStorage.setItem('pb-demo-config', config); },
    JSON.stringify({ rules: [], shortcuts: [LAMP], pages: [{ id: 'one', title: 'One', widgets: [] }] }));
  await page.goto('/settings/#shortcuts');
  await page.locator('#deck .key').first().click();
  await expect(page.locator('#editor input[value="lamp-on"]')).toBeVisible();
}

const leftovers = (page) => page.evaluate(() => ['stateKey', 'offCmd', 'offArgs'].filter((k) => cfg.shortcuts[0][k] != null));

test('picking the screens preset drops the state key and the off action, and the key stays an on / off key', async ({ page }) => {
  await editor(page);
  await page.locator('#editor select:has(option[value="builtin:screens"])').selectOption('builtin:screens');
  expect(await page.evaluate(() => cfg.shortcuts[0].cmd)).toBe('builtin:screens');
  expect(await leftovers(page)).toEqual([]);
  await expect(page.locator('#editor input[value="lamp-on"]')).toHaveCount(0);
  const toggle = page.locator('#editor label.check input[type="checkbox"]').first();
  await expect(toggle).toBeChecked();
  await expect(toggle).toBeDisabled();
});

test('typing an own-state command drops them too, and another command keeps them', async ({ page }) => {
  await editor(page);
  const cmd = page.locator('#editor input.technical-input').first();
  await cmd.fill('other.exe');
  expect(await leftovers(page)).toEqual(['stateKey', 'offCmd', 'offArgs']);
  await cmd.fill('builtin:phone-mic');
  expect(await leftovers(page)).toEqual([]);
});
