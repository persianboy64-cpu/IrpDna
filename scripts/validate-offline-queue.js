const fs = require('node:fs');
const assert = require('node:assert/strict');

const path = process.argv[2] || 'IRP-V1/src/IRP.Api/wwwroot/sw.js';
const source = fs.readFileSync(path, 'utf8');

assert.match(source, /const DB_VERSION = 2;/, 'queue schema must be upgraded');
assert.match(source, /createObjectStore\('failed'/, 'failed operations must have a durable store');
assert.match(source, /async function moveToFailed\(item, status, responseText\)/, 'permanent server rejections must be retained');
assert.match(source, /response\.status === 401/, 'expired sessions must pause queue flushing');
assert.match(source, /response\.status === 408 \|\| response\.status === 429 \|\| response\.status >= 500/, 'transient server failures must remain queued');
assert.match(source, /async function retryFailedQueue\(\)/, 'failed operations must be retryable');
assert.match(source, /data\.type === 'GET_QUEUE_STATUS'/, 'queue status must be inspectable by the app');
assert.match(source, /data\.type === 'RETRY_FAILED_QUEUE'/, 'app must be able to request retry');
assert.match(source, /failedItems: failed\.map/, 'failed operation details must be reported');
assert.doesNotMatch(source, /response\.status >= 400 && response\.status < 500 && response\.status !== 401/, 'do not silently delete all 4xx responses');

console.log('Offline queue safety contract passed.');
