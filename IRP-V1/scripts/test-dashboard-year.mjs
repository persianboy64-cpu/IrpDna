import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const htmlPath = new URL('../src/IRP.Api/wwwroot/index.html', import.meta.url);
const html = readFileSync(htmlPath, 'utf8');
const start = html.indexOf('function dashboardDateParts(value){');
const end = html.indexOf('\nfunction dashboardMonthsForYear', start);
assert.ok(start >= 0 && end > start, 'dashboardDateParts function was not found');

const parser = html.slice(start, end);
const sandbox = { result: null };
vm.createContext(sandbox);
vm.runInContext(`
function aryaJalaliParts(date) {
  const parts = new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', {
    year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC'
  }).formatToParts(date);
  return Object.fromEntries(parts.filter(x => x.type !== 'literal').map(x => [x.type, Number(x.value)]));
}
${parser}
result = [
  dashboardDateParts('1405-01-01'),
  dashboardDateParts('1405-09-30'),
  dashboardDateParts('2026-12-21')
];
`, sandbox);
const actual = JSON.parse(JSON.stringify(sandbox.result));
assert.equal(actual[0].year, 1405, 'Jalali date 1405-01-01 must remain in year 1405');
assert.equal(actual[1].year, 1405, 'Jalali date 1405-09-30 must remain in year 1405');
assert.equal(actual[2].year, 1405, 'Gregorian date 2026-12-21 must convert to Jalali year 1405');
assert.ok(!actual.some(x => x.year === 783 || x.year === 784), 'Dashboard parser must never turn Jalali dates into years 783/784');
console.log('Dashboard Jalali year regression tests passed:', actual);

const rangeStart = html.indexOf('function aryaJalaliRange(y,m){');
const rangeEnd = html.indexOf('\nasync function manageDropdownOption', rangeStart);
assert.ok(rangeStart >= 0 && rangeEnd > rangeStart, 'aryaJalaliRange function was not found');
const rangeFunction = html.slice(rangeStart, rangeEnd);
vm.runInContext(`
${rangeFunction}
result = [aryaJalaliRange(1405, 1), aryaJalaliRange(1405, 9), aryaJalaliRange(1405, 10), aryaJalaliRange(1405, 12)];
`, sandbox);
const ranges = JSON.parse(JSON.stringify(sandbox.result));
assert.deepEqual(ranges, [
  { from: '2026-03-21', to: '2026-04-20' },
  { from: '2026-11-22', to: '2026-12-21' },
  { from: '2026-12-22', to: '2027-01-20' },
  { from: '2027-02-20', to: '2027-03-20' }
], 'Jalali dashboard periods must be converted to the correct Gregorian API date ranges, including month 12');
console.log('Dashboard Jalali-to-Gregorian range regression tests passed:', ranges);

const dateFmtStart = html.indexOf('const dateFmt=');
const dateFmtEnd = html.indexOf('\\nconst dateLocale=', dateFmtStart);
assert.ok(dateFmtStart >= 0 && dateFmtEnd > dateFmtStart, 'safe date formatter must exist');
const dateFmtSource = html.slice(dateFmtStart, dateFmtEnd);
vm.runInContext(`
const aryaMonthNames = ['فروردین','اردیبهشت','خرداد','تیر','مرداد','شهریور','مهر','آبان','آذر','دی','بهمن','اسفند'];
const calendarName = () => 'persian';
const dateLocale = () => 'fa-IR';
${dateFmtSource}
result = [dateFmt('—'), dateFmt('not-a-date'), dateFmt('1405-09-30')];
`, sandbox);
const formattedDates = JSON.parse(JSON.stringify(sandbox.result));
assert.equal(formattedDates[0], '—', 'missing operation dates must render as a dash without throwing');
assert.equal(formattedDates[1], 'not-a-date', 'malformed dates must fall back to their original text without throwing');
assert.equal(formattedDates[2], '۳۰ آذر ۱۴۰۵', 'valid Jalali dates must retain Persian formatting');
console.log('Invalid operation-history date regression tests passed:', formattedDates);




