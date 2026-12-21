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

const finalLayout = html.match(/<style id="arya-final-form-layout-and-date-controls">([\\s\\S]*?)<\\/style>/);
assert.ok(finalLayout, 'final responsive form layout override must exist');
assert.match(finalLayout[1], /grid-template-columns:\\s*repeat\\(4,minmax\\(0,1fr)\\)!important/, 'desktop forms must use four columns');
assert.match(finalLayout[1], /max-width:1100px[\\s\\S]*?grid-template-columns:\\s*repeat\\(3,minmax\\(0,1fr)\\)!important/, 'medium forms must use three columns');
assert.match(finalLayout[1], /max-width:760px[\\s\\S]*?grid-template-columns:\\s*minmax\\(0,1fr)!important/, 'mobile forms must use one column');
assert.match(finalLayout[1], /date-control>\\.date-open-btn[\\s\\S]*?right:5px!important/, 'calendar button must be inside the date control on the right');
assert.match(finalLayout[1], /date-control>\\.control-clear-button[\\s\\S]*?left:5px!important/, 'clear button must be inside the date control on the left');
