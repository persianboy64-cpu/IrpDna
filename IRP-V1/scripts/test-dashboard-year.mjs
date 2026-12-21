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
