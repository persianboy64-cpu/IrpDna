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


const layoutStart = html.lastIndexOf('<style id="arya-final-form-layout-and-date-controls">');
const layoutEnd = html.indexOf('</style>', layoutStart);
assert.ok(layoutStart >= 0 && layoutEnd > layoutStart, 'final responsive form layout override must exist');
const finalLayout = html.slice(layoutStart, layoutEnd);
assert.ok(finalLayout.includes('grid-template-columns:repeat(4,minmax(0,1fr))!important'), 'desktop forms must use four columns');
assert.ok(finalLayout.includes('@media(min-width:761px) and (max-width:1100px)') && finalLayout.includes('grid-template-columns:repeat(3,minmax(0,1fr))!important'), 'medium forms must use three columns');
assert.ok(finalLayout.includes('@media(max-width:760px)') && finalLayout.includes('grid-template-columns:minmax(0,1fr)!important'), 'mobile forms must use one column');
assert.ok(finalLayout.includes('.date-control>.date-open-btn') && finalLayout.includes('right:5px!important'), 'calendar button must be inside the date control on the right');
assert.ok(finalLayout.includes('.date-control>.control-clear-button') && finalLayout.includes('left:5px!important'), 'clear button must be inside the date control on the left');
