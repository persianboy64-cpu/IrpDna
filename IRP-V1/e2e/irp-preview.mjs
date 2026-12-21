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

async function captureVisualScreenshot(path, fullPage = true) {
  try {
    await page.screenshot({ path, fullPage, animations: 'disabled', timeout: 30000 });
  } catch (error) {
    console.warn('Screenshot fallback for ' + path + ': ' + error.message);
    await page.screenshot({ path, fullPage: false, animations: 'disabled', timeout: 30000 });
  }
}

async function check(name, fn) {
  await fn();
  checks.push(name);
  if (visualMode) {
    const index = String(checks.length).padStart(2, '0');
    const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 64) || 'check';
    await captureVisualScreenshot(`${artifactDir}/screenshots/${index}-${slug}.png`, true);
  }
  console.log('PASS ' + name);
}
async function chooseEnhancedSelect(id, optionText) {
  const wrapper = page.locator('#' + id).locator('xpath=..');
  await wrapper.locator('.search-select-input').click();
  await wrapper.locator('.search-select-option').filter({ hasText: optionText }).click();
}
async function chooseEnhancedSelectBySelector(selector, optionText, value) {
  const select = page.locator(selector);
  const wrapper = select.locator('xpath=..');
  await wrapper.locator('.search-select-input').click();
  await wrapper.locator('.search-select-option').filter({ hasText: optionText }).click();
  await page.waitForFunction(({ selector, value }) =>
    document.querySelector(selector)?.value === String(value), { selector, value: String(value) });
}

async function canClickInViewport(locator) {
  return locator.evaluate(el => {
    const r = el.getBoundingClientRect();
    if (!r.width || !r.height || r.bottom <= 0 || r.top >= innerHeight || r.right <= 0 || r.left >= innerWidth) return false;
    const x = Math.min(innerWidth - 1, Math.max(0, r.left + r.width / 2));
    const y = Math.min(innerHeight - 1, Math.max(0, r.top + r.height / 2));
    const top = document.elementFromPoint(x, y);
    return top === el || el.contains(top);
  }).catch(() => false);
}

