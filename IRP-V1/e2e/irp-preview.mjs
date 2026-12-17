import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import { mkdirSync } from 'node:fs';

const baseURL = (process.env.IRP_BASE_URL || 'https://irp-v1-preview.onrender.com').replace(/\/$/, '');
const runTag = 'E2E_' + Date.now();
const errors = [];
const checks = [];
const visualMode = process.env.IRP_E2E_VISUAL === 'true';
const artifactDir = 'artifacts';
mkdirSync(artifactDir + '/screenshots', { recursive: true });
mkdirSync(artifactDir + '/video', { recursive: true });
const browser = await chromium.launch({ headless: process.env.IRP_E2E_HEADLESS !== 'false' });
const context = await browser.newContext({
  serviceWorkers: 'block',
  ...(visualMode ? { recordVideo: { dir: artifactDir + '/video', size: { width: 1600, height: 1100 } } } : {})
});
if (visualMode) await context.tracing.start({ screenshots: true, snapshots: true, sources: true });
const page = await context.newPage();
page.setDefaultTimeout(15000);
page.on('pageerror', e => errors.push('pageerror: ' + e.message));
page.on('requestfailed', r => { const reason = r.failure()?.errorText || ''; if (!reason.includes('ERR_ABORTED')) errors.push('requestfailed: ' + r.method() + ' ' + r.url() + ' ' + reason); });
page.on('response', r => {
  if (new URL(r.url()).origin === baseURL && r.status() >= 500)
    errors.push('HTTP ' + r.status() + ' ' + r.request().method() + ' ' + new URL(r.url()).pathname);
});
let promptAnswers = [];
let pellaCreateRequests = 0;
page.on('request', r => {
  if (new URL(r.url()).origin === baseURL && r.url().includes('/api/pellas') && r.method() === 'POST')
    pellaCreateRequests++;
});
page.on('dialog', async d => {
  if (d.type() === 'prompt') await d.accept(promptAnswers.shift() ?? '');
  else await d.accept();
});

async function check(name, fn) {
  await fn();
  checks.push(name);
  if (visualMode) {
    const index = String(checks.length).padStart(2, '0');
    const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 64) || 'check';
    await page.screenshot({ path: `${artifactDir}/screenshots/${index}-${slug}.png`, fullPage: true });
  }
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