const layoutStart = html.lastIndexOf('<style id="arya-final-form-layout-and-date-controls">');
const layoutEnd = html.indexOf('</style>', layoutStart);
assert.ok(layoutStart >= 0 && layoutEnd > layoutStart, 'final responsive form layout override must exist');
const finalLayout = html.slice(layoutStart, layoutEnd);
assert.ok(finalLayout.includes('grid-template-columns:repeat(4,minmax(0,1fr))!important'), 'desktop forms must use four columns');
assert.ok(finalLayout.includes('@media(min-width:761px) and (max-width:1100px)') && finalLayout.includes('grid-template-columns:repeat(3,minmax(0,1fr))!important'), 'medium forms must use three columns');
assert.ok(finalLayout.includes('@media(max-width:760px)') && finalLayout.includes('grid-template-columns:minmax(0,1fr)!important'), 'mobile forms must use one column');
assert.ok(finalLayout.includes('.date-control>.date-open-btn') && finalLayout.includes('right:5px!important'), 'calendar button must be inside the date control on the right');
assert.ok(finalLayout.includes('.date-control>.control-clear-button') && finalLayout.includes('left:5px!important'), 'clear button must be inside the date control on the left');

const programPath = new URL('../src/IRP.Api/Program.cs', import.meta.url);
const program = readFileSync(programPath, 'utf8');
const dashboardApiStart = program.indexOf('api.MapGet("/reports/dashboard"');
const dashboardApiEnd = program.indexOf('\n});', dashboardApiStart);
assert.ok(dashboardApiStart >= 0 && dashboardApiEnd > dashboardApiStart, 'dashboard API endpoint was not found');
const dashboardApi = program.slice(dashboardApiStart, dashboardApiEnd);
assert.ok(dashboardApi.includes('int? contractorId'), 'dashboard API must accept the contractor filter');
assert.ok(dashboardApi.includes('x.Pella == pella'), 'dashboard API must filter stored weight operations by their own pella value');
assert.ok(dashboardApi.includes('contractorCodes.Contains(x.DeviceCode)') && dashboardApi.includes('contractorCodes.Contains(x.LoadingDeviceCode)'), 'dashboard API must apply contractor filtering to carrier and loading devices');
assert.ok(dashboardApi.includes('filterAuxiliaryByWeightDimensions') && dashboardApi.includes('dimensionDeviceCodes.Contains(x.DeviceCode)'), 'category and pella filters must also constrain hours and fuel charts');
assert.ok(dashboardApi.includes('x.LoadingDeviceCode==deviceCode'), 'device filter must include loading-device operations');
assert.ok(program.includes('DashboardPreferencesJson') && program.includes('/dashboard/preferences'), 'chart preferences must be persisted per account');
assert.ok(program.includes('scope = "preview"') && program.includes('db.CompanySettings.AsNoTracking().Where(x => x.Id == 1).Select(x => x.DashboardPreferencesJson)'), 'preview-mode chart preferences must also persist on the server');
assert.ok(html.includes('aryaChartPalette') && html.includes('aryaChartHeight') && html.includes('aryaChartSort'), 'chart customization must expose palette, height and sort settings');
assert.ok(html.includes('loadDashboardChartPreferences()') && html.includes('preferencesJson:JSON.stringify(dashboardChartPreferences)'), 'chart preferences must load from and save to the signed-in profile');
assert.ok(!dashboardApi.includes('RawScaleRecords'), 'dashboard pella filtering must not depend on unrelated raw-scale imports');
assert.ok(html.includes('dashboardRenderSequence') && html.includes('requestVersion!==dashboardRenderSequence'), 'older dashboard responses must not overwrite newer results');
assert.ok(html.includes("if(value&&value!=='__all__')q.set(key,value)"), 'dashboard must omit the all-option sentinel from API query parameters');
assert.ok(html.includes('initDashboardFilters(true,selectedYear,selectedMonth)'), 'dashboard period refresh must preserve selected filters');

const bootStart = html.indexOf('async function boot()');
const bootEnd = html.indexOf("$('selfPasswordForm')", bootStart);
assert.ok(bootStart >= 0 && bootEnd > bootStart, 'application boot function was not found');
const bootFunction = html.slice(bootStart, bootEnd);
assert.ok(bootFunction.indexOf('initDashboardFilters();') >= 0 && bootFunction.indexOf('initDashboardFilters();') < bootFunction.indexOf('await ensureServerReady();'), 'dashboard filters must be initialized before slow startup API requests');
assert.ok(bootFunction.includes('initDashboardFilters(true)'), 'dashboard filters must be refreshed after available periods are loaded');