async function go(pageName) {
  const navButton = page.locator('.nav button[data-page="' + pageName + '"]');
  const activePage = await page.locator('.page.active').getAttribute('id').catch(() => '');
  if (pageName === 'settings' && activePage === 'page-settings') {
    // The full-screen settings overlay covers the global sidebar; use its in-page navigation.
    await page.evaluate(() => go('settings'));
  } else if (await canClickInViewport(navButton)) {
    await navButton.click();
  } else if (pageName === 'settings' && await canClickInViewport(page.locator('.arya-side-settings button'))) {
    // Desktop dashboard intentionally hides the global sidebar; use its visible Settings shortcut.
    await page.locator('.arya-side-settings button').click();
  } else {
    await page.evaluate(name => go(name), pageName);
  }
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
    for (const x of await get('/api/fuel/purchases')) if (String(x.supplier || '').startsWith(prefix) || String(x.invoiceNumber || '').startsWith(prefix)) await del('/api/fuel/purchases/' + x.id);
    for (const x of await get('/api/finance/transactions')) if (String(x.reference || '').startsWith(prefix)) await del('/api/finance/transactions/' + x.id);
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

/*
 * Persistent preview dataset: exactly 300 linked DEMO_ records across all operational areas.
 * These records are intentionally excluded from cleanupTestData(runTag) and remain in the preview DB.
 */
async function seedPersistentDemoData() {
  const get = async path => {
    const r = await context.request.get(baseURL + path);
    if (!r.ok()) throw new Error('GET ' + path + ' ' + r.status());
    return r.json();
  };
  const post = async (path, body, expected = [200, 201, 409]) => {
    const r = await context.request.post(baseURL + path, { data: body });
    if (!expected.includes(r.status()))
      throw new Error('POST ' + path + ' returned ' + r.status() + ': ' + (await r.text()).slice(0, 500));
    return r.json().catch(() => null);
  };
  const prefix = 'DEMO_';
  const date = '2026-11-01';
  let contractors = await get('/api/contractors');
  for (let i = 1; i <= 3; i++) {
    const name = prefix + 'پیمانکار_' + String(i).padStart(2, '0');
    if (!contractors.some(x => x.name === name)) {
      await post('/api/contractors', { name, address: 'محدوده معدن - داده آزمایشی', phone: '09120000000', contractStartDate: '2026-01-01' });
      contractors = await get('/api/contractors');
    }
  }
  const demoContractors = contractors.filter(x => x.name.startsWith(prefix)).slice(0, 3);
  assert.equal(demoContractors.length, 3, 'Expected exactly three DEMO_ contractors');
  // Normalize only the persistent demo contractors' active history so historical test operations validate.
  const put = async (path, body) => {
    const r = await context.request.put(baseURL + path, { data: body });
    if (!r.ok()) throw new Error('PUT ' + path + ' returned ' + r.status() + ': ' + (await r.text()).slice(0, 400));
  };
  for (const contractor of demoContractors) {
    await put('/api/contractors/' + contractor.id + '/status', {
      isActive: true, effectiveFrom: '2026-01-01'
    });
  }

  let pellas = await get('/api/pellas');
  for (let i = 1; i <= 5; i++) {
    const name = prefix + 'پله_' + String(i).padStart(2, '0');
    if (!pellas.some(x => x.name === name)) {
      await post('/api/pellas', { name });
      pellas = await get('/api/pellas');
    }
  }
  const demoPellas = pellas.filter(x => x.name.startsWith(prefix)).slice(0, 5);
  assert.equal(demoPellas.length, 5, 'Expected exactly five DEMO_ pellas');

  let categories = await get('/api/base-categories');
  for (let i = 1; i <= 5; i++) {
    const name = prefix + 'دسته_' + String(i).padStart(2, '0');
    if (!categories.some(x => x.name === name)) {
      await post('/api/base-categories', { name });
      categories = await get('/api/base-categories');
    }
  }
  const demoCategories = categories.filter(x => x.name.startsWith(prefix)).slice(0, 5);
  assert.equal(demoCategories.length, 5, 'Expected exactly five DEMO_ categories');

  let devices = await get('/api/devices');
  const deviceSpecs = Array.from({ length: 12 }, (_, i) => ({
    code: prefix + 'D' + String(i + 1).padStart(2, '0'),
    name: ['کامیون ۱۰ چرخ', 'کامیون کمپرسی', 'کامیون معدن', 'بیل مکانیکی ۳۲۰', 'بیل مکانیکی ۴۰۰', 'لودر ۹۵۰'][i % 6],
    type: i < 6 ? 'کامیون' : i < 9 ? 'بیل' : 'لودر',
    workRole: i < 6 ? 'بارگیرنده' : 'بارکننده',
    contractorId: demoContractors[i % demoContractors.length].id,
    identityMode: 'name',
    ownerName: prefix + 'مالک_' + String((i % 3) + 1)
  }));
  for (const spec of deviceSpecs) {
    if (!devices.some(x => x.code === spec.code)) {
      await post('/api/devices', spec);
      devices = await get('/api/devices');
    }
  }
  const demoDevices = devices.filter(x => x.code.startsWith(prefix)).sort((a,b) => a.code.localeCompare(b.code));
  assert.equal(demoDevices.length, 12, 'Expected exactly twelve DEMO_ devices');

  let mappings = await get('/api/base-mappings');
  for (let i = 0; i < 5; i++) {
    const cargoType = prefix + 'نوع_بار_' + String(i + 1).padStart(2, '0');
    if (!mappings.some(x => x.cargoType === cargoType)) {
      await post('/api/base-mappings', {
        cargoType,
        pella: demoPellas[i].name,
        baseName: prefix + 'مبنا_' + String(i + 1).padStart(2, '0'),
        baseCategoryId: demoCategories[i].id
      });
      mappings = await get('/api/base-mappings');
    }
  }
  const demoMappings = mappings.filter(x => x.cargoType.startsWith(prefix));
  assert.equal(demoMappings.length, 5, 'Expected exactly five DEMO_ base mappings');

  let rates = await get('/api/rates');
  const settingsForRates = await get('/api/settings');
  const legacyGeneralAmount = 731234 * (settingsForRates.currencyUnit === 'toman' ? 10 : 1);
  const isLegacyGeneralDemoRate = x => x.deviceCode === '' &&
    ['2026-10-01', date].includes(x.effectiveDate) && x.rateType === 'وزنی' &&
    Number(x.amount) === legacyGeneralAmount;
  let taggedDemoRates = rates.filter(x => String(x.deviceCode || '').startsWith(prefix));
  let legacyGeneralRate = rates.find(isLegacyGeneralDemoRate);
  // Accept either seed layout from an interrupted earlier run: five tagged device rates,
  // or four tagged rates plus one marked general rate. Never add a second set.
  if (taggedDemoRates.length + (legacyGeneralRate ? 1 : 0) === 0) {
    const rateSpecs = demoDevices.slice(0, 5).map((d, i) => ({
      effectiveDate: date, deviceCode: d.code, rateType: 'وزنی', amount: 810000 + i * 25000
    }));
    for (const spec of rateSpecs) {
      if (!rates.some(x => x.effectiveDate === spec.effectiveDate && x.deviceCode === spec.deviceCode && x.rateType === spec.rateType)) {
        await post('/api/rates', spec);
        rates = await get('/api/rates');
      }
    }
    taggedDemoRates = rates.filter(x => x.deviceCode.startsWith(prefix));
    legacyGeneralRate = rates.find(isLegacyGeneralDemoRate);
  }
  const demoRates = [...taggedDemoRates, ...(legacyGeneralRate ? [legacyGeneralRate] : [])];
  assert.equal(demoRates.length, 5, 'Expected exactly five persistent demo rates');

  let weights = await get('/api/operations/weight');
  for (let i = 0; i < 180; i++) {
    const device = demoDevices[i % demoDevices.length];
    const sourceReference = 'DEMO_SEED_W_' + String(i + 1).padStart(4, '0');
    if (!weights.some(x => x.sourceReference === sourceReference)) {
      const day = String((i % 18) + 1).padStart(2, '0');
      await post('/api/operations/weight', {
        operationDate: '2026-12-' + day,
        deviceCode: device.code,
        baseName: '',
        baseCategoryName: demoCategories[i % demoCategories.length].name,
        workGroup: ['استخراج', 'بارگیری', 'حمل', 'دپو'][i % 4],
        weight: 18 + (i % 23),
        services: 1 + (i % 3),
        sourceReference
      });
    }
  }
  weights = await get('/api/operations/weight');
  const demoWeights = weights.filter(x => String(x.sourceReference || '').startsWith('DEMO_SEED_W_'));
  assert.equal(demoWeights.length, 180, 'Expected exactly 180 persistent DEMO_ weight operations');

  let hours = await get('/api/operations/hours');
  for (let i = 0; i < 40; i++) {
    const deviceIndex = i % 10;
    const day = String(2 + Math.floor(i / 10) * 4).padStart(2, '0');
    const device = demoDevices[deviceIndex];
    const operationDate = '2026-11-' + day;
    if (!hours.some(x => x.deviceCode === device.code && x.operationDate === operationDate)) {
      await post('/api/operations/hours', {
        operationDate, deviceCode: device.code,
        regularHours: 8 + (i % 3), overtimeHours: i % 2
      });
    }
  }
  hours = await get('/api/operations/hours');
  const demoHours = hours.filter(x => String(x.deviceCode || '').startsWith(prefix));
  assert.equal(demoHours.length, 40, 'Expected exactly 40 persistent DEMO_ hours records');

  let fuelPurchases = await get('/api/fuel/purchases');
  if (!fuelPurchases.some(x => x.supplier === 'DEMO_SEED')) {
    await post('/api/fuel/purchases', {
      operationDate: '2026-11-01', fuelType: 'سوخت دولتی از شرکت نفت',
      quantity: 100000, unitPrice: 0, supplier: 'DEMO_SEED', invoiceNumber: 'DEMO_SEED_TANK'
    });
  }
  let fuel = await get('/api/operations/fuel');
  for (let i = 0; i < 45; i++) {
    const deviceIndex = i < 44 ? Math.floor(i / 4) : 11;
    const cycle = i < 44 ? i % 4 : 0;
    const day = String(1 + cycle * 4).padStart(2, '0');
    const device = demoDevices[deviceIndex];
    const operationDate = '2026-11-' + day;
    if (!fuel.some(x => x.deviceCode === device.code && x.operationDate === operationDate)) {
      await post('/api/operations/fuel', {
        operationDate, deviceCode: device.code,
        fuelType: 'سوخت دولتی از شرکت نفت', purchase: 0, consumption: 95 + (i % 9) * 8
      });
    }
  }
  fuel = await get('/api/operations/fuel');
  const demoFuel = fuel.filter(x => String(x.deviceCode || '').startsWith(prefix));
  assert.equal(demoFuel.length, 45, 'Expected exactly 45 persistent DEMO_ fuel records');

  const counts = {
    contractors: demoContractors.length, pellas: demoPellas.length,
    baseCategories: demoCategories.length, baseMappings: demoMappings.length,
    devices: demoDevices.length, rates: demoRates.length,
    weight: demoWeights.length, hours: demoHours.length, fuel: demoFuel.length
  };
  const total = Object.values(counts).reduce((sum, value) => sum + value, 0);
  assert.equal(total, 300, 'Persistent demo dataset must contain exactly 300 records');
  return { prefix, counts, total };
}


/* Read-only post-cleanup assertion: the permanent DEMO_ dataset must survive every E2E cleanup. */
async function verifyPersistentDemoData() {
  const paths = [
    '/api/contractors','/api/pellas','/api/base-categories','/api/base-mappings',
    '/api/devices','/api/rates','/api/operations/weight','/api/operations/hours','/api/operations/fuel'
  ];
  const data = await Promise.all(paths.map(async path => {
    const r = await context.request.get(baseURL + path);
    if (!r.ok()) throw new Error('GET ' + path + ' after cleanup returned ' + r.status());
    return r.json();
  }));
  const [contractors,pellas,categories,mappings,devices,rates,weights,hours,fuel] = data;
  const demoRates = rates.filter(x => String(x.deviceCode || '').startsWith('DEMO_') ||
    (x.deviceCode === '' && ['2026-10-01','2026-11-01'].includes(x.effectiveDate) &&
     x.rateType === 'وزنی' && [731234,7312340].includes(Number(x.amount))));
  const counts = {
    contractors: contractors.filter(x => x.name.startsWith('DEMO_')).length,
    pellas: pellas.filter(x => x.name.startsWith('DEMO_')).length,
    baseCategories: categories.filter(x => x.name.startsWith('DEMO_')).length,
    baseMappings: mappings.filter(x => x.cargoType.startsWith('DEMO_')).length,
    devices: devices.filter(x => x.code.startsWith('DEMO_')).length,
    rates: demoRates.length,
    weight: weights.filter(x => String(x.sourceReference || '').startsWith('DEMO_SEED_W_')).length,
    hours: hours.filter(x => String(x.deviceCode || '').startsWith('DEMO_')).length,
    fuel: fuel.filter(x => String(x.deviceCode || '').startsWith('DEMO_')).length
  };
  const total = Object.values(counts).reduce((sum,value) => sum + value, 0);
  assert.equal(total, 300, 'The permanent DEMO_ dataset changed during E2E cleanup');
  return { counts, total };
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
  if (visualMode) await captureVisualScreenshot(`${artifactDir}/screenshots/00-preview-app-open.png`, false);

  await check('Persistent 300-record demo dataset is present across all sections', async () => {
    const seeded = await seedPersistentDemoData();
    assert.equal(seeded.total, 300);
    console.log(JSON.stringify({ persistentDemoSeed: seeded }));
  });

  await check('Full-screen settings hub, general settings and close controls work', async () => {
    await go('settings');
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-desktop-home.png', false);
    const frame = await page.locator('#page-settings').evaluate(el => {
      const r = el.getBoundingClientRect();
      return { position: getComputedStyle(el).position, width: r.width, height: r.height, viewportWidth: innerWidth, viewportHeight: innerHeight };
    });
    assert.equal(frame.position, 'fixed', 'Settings must open as a full-screen overlay');
    assert.ok(frame.width >= frame.viewportWidth - 2 && frame.height >= frame.viewportHeight - 2, 'Settings overlay does not cover the viewport');
    await page.locator('#settingsCloseHome').waitFor({ state: 'visible' });
    const labels = await page.locator('.settings-card-copy b').allTextContents();
    assert.deepEqual(labels, ['عمومی و محاسبات', 'حساب و امنیت', 'ظاهر و تجربه کاربری', 'به‌روزرسانی']);
    await page.locator('.settings-card-main').filter({ hasText: 'عمومی و محاسبات' }).click();
    await page.locator('#settingsDetailGeneral').waitFor({ state: 'visible' });
    await page.locator('#settingsCloseDetail').waitFor({ state: 'visible' });
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-desktop-general.png', false);
    await page.locator('#companySettingsReadOnlyHint').waitFor({ state: 'visible' });
    assert.equal(await page.locator('#settingCompanyName').isDisabled(), true, 'Preview Manager must see general settings without editing privileges');
    const motion = await page.evaluate(() => ({ mode: document.documentElement.dataset.motion, reduced: matchMedia('(prefers-reduced-motion: reduce)').matches }));
    const animated = await page.locator('#settingsDetailView').evaluate(el => el.classList.contains('settings-view-enter'));
    assert.ok(animated || motion.mode === 'none' || motion.reduced, 'Settings detail transition did not honor motion preferences');
    const settings = await (await context.request.get(baseURL + '/api/settings')).json();
    await page.waitForFunction(name => document.querySelector('#settingCompanyName')?.value === name, settings.companyName);
    assert.equal(await page.locator('#settingCalendar').inputValue(), settings.calendarType);
    assert.equal(await page.locator('#settingWeightUnit').inputValue(), settings.weightUnit);
    assert.equal(await page.locator('#settingCurrency').inputValue(), settings.currencyUnit);
    assert.equal(Number(await page.locator('#settingRetention').inputValue()), Number(settings.retentionPercent));
    await page.locator('#settingsCloseDetail').click();
    await page.locator('#page-dashboard').waitFor({ state: 'visible' });
    await go('settings');
    await page.locator('#settingsCloseHome').click();
    await page.locator('#page-dashboard').waitFor({ state: 'visible' });
    await page.setViewportSize({ width: 390, height: 844 });
    await go('settings');
    const mobileColumns = await page.locator('.settings-home-grid').evaluate(el => getComputedStyle(el).gridTemplateColumns.split(' ').length);
    assert.equal(mobileColumns, 1, 'Settings cards must stack cleanly on narrow mobile screens');
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-mobile-390.png', false);
    await page.locator('#settingsCloseHome').click();
    await page.locator('#page-dashboard').waitFor({ state: 'visible' });
    await page.setViewportSize({ width: 1280, height: 720 });
  });

  await check('Security and update settings open with the correct preview options', async () => {
    await go('settings');
    await page.locator('.settings-card-main').filter({ hasText: 'حساب و امنیت' }).click();
    await page.locator('#settingsDetailSecurity').waitFor({ state: 'visible' });
    await page.locator('#selfPasswordForm').waitFor({ state: 'visible' });
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-security.png', false);
    assert.equal(await page.locator('#settingsUsersPanel').evaluate(el => el.hidden), true,
      'User administration must remain hidden in the preview Manager role');
    await page.locator('#settingsCloseDetail').click();
    await page.locator('#page-dashboard').waitFor({ state: 'visible' });
    await go('settings');
    await page.locator('.settings-card-main').filter({ hasText: 'به‌روزرسانی' }).click();
    await page.locator('#settingsDetailUpdates').waitFor({ state: 'visible' });
    await page.locator('#webUpdateInfo').waitFor({ state: 'visible' });
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-updates.png', false);
    await page.locator('#settingsCloseDetail').click();
    await page.locator('#page-dashboard').waitFor({ state: 'visible' });
  });

  await check('Appearance, font and animation settings persist across reload and can be restored', async () => {
    await go('settings');
    await page.locator('.settings-card-main').filter({ hasText: 'ظاهر و تجربه کاربری' }).click();
    await page.locator('#settingsDetailAppearance').waitFor({ state: 'visible' });
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/settings-appearance.png', false);
    const original = await page.evaluate(() => ({
      appearance: { mode: appearanceState.mode, skin: appearanceState.skin },
      ui: { ...uiPreferences }
    }));
    await page.locator('[data-theme-mode="dark"]').click();
    await page.locator('[data-skin-choice="emerald"]').click();
    await chooseEnhancedSelect('uiFontFamily', 'فونت ساده');
    await chooseEnhancedSelect('uiFontSize', '۱۶');
    await chooseEnhancedSelect('uiAnimationStyle', 'محو شدن');
    await chooseEnhancedSelect('uiAnimationSpeed', '۳۸۰');
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.locator('#shell').waitFor({ state: 'visible', timeout: 30000 });
    const saved = await page.evaluate(() => ({
      skin: document.documentElement.dataset.skin,
      theme: document.documentElement.dataset.theme,
      font: document.documentElement.style.getPropertyValue('--ui-font'),
      fontSize: document.documentElement.style.getPropertyValue('--ui-font-size'),
      motion: document.documentElement.dataset.motion,
      speed: document.documentElement.style.getPropertyValue('--ui-motion-duration')
    }));
    assert.equal(saved.skin, 'emerald', 'Selected skin did not persist');
    assert.equal(saved.theme, 'dark', 'Selected theme did not persist');
    assert.equal(saved.font, 'Arial,sans-serif', 'Selected font did not persist');
    assert.equal(saved.fontSize, '16px', 'Selected font size did not persist');
    assert.equal(saved.motion, 'fade', 'Selected animation style did not persist');
    assert.equal(saved.speed, '380ms', 'Selected animation speed did not persist');
    await page.evaluate(value => {
      restoreAppearanceState(value.appearance);
      restoreUiPreferences(value.ui);
    }, original);
  });

  await check('Dashboard renders with seeded data and remains safe when its root is absent', async () => {
    await page.evaluate(() => go('dashboard'));
    await page.waitForFunction(() => document.querySelectorAll('#page-dashboard .arya-kpi').length === 5);
    await page.waitForFunction(() => document.querySelectorAll('#dashYear option').length > 0 && document.querySelectorAll('#dashMonth option').length > 0, { timeout: 15000 });
    const dashboardYears = await page.locator('#dashYear option').evaluateAll(options => options.map(option => ({ value: option.value, label: option.textContent.trim() })));
    const currentJalaliYear = await page.evaluate(() => String(aryaJalaliParts(new Date()).year));
    const currentJalaliLabel = await page.evaluate(year => new Intl.NumberFormat('fa-IR-u-nu-arabext', { useGrouping: false }).format(Number(year)), currentJalaliYear);
    assert.ok(dashboardYears.some(option => option.value === currentJalaliYear && option.label === currentJalaliLabel), 'Dashboard year filter must show current Jalali year ' + currentJalaliLabel + '; got ' + JSON.stringify(dashboardYears));
    const periodResponse = await context.request.get(baseURL + '/api/reports/dashboard/periods');
    assert.equal(periodResponse.status(), 200, 'Dashboard available-period endpoint must respond successfully');
    const periodData = await periodResponse.json();
    const latestOperationDate = [...(periodData.dates || [])].sort().at(-1);
    assert.ok(latestOperationDate, 'Dashboard period endpoint must return at least one operation date');
    const latestOperationMonth = await page.evaluate(date => new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', { month: 'numeric', timeZone: 'UTC' }).format(new Date(date + 'T12:00:00Z')), latestOperationDate);
    assert.equal(await page.locator('#dashMonth').inputValue(), latestOperationMonth, 'Dashboard must default to the latest available Jalali month, not an empty current month');
    await page.evaluate(() => {
      const year = document.querySelector('#dashYear');
      const month = document.querySelector('#dashMonth');
      if (year && [...year.options].some(x => x.value === '1405')) year.value = '1405';
      if (month) month.value = '';
      return loadExecutiveDashboard(false);
    });
    await page.waitForFunction(() => {
      const value = document.querySelector('#dkWeight')?.textContent?.trim() || '';
      return value !== '' && value !== '۰' && value !== '0';
    }, null, { timeout: 20000 });
    const values = await page.evaluate(() => ({
      services: document.querySelector('#dkServices')?.textContent,
      weight: document.querySelector('#dkWeight')?.textContent,
      hours: document.querySelector('#dkHours')?.textContent,
      fuel: document.querySelector('#dkFuel')?.textContent,
      amount: document.querySelector('#dkAmount')?.textContent
    }));
    assert.ok(Object.values(values).every(value => value && value !== '۰' && value !== '0'), 'One or more dashboard KPIs are empty: ' + JSON.stringify(values));
    await page.evaluate(() => {
      const root = document.querySelector('#page-dashboard');
      root.removeAttribute('id');
      try {
        toggleDashboardMotion(true);
        animateDashboardNumber('dkServices', 12, fmt);
      } finally {
        root.id = 'page-dashboard';
      }
    });
    console.log(JSON.stringify({ dashboardKpis: values }));
  });

  await check('Mobile dashboard KPI cards use balanced two-plus-three rows', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.evaluate(() => go('dashboard'));
    const heroHeight = await page.locator('#page-dashboard .arya-hero').evaluate(el => el.getBoundingClientRect().height);
    assert.ok(heroHeight <= 110, 'Mobile dashboard hero is still too tall: ' + heroHeight + 'px');
    const rows = await page.locator('#page-dashboard .arya-kpi').evaluateAll(nodes => {
      const groups = [];
      for (const node of nodes) {
        const top = Math.round(node.getBoundingClientRect().top);
        let group = groups.find(x => Math.abs(x.top - top) <= 3);
        if (!group) { group = { top, count: 0 }; groups.push(group); }
        group.count++;
      }
      return groups.sort((a,b) => a.top - b.top).map(x => x.count);
    });
    assert.deepEqual(rows, [2, 3], 'Expected 2 KPI cards on the first row and 3 on the second; got ' + rows.join(','));
    if (visualMode) await captureVisualScreenshot(artifactDir + '/screenshots/dashboard-mobile-390.png', false);
    await page.setViewportSize({ width: 1600, height: 1100 });
    await page.evaluate(() => go('dashboard'));
  });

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
    await selectDropdown('#weightPella', pellaEdited);
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#weightForm input[name=operationDate]', date);
    await page.locator('#weightForm [name=operationTime]').fill('08:30');
    await page.locator('#weightForm [name=cargoType]').fill(cargoType);
    await page.locator('#weightForm [name=origin]').fill('E2E مبدأ');
    await page.locator('#weightForm [name=destination]').fill('E2E مقصد');
    await page.locator('#weightForm [name=weight]').fill('10');
    await page.locator('#weightForm button[type=submit]').click();
    await page.locator('#page-weight button[onclick="loadRecords()"]').filter({ hasText: 'دریافت اطلاعات' }).click();
    await waitRow('#recordRows', deviceCode);
    const row = page.locator('#recordRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    // Wait for the asynchronous row fetch to populate the edit form before changing its values.
    await page.waitForFunction(code => document.querySelector('#weightForm [name=deviceCode]')?.value === code, deviceCode);
    await page.locator('#weightForm [name=weight]').fill('12');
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
    await form.locator('[name=startTime]').fill('07:00');
    await form.locator('[name=endTime]').fill('16:00');
    await form.locator('[name=breakHours]').fill('1');
    await form.locator('[name=workType]').fill('موظفی');
    await chooseEnhancedSelectBySelector('#hoursForm [name=isApproved]', 'تأیید شده', 'true');
    await form.locator('[name=notes]').fill('ثبت آزمایشی');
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
    await form.locator('[name=startTime]').fill('06:30');
    await form.locator('[name=endTime]').fill('17:00');
    await form.locator('[name=breakHours]').fill('1');
    await form.locator('[name=workType]').fill('اضافه‌کاری');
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
    await setDate('#fuelPurchaseForm input[name=operationDate]', date);
    const purchaseForm = page.locator('#fuelPurchaseForm');
    await purchaseForm.locator('[name=quantity]').fill('100');
    await purchaseForm.locator('[name=unitPrice]').fill('100');
    await purchaseForm.locator('[name=supplier]').fill(runTag);
    await purchaseForm.locator('[name=invoiceNumber]').fill(runTag + '_TANK');
    const purchaseResponsePromise = page.waitForResponse(r => r.url().endsWith('/api/fuel/purchases') && r.request().method() === 'POST');
    await purchaseForm.locator('button[type=submit]').click();
    const purchaseResponse = await purchaseResponsePromise;
    assert.equal(purchaseResponse.status(), 201, 'Central tank purchase failed');
    const purchaseData = await purchaseResponse.json();
    await selectDropdown('#fuelForm [name=deviceCode]', deviceCode);
    await form.locator('[name=consumption]').fill('10');
    const createResponsePromise = page.waitForResponse(r => r.url().endsWith('/api/operations/fuel') && r.request().method() === 'POST');
    await form.locator('button[type=submit]').click();
    const createResponse = await createResponsePromise;
    assert.equal(createResponse.status(), 201, 'Fuel create failed');
    await waitRow('#fuelRows', deviceCode);
    let row = page.locator('#fuelRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'ویرایش' }).click();
    await page.waitForFunction(code => document.querySelector('#fuelForm [name=deviceCode]')?.value === code, deviceCode);
    await form.locator('[name=consumption]').fill('20');
    const updateResponsePromise = page.waitForResponse(r => r.url().includes('/api/operations/fuel/') && r.request().method() === 'PUT');
    await form.locator('button[type=submit]').click();
    const updateResponse = await updateResponsePromise;
    assert.equal(updateResponse.status(), 200, 'Fuel update failed');
    row = page.locator('#fuelRows tr').filter({ hasText: deviceCode });
    await row.getByRole('button', { name: 'حذف' }).click();
    await waitRow('#fuelRows', deviceCode, false);
    await page.evaluate(async id => { const r = await fetch('/api/fuel/purchases/' + id, { method: 'DELETE' }); if (!r.ok) throw new Error('fuel purchase cleanup ' + r.status); }, purchaseData.id);
  });

  await check('Finance income and expense entry through UI', async () => {
    await go('finance');
    const form = page.locator('#financeForm');
    const date = new Date().toISOString().slice(0, 10);
    await setDate('#financeForm input[name=transactionDate]', date);
    await chooseEnhancedSelectBySelector('#financeForm [name=direction]', 'دریافت / درآمد', 'income');
    await chooseEnhancedSelectBySelector('#financeForm [name=category]', 'صورت‌وضعیت و درآمد عملیاتی', 'صورت‌وضعیت و درآمد عملیاتی');
    await form.locator('[name=amount]').fill('250000');
    await form.locator('[name=party]').fill(runTag + '_طرف حساب');
    await form.locator('[name=account]').fill('بانک آزمایشی');
    await form.locator('[name=reference]').fill(runTag + '_FIN');
    await form.locator('[name=description]').fill('ثبت آزمایشی دریافت');
    const responsePromise = page.waitForResponse(r => r.url().endsWith('/api/finance/transactions') && r.request().method() === 'POST');
    await form.locator('button[type=submit]').click();
    const response = await responsePromise;
    assert.equal(response.status(), 201, 'Finance transaction create failed');
    const transaction = await response.json();
    await waitRow('#financeRows', runTag + '_طرف حساب');
    await page.evaluate(async id => { const r = await fetch('/api/finance/transactions/' + id, { method: 'DELETE' }); if (!r.ok) throw new Error('finance cleanup ' + r.status); }, transaction.id);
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
  await captureVisualScreenshot('playwright-failure.png', false).catch(() => {});
  if (visualMode) await captureVisualScreenshot(`${artifactDir}/screenshots/failure.png`, false).catch(() => {});
  console.error(JSON.stringify({ status: 'failed', runTag, checks, errors, message: error.stack || String(error) }, null, 2));
  process.exitCode = 1;
} finally {
  await cleanupTestData(runTag);
  try {
    const persistent = await verifyPersistentDemoData();
    console.log(JSON.stringify({ persistentDemoAfterCleanup: persistent }));
  } catch (error) {
    console.error('Persistent demo data verification failed: ' + error.message);
    process.exitCode = 1;
  }
  if (visualMode) await context.tracing.stop({ path: `${artifactDir}/trace.zip` }).catch(() => {});
  await context.close().catch(() => {});
  await browser.close();
}