// Exercise the visible searchable control; the native select is deliberately hidden.
async function selectDropdown(selector, value) {
  const select = page.locator(selector);
  const wrap = select.locator('xpath=..');
  const search = wrap.locator('.search-select-input');
  if (await search.count()) {
    await search.fill(String(value));
    await wrap.locator('.search-select-option').filter({ hasText: String(value) }).first().click();
    await page.waitForFunction(({ selector, value }) =>
      document.querySelector(selector)?.value === String(value), { selector, value: String(value) });
    return;
  }
  await select.selectOption(String(value));
}
async function cleanupTestData(prefix) {
  try {
    const get = async path => {
      const r = await context.request.get(baseURL + path);
      if (!r.ok()) throw new Error('GET ' + path + ' ' + r.status());
      return r.json();
    };
    const del = async path => {
      const r = await context.request.delete(baseURL + path);
      if (!r.ok() && r.status() !== 404) throw new Error('DELETE ' + path + ' ' + r.status());
    };
    const put = async (path, body) => {
      const r = await context.request.put(baseURL + path, { data: body });
      if (!r.ok() && r.status() !== 404) throw new Error('PUT ' + path + ' ' + r.status());
    };
    for (const x of await get('/api/operations/weight')) if (String(x.deviceCode || '').startsWith(prefix)) await del('/api/operations/weight/' + x.id);
    for (const x of await get('/api/operations/hours')) if (String(x.deviceCode || '').startsWith(prefix)) await del('/api/operations/hours/' + x.id);
    for (const x of await get('/api/operations/fuel')) if (String(x.deviceCode || '').startsWith(prefix)) await del('/api/operations/fuel/' + x.id);
    for (const x of await get('/api/base-mappings')) if (String(x.cargoType || '').startsWith(prefix)) await del('/api/base-mappings/' + x.id);
    for (const x of await get('/api/rates')) if (String(x.deviceCode || '').startsWith(prefix)) await del('/api/rates/' + x.id);
    for (const x of await get('/api/devices')) if (String(x.code || '').startsWith(prefix)) await del('/api/devices/' + x.id);
    for (const x of await get('/api/contractors')) if (String(x.name || '').startsWith(prefix)) await del('/api/contractors/' + x.id);
    for (const x of await get('/api/pellas')) if (String(x.name || '').startsWith(prefix) && x.isActive) await put('/api/pellas/' + x.id + '/status', { isActive: false });
    for (const x of await get('/api/base-categories')) if (String(x.name || '').startsWith(prefix) && x.isActive) await put('/api/base-categories/' + x.id + '/status', { isActive: false });
  } catch (e) {
    console.warn('E2E cleanup warning for ' + prefix + ': ' + e.message);
  }
}
async function setDate(selector, value) {
  await page.locator(selector).evaluate((el, iso) => {
    const key = el.dataset.dateValue;
    const display = document.querySelector('.date-display[data-date-key="' + key + '"]');
    if (!display) throw new Error('Date display control not found for ' + key);
    display.value = jalaliInputValue(fromIsoDate(iso));
    display.dispatchEvent(new Event('change', { bubbles: true }));
    if (!el.value) throw new Error('Date control did not accept the selected date');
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
  if (visualMode) await page.screenshot({ path: `${artifactDir}/screenshots/00-preview-app-open.png`, fullPage: true });

  const pellaName = runTag + '_Pella';
  const pellaEdited = pellaName + '_EDIT';
  await check('Pella create and edit; cleanup deactivates', async () => {
    await go('pellas');
    await page.locator('#pellaName').fill(pellaName);
    await page.locator('#pellaForm button[type=submit]').click();
    await page.locator('#pellaForm').evaluate(form => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    await waitRow('#pellaRows', pellaName);
    assert.equal(pellaCreateRequests, 1, 'Duplicate submit was sent for one user action');
    const row = page.locator('#pellaRows tr').filter({ hasText: pellaName });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.locator('#pellaName').fill(pellaEdited);
    await page.locator('#pellaForm button[type=submit]').click();
    await waitRow('#pellaRows', pellaEdited);
    assert.ok(await page.locator('#pellaRows tr').filter({ hasText: pellaEdited }).count());
    const raceName = runTag + '_RacePella';
    const raceResults = await Promise.all([1,2].map(() => context.request.post(baseURL + '/api/pellas', { data: { name: raceName } })));
    const raceStatuses = raceResults.map(r => r.status()).sort((a,b) => a-b);
    assert.deepEqual(raceStatuses, [201,409], 'Concurrent duplicate pella creation must produce one success and one conflict');
  });

  const categoryName = runTag + '_Category';
  const categoryEdited = categoryName + '_EDIT';
  await check('Base category create and edit; cleanup deactivates', async () => {
    await go('basecategories');
    await page.locator('#baseCategoryName').fill(categoryName);
    await page.locator('#baseCategoryForm button[type=submit]').click();
    await waitRow('#baseCategoryRows', categoryName);
    const row = page.locator('#baseCategoryRows tr').filter({ hasText: categoryName });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.locator('#baseCategoryName').fill(categoryEdited);
    await page.locator('#baseCategoryForm button[type=submit]').click();
    await waitRow('#baseCategoryRows', categoryEdited);
    assert.ok(await page.locator('#baseCategoryRows tr').filter({ hasText: categoryEdited }).count());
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
    assert.ok(await page.locator('#deviceRows tr').filter({ hasText: deviceEdited }).count());
  });

  const weightBase = runTag + '_Base';
  const cargoType = runTag + '_Cargo';
  let mappingSetup = null;
  await check('Weight operation create, read, edit and delete through UI', async () => {
    mappingSetup = await page.evaluate(async ({ cargoType, pellaName, baseName, categoryName }) => {
      const categories = await fetch('/api/base-categories').then(r => { if (!r.ok) throw new Error('categories ' + r.status); return r.json(); });
      const pellas = await fetch('/api/pellas').then(r => { if (!r.ok) throw new Error('pellas ' + r.status); return r.json(); });
      const category = categories.find(x => x.name === categoryName && x.isActive);
      const pella = pellas.find(x => x.name === pellaName && x.isActive);
      if (!category || !pella) throw new Error('E2E category or pella is not active');
      const discovered = await fetch('/api/base-mappings/discover', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ items: [{ cargoType, pella: pellaName }] }) });
      if (!discovered.ok) throw new Error('mapping discovery ' + discovered.status);
      const response = await fetch('/api/base-mappings', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ cargoType, pella: pellaName, baseName, baseCategoryId: category.id }) });
      if (!response.ok) throw new Error('mapping assignment ' + response.status + ' ' + await response.text());
      const mapping = await response.json();
      return { categoryId: category.id, pellaId: pella.id, mappingId: mapping.id };
    }, { cargoType, pellaName: pellaEdited, baseName: weightBase, categoryName: categoryEdited });
    await page.evaluate(() => loadBaseMappings());
    await go('weight');
    await selectDropdown('#weightDevice', deviceCode);
    assert.equal(await page.locator('#weightBase').count(), 0, 'Legacy base dropdown must be removed');
    const categoryOptions = await page.locator('#weightCategory option').evaluateAll(options => options.map(option => option.value));
    assert.ok(categoryOptions.includes(categoryEdited), 'Weight category dropdown must load active categories from the database');
    await selectDropdown('#weightCategory', categoryEdited);
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#weightForm input[name=operationDate]', date);
    await page.locator('#weightForm [name=weight]').fill('10');
    await page.locator('#weightForm [name=services]').fill('1');
    await page.locator('#weightForm button[type=submit]').click();
    await page.locator('#page-weight button[onclick="loadRecords()"]').filter({ hasText: 'دریافت اطلاعات' }).click();
    await waitRow('#recordRows', deviceCode);
    const row = page.locator('#recordRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    // Wait for the asynchronous row fetch to populate the edit form before changing its values.
    await page.waitForFunction(code => document.querySelector('#weightForm [name=deviceCode]')?.value === code, deviceCode);
    await page.locator('#weightForm [name=weight]').fill('12');
    await page.locator('#weightForm [name=services]').fill('2');
    const updateResponsePromise = page.waitForResponse(r => r.url().includes('/api/operations/weight/') && r.request().method() === 'PUT');
    await page.locator('#weightForm button[type=submit]').click();
    const updateResponse = await updateResponsePromise;
    assert.equal(updateResponse.status(), 200, 'Weight operation update failed');
    const updated = page.locator('#recordRows tr').filter({ hasText: deviceCode });
    await updated.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#recordRows', deviceCode, false);
    await page.evaluate(async id => {
      const r = await fetch('/api/base-mappings/' + id, { method: 'DELETE' });
      if (!r.ok && r.status !== 404) throw new Error('mapping cleanup ' + r.status);
    }, mappingSetup.mappingId);
  });

  await check('Rates create, edit, refresh and delete through UI', async () => {
    await go('rates');
    const form = page.locator('#rateForm');
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#rateForm input[name=effectiveDate]', date);
    await selectDropdown('#rateForm [name=deviceCode]', deviceCode);
    await selectDropdown('#rateForm [name=rateType]', 'وزنی');
    await form.locator('[name=amount]').fill('500');
    await form.locator('button[type=submit]').click();
    await waitRow('#rateRows', deviceCode);
    let row = page.locator('#rateRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await form.locator('[name=amount]').fill('750');
    await form.locator('button[type=submit]').click();
    await waitRow('#rateRows', deviceCode);
    row = page.locator('#rateRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#rateRows', deviceCode, false);
  });

  await check('Hours create, edit and delete through UI', async () => {
    await go('hours');
    const form = page.locator('#hoursForm');
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#hoursForm input[name=operationDate]', date);
    await selectDropdown('#hoursForm [name=deviceCode]', deviceCode);
    await form.locator('[name=regularHours]').fill('8');
    await form.locator('[name=overtimeHours]').fill('1');
    const createResponsePromise = page.waitForResponse(r => r.url().endsWith('/api/operations/hours') && r.request().method() === 'POST');
    await form.locator('button[type=submit]').click();
    const createResponse = await createResponsePromise;
    assert.equal(createResponse.status(), 201, 'Hours create failed');
    const refreshResponsePromise = page.waitForResponse(r => new URL(r.url()).pathname === '/api/operations/hours' && r.request().method() === 'GET');
    await page.locator('#page-hours').getByRole('button', { name: '↻ دریافت اطلاعات' }).click();
    const refreshResponse = await refreshResponsePromise;
    assert.equal(refreshResponse.status(), 200, 'Hours refresh failed');
    await waitRow('#hourRows', deviceCode);
    const row = page.locator('#hourRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.waitForFunction(code => document.querySelector('#hoursForm [name=deviceCode]')?.value === code, deviceCode);
    await form.locator('[name=regularHours]').fill('9');
    await form.locator('[name=overtimeHours]').fill('2');
    const updateResponsePromise = page.waitForResponse(r => r.url().includes('/api/operations/hours/') && r.request().method() === 'PUT');
    await form.locator('button[type=submit]').click();
    const updateResponse = await updateResponsePromise;
    assert.equal(updateResponse.status(), 200, 'Hours update failed');
    const updated = page.locator('#hourRows tr').filter({ hasText: deviceCode });
    await updated.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#hourRows', deviceCode, false);
  });

  await check('Fuel create, edit, refresh and delete through UI', async () => {
    await go('fuel');
    const form = page.locator('#fuelForm');
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#fuelForm input[name=operationDate]', date);
    await selectDropdown('#fuelForm [name=deviceCode]', deviceCode);
    await form.locator('[name=purchase]').fill('100');
    await form.locator('[name=consumption]').fill('10');
    const createResponsePromise = page.waitForResponse(r => r.url().endsWith('/api/operations/fuel') && r.request().method() === 'POST');
    await form.locator('button[type=submit]').click();
    const createResponse = await createResponsePromise;
    assert.equal(createResponse.status(), 201, 'Fuel create failed');
    await waitRow('#fuelRows', deviceCode);
    let row = page.locator('#fuelRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.waitForFunction(code => document.querySelector('#fuelForm [name=deviceCode]')?.value === code, deviceCode);
    await form.locator('[name=purchase]').fill('120');
    await form.locator('[name=consumption]').fill('20');
    const updateResponsePromise = page.waitForResponse(r => r.url().includes('/api/operations/fuel/') && r.request().method() === 'PUT');
    await form.locator('button[type=submit]').click();
    const updateResponse = await updateResponsePromise;
    assert.equal(updateResponse.status(), 200, 'Fuel update failed');
    row = page.locator('#fuelRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#fuelRows', deviceCode, false);
  });

  await check('E2E master data is cleaned without touching pre-existing records', async () => {
    // Remove only records owned by this unique E2E device before attempting device deletion.
    await page.evaluate(async code => {
      for (const type of ['weight', 'hours', 'fuel']) {
        const rows = await fetch('/api/operations/' + type + '?deviceCode=' + encodeURIComponent(code)).then(r => {
          if (!r.ok) throw new Error('load E2E ' + type + ' cleanup rows ' + r.status);
          return r.json();
        });
        for (const row of rows.filter(x => x.deviceCode === code)) {
          const response = await fetch('/api/operations/' + type + '/' + row.id, { method: 'DELETE' });
          if (!response.ok && response.status !== 404) throw new Error('delete E2E ' + type + ' row ' + response.status);
        }
      }
    }, deviceCode);
    if (mappingSetup?.mappingId) {
      const mappingResponse = await page.evaluate(async id => {
        const response = await fetch('/api/base-mappings/' + id, { method: 'DELETE' });
        return { ok: response.ok, status: response.status };
      }, mappingSetup.mappingId);
      if (!mappingResponse.ok && mappingResponse.status !== 404) throw new Error('delete E2E base mapping ' + mappingResponse.status);
    }
    await go('devices');
    const deviceRow = page.locator('#deviceRows tr').filter({ hasText: deviceCode });
    if (await deviceRow.count()) {
      await deviceRow.getByRole('button', { name: 'حذف' }).click();
      await waitRow('#deviceRows', deviceCode, false);
    }
    await page.evaluate(async ({ pellaId, categoryId }) => {
      for (const [path, id] of [['/api/pellas/', pellaId], ['/api/base-categories/', categoryId]]) {
        const r = await fetch(path + id + '/status', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ isActive: false }) });
        if (!r.ok && r.status !== 404) throw new Error('deactivate E2E master data ' + r.status);
      }
    }, { pellaId: mappingSetup?.pellaId, categoryId: mappingSetup?.categoryId });
  });

  await check('All core read endpoints respond successfully', async () => {
    const endpoints = ['/api/devices','/api/contractors','/api/pellas','/api/base-categories','/api/base-mappings','/api/rates','/api/settings','/api/operations/weight','/api/operations/hours','/api/operations/fuel','/api/reports/daily','/api/reports/dashboard'];
    for (const endpoint of endpoints) {
      const response = await context.request.get(baseURL + endpoint);
      assert.equal(response.status(), 200, endpoint + ' returned ' + response.status());
      await response.body();
    }
  });

  await check('Concurrent read stability and latency under controlled load', async () => {
    const endpoints = ['/api/devices','/api/contractors','/api/pellas','/api/base-categories','/api/base-mappings','/api/rates','/api/settings','/api/operations/weight','/api/operations/hours','/api/operations/fuel','/api/reports/daily','/api/reports/dashboard'];
    const samples = [];
    for (let round = 0; round < 3; round++) {
      const results = await Promise.all(endpoints.map(async endpoint => {
        const started = performance.now();
        const response = await context.request.get(baseURL + endpoint, { timeout: 20000 });
        const elapsedMs = Math.round(performance.now() - started);
        samples.push({ endpoint, elapsedMs, status: response.status() });
        assert.equal(response.status(), 200, endpoint + ' failed during concurrent load: ' + response.status());
        await response.body();
      }));
    }
    const sorted = samples.map(x => x.elapsedMs).sort((a,b) => a-b);
    const p50 = sorted[Math.floor((sorted.length - 1) * 0.50)];
    const p95 = sorted[Math.floor((sorted.length - 1) * 0.95)];
    const max = sorted.at(-1);
    console.log(JSON.stringify({ loadTest: { concurrentRequests: endpoints.length, rounds: 3, total: samples.length, p50Ms: p50, p95Ms: p95, maxMs: max } }));
    assert.ok(p95 < 10000, 'Read p95 exceeded 10 seconds: ' + p95 + 'ms');
    assert.ok(max < 20000, 'A read request exceeded 20 seconds: ' + max + 'ms');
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
  if (visualMode) await page.screenshot({ path: `${artifactDir}/screenshots/failure.png`, fullPage: true }).catch(() => {});
  console.error(JSON.stringify({ status: 'failed', runTag, checks, errors, message: error.stack || String(error) }, null, 2));
  process.exitCode = 1;
} finally {
  await cleanupTestData(runTag);
  if (visualMode) await context.tracing.stop({ path: `${artifactDir}/trace.zip` }).catch(() => {});
  await context.close().catch(() => {});
  await browser.close();
}
