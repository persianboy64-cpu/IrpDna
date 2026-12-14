import { chromium } from 'playwright';
import assert from 'node:assert/strict';

const baseURL = (process.env.IRP_BASE_URL || 'https://irp-v1-preview.onrender.com').replace(/\/$/, '');
const runTag = 'E2E_' + Date.now();
const errors = [];
const checks = [];
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ serviceWorkers: 'block' });
const page = await context.newPage();
page.setDefaultTimeout(15000);
page.on('pageerror', e => errors.push('pageerror: ' + e.message));
page.on('requestfailed', r => errors.push('requestfailed: ' + r.method() + ' ' + r.url() + ' ' + (r.failure()?.errorText || '')));
page.on('response', r => {
  if (new URL(r.url()).origin === baseURL && r.status() >= 500)
    errors.push('HTTP ' + r.status() + ' ' + r.request().method() + ' ' + new URL(r.url()).pathname);
});
page.on('dialog', d => d.accept());

async function check(name, fn) {
  await fn();
  checks.push(name);
  console.log('PASS ' + name);
}
async function go(pageName) {
  await page.locator('.nav button[data-page="' + pageName + '"]').click();
  await page.locator('#page-' + pageName).waitFor({ state: 'visible' });
}
async function waitRow(selector, text, present = true) {
  await page.waitForFunction(({ selector, text, present }) => {
    const rows = [...document.querySelectorAll(selector + ' tr')];
    const found = rows.some(x => x.innerText.includes(text));
    return present ? found : !found;
  }, { selector, text, present });
}
async function setDate(selector, value) {
  await page.locator(selector).evaluate((el, v) => {
    el.value = v;
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }, value);
}

try {
  const health = await context.request.get(baseURL + '/health/ready');
  assert.equal(health.status(), 200, 'API/database readiness failed');
  const preview = await context.request.get(baseURL + '/api/auth/preview-status');
  assert.equal(preview.status(), 200, 'Preview status endpoint failed');
  assert.equal((await preview.json()).enabled, true, 'Preview auth bypass is not enabled');

  await page.goto(baseURL, { waitUntil: 'domcontentloaded' });
  await page.locator('#shell').waitFor({ state: 'visible', timeout: 30000 });
  await page.waitForFunction(() => document.querySelector('#pageCrumb')?.textContent?.length > 0);
  checks.push('Preview app opens directly without login');

  const pellaName = runTag + '_Pella';
  const pellaEdited = pellaName + '_EDIT';
  await check('Pella create, edit and deactivate', async () => {
    await go('pellas');
    await page.locator('#pellaName').fill(pellaName);
    await page.locator('#pellaForm button[type=submit]').click();
    await waitRow('#pellaRows', pellaName);
    const row = page.locator('#pellaRows tr').filter({ hasText: pellaName });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.locator('#pellaName').fill(pellaEdited);
    await page.locator('#pellaForm button[type=submit]').click();
    await waitRow('#pellaRows', pellaEdited);
    const edited = page.locator('#pellaRows tr').filter({ hasText: pellaEdited });
    await edited.getByRole('button', { name: 'غیرفعال‌سازی' }).click();
    await page.waitForFunction(t => [...document.querySelectorAll('#pellaRows tr')].some(r => r.innerText.includes(t) && r.innerText.includes('غیرفعال')), pellaEdited);
  });

  const categoryName = runTag + '_Category';
  const categoryEdited = categoryName + '_EDIT';
  await check('Base category create, edit and deactivate', async () => {
    await go('basecategories');
    await page.locator('#baseCategoryName').fill(categoryName);
    await page.locator('#baseCategoryForm button[type=submit]').click();
    await waitRow('#baseCategoryRows', categoryName);
    const row = page.locator('#baseCategoryRows tr').filter({ hasText: categoryName });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.locator('#baseCategoryName').fill(categoryEdited);
    await page.locator('#baseCategoryForm button[type=submit]').click();
    await waitRow('#baseCategoryRows', categoryEdited);
    const edited = page.locator('#baseCategoryRows tr').filter({ hasText: categoryEdited });
    await edited.getByRole('button', { name: 'غیرفعال‌سازی' }).click();
    await page.waitForFunction(t => [...document.querySelectorAll('#baseCategoryRows tr')].some(r => r.innerText.includes(t) && r.innerText.includes('غیرفعال')), categoryEdited);
  });

  const contractorName = runTag + '_Contractor';
  const contractorEdited = contractorName + '_EDIT';
  await check('Contractor create, edit and delete', async () => {
    await go('contractors');
    const form = page.locator('#contractorForm');
    await form.locator('[name=name]').fill(contractorName);
    await form.locator('[name=phone]').fill('09120000000');
    await form.locator('[name=address]').fill('E2E test record');
    await form.locator('button[type=submit]').click();
    await waitRow('#contractorRows', contractorName);
    const row = page.locator('#contractorRows tr').filter({ hasText: contractorName });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await form.locator('[name=name]').fill(contractorEdited);
    await form.locator('button[type=submit]').click();
    await waitRow('#contractorRows', contractorEdited);
    const edited = page.locator('#contractorRows tr').filter({ hasText: contractorEdited });
    await edited.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#contractorRows', contractorEdited, false);
  });

  const deviceCode = runTag + '_D1';
  const deviceName = runTag + '_Device';
  const deviceEdited = deviceName + '_EDIT';
  await check('Device create, edit, refresh and delete', async () => {
    await go('devices');
    const form = page.locator('#deviceForm');
    await form.locator('[name=code]').fill(deviceCode);
    await form.locator('[name=name]').fill(deviceName);
    await form.locator('[name=ownerName]').fill(runTag + '_Owner');
    await form.locator('button[type=submit]').click();
    await waitRow('#deviceRows', deviceCode);
    const row = page.locator('#deviceRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await form.locator('[name=name]').fill(deviceEdited);
    await form.locator('button[type=submit]').click();
    await waitRow('#deviceRows', deviceEdited);
    const edited = page.locator('#deviceRows tr').filter({ hasText: deviceCode });
    await edited.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#deviceRows', deviceCode, false);
  });

  await check('Rates list loads and returns valid data', async () => {
    await go('rates');
    const response = await context.request.get(baseURL + '/api/rates');
    assert.equal(response.status(), 200);
    assert.ok(Array.isArray(await response.json()));
  });

  await check('All core read endpoints respond successfully', async () => {
    const endpoints = ['/api/devices','/api/contractors','/api/pellas','/api/base-categories','/api/base-mappings','/api/rates','/api/settings','/api/operations/weight','/api/operations/hours','/api/operations/fuel','/api/reports/daily','/api/reports/dashboard'];
    for (const endpoint of endpoints) {
      const response = await context.request.get(baseURL + endpoint);
      assert.equal(response.status(), 200, endpoint + ' returned ' + response.status());
      await response.body();
    }
  });

  await check('Diagnostics benchmark endpoint responds successfully', async () => {
    const response = await context.request.get(baseURL + '/api/diagnostics/benchmark');
    assert.equal(response.status(), 200);
    const body = await response.json();
    assert.ok(body);
  });

  if (errors.length) throw new Error('Browser/runtime errors:\n' + errors.join('\n'));
  console.log(JSON.stringify({ status: 'passed', runTag, checks, errors }, null, 2));
} catch (error) {
  await page.screenshot({ path: 'playwright-failure.png', fullPage: true }).catch(() => {});
  console.error(JSON.stringify({ status: 'failed', runTag, checks, errors, message: error.stack || String(error) }, null, 2));
  process.exitCode = 1;
} finally {
  await browser.close();
}
