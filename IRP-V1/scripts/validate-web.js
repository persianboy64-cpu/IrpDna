const fs = require('node:fs');
const assert = require('node:assert/strict');

const htmlPath = process.argv[2];
if (!htmlPath) throw new Error('Pass the path to index.html.');
const html = fs.readFileSync(htmlPath, 'utf8');
const scripts = [...html.matchAll(/<script\\b[^>]*>([\\s\\S]*?)<\\/script>/gi)];
assert.ok(scripts.length > 0, 'No inline JavaScript found in index.html.');

const clientCode = scripts.map(match => match[1]).join('\\n');
new Function(clientCode);

assert.match(clientCode, /function fetchWithTimeout\\s*\\(/, 'API requests must use a timeout helper.');
assert.match(clientCode, /fetchWithTimeout\\([^;]*15000\\)/s, 'Login must have a bounded timeout.');
assert.match(clientCode, /void boot\\(\\)/, 'Dashboard loading must be detached from login completion.');

const loginStart = clientCode.indexOf('async function login()');
const logoutStart = clientCode.indexOf('function logout()', loginStart);
assert.ok(loginStart >= 0 && logoutStart > loginStart, 'Could not isolate login() for regression checks.');
const loginCode = clientCode.slice(loginStart, logoutStart);
assert.doesNotMatch(loginCode, /await\\s+boot\\s*\\(/, 'Login must not wait for dashboard loading.');

console.log('Web client syntax and login regression checks passed.');