console.log('Dashboard refresh and filter regression tests passed.');


const timeInputs = [...html.matchAll(/<input\b[^>]*data-time-entry="true"[^>]*>/g)].map(match => match[0]);
assert.equal(timeInputs.length, 3, 'all operation time fields must be present');
assert.ok(timeInputs.every(input => /\btype="time"/.test(input)), 'operation time fields must use the native Windows/browser time input');
assert.ok(html.includes("if(!control||control.type==='time'||control.dataset.timePickerReady"), 'native time inputs must not receive the custom picker overlay');
assert.ok(html.includes("function applyTimeFormatPreference()") && html.includes("getTimeFormat()==='12'?'en-US':'en-GB'"), 'native time inputs must honor the saved 12/24-hour preference through their locale');
assert.ok(html.includes("$('settingTimeFormat').addEventListener('change',()=>{localStorage.setItem(ARYA_TIME_FORMAT_KEY") && html.includes('applyTimeFormatPreference();toast('), 'changing the time preference must refresh native time controls');
const timeParserStart = html.indexOf('function normalizeTimeDigits(value){');
const timeParserEnd = html.indexOf('\nfunction formatTimeEntry', timeParserStart);
assert.ok(timeParserStart >= 0 && timeParserEnd > timeParserStart, 'native time parser functions must exist');
vm.runInContext(`
${html.slice(timeParserStart, timeParserEnd)}
result = [parseTimeEntry('08:30'), parseTimeEntry('۰۰:۰۰')];
try { parseTimeEntry('25:00'); result.push('invalid-time-accepted'); } catch { result.push('invalid-time-rejected'); }
`, sandbox);
assert.deepEqual(JSON.parse(JSON.stringify(sandbox.result)), ['08:30:00', '00:00:00', 'invalid-time-rejected'], 'native time values must parse correctly, including midnight');

const numericHelperStart = html.indexOf('function adjustNumericValue(');
const numericHelperEnd = html.indexOf('\nfunction attachNumberControl', numericHelperStart);
assert.ok(numericHelperStart >= 0 && numericHelperEnd > numericHelperStart, 'integer numeric step helper must exist');
vm.runInContext(`
${html.slice(numericHelperStart, numericHelperEnd)}
result = [adjustNumericValue('12.75', 1), adjustNumericValue('12.75', -1), adjustNumericValue('', 1), adjustNumericValue('99', 1, 0, 99)];
`, sandbox);
assert.deepEqual(JSON.parse(JSON.stringify(sandbox.result)), [13.75, 11.75, 1, 99], 'numeric arrows must move by exactly one whole unit while preserving decimals and respecting bounds');
assert.ok(html.includes('up.addEventListener(\'click\',()=>bump(1))') && html.includes('down.addEventListener(\'click\',()=>bump(-1))'), 'numeric arrows must use the whole-unit stepper');
assert.ok(html.includes('function updateClearButton(control,button){const has=Boolean(String(control.value||\'\').trim());button.disabled=!has'), 'clear buttons must be disabled until their control has a value');
assert.ok(html.includes('clear.disabled=!has'), 'numeric clear button must be disabled when empty');

const universalControlStyleStart = html.lastIndexOf('<style id="arya-universal-control-contract-v2">');
const universalControlStyleEnd = html.indexOf('</style>', universalControlStyleStart);
assert.ok(universalControlStyleStart >= 0 && universalControlStyleEnd > universalControlStyleStart, 'one final universal control style contract must exist');
const universalControlStyle = html.slice(universalControlStyleStart, universalControlStyleEnd);
assert.ok(universalControlStyle.includes('border-radius:var(--arya-action-radius)!important'), 'all clear/calendar action buttons must use the same rounded-square style');
assert.ok(universalControlStyle.includes('border-radius:0!important'), 'numeric up/down buttons must remain square-cornered');
assert.ok(universalControlStyle.includes('align-items:center!important;justify-content:center!important'), 'numeric up/down buttons must be centered inside their stepper');
assert.ok(html.includes('class AryaInputControl') && html.includes('static enhanceTree(root=document)'), 'the shared control enhancer must apply to all form fields');
console.log('Universal input control regression tests passed.');
