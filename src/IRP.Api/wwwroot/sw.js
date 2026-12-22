const CACHE_NAME = 'arya-shell-v14';
const API_CACHE = 'arya-api-v11';
const DB_NAME = 'arya-offline-queue';
const DB_VERSION = 2;
let activeToken = '';
let activeUserId = '';

function userIdFromToken(token) {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')));
    return String(payload.nameid || payload.sub || payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'] || '');
  } catch { return ''; }
}

const APP_SHELL = ['/', '/index.html', '/manifest.webmanifest', '/icons/arya-192.svg', '/icons/arya-512.svg'];

async function cacheApplicationShell() {
  const cache = await caches.open(CACHE_NAME);
  await cache.addAll(APP_SHELL);
  try {
    const response = await fetch('/fonts/manifest.json', { cache: 'no-store' });
    if (response.ok) {
      const assets = await response.json();
      await Promise.allSettled((Array.isArray(assets) ? assets : []).map(path => cache.add(path)));
    }
  } catch {}
}

self.addEventListener('install', event => {
  event.waitUntil(cacheApplicationShell().then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => {
  event.waitUntil(caches.keys()
    .then(keys => Promise.all(keys.filter(key => ![CACHE_NAME, API_CACHE].includes(key)).map(key => caches.delete(key))))
    .then(() => self.clients.claim()));
});

function openQueueDb() {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, DB_VERSION);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains('queue')) {
        const store = db.createObjectStore('queue', { keyPath: 'id' });
        store.createIndex('createdAt', 'createdAt');
      }
      if (!db.objectStoreNames.contains('failed')) {
        const store = db.createObjectStore('failed', { keyPath: 'id' });
        store.createIndex('failedAt', 'failedAt');
      }
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

async function queuePut(item) {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction('queue', 'readwrite');
    tx.objectStore('queue').put(item);
    tx.oncomplete = () => { db.close(); resolve(); };
    tx.onerror = () => { db.close(); reject(tx.error); };
  });
}

async function queueAll() {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction('queue', 'readonly');
    const request = tx.objectStore('queue').getAll();
    request.onsuccess = () => { db.close(); resolve(request.result || []); };
    request.onerror = () => { db.close(); reject(request.error); };
  });
}

async function queueUpdate(item) {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction('queue', 'readwrite');
    tx.objectStore('queue').put(item);
    tx.oncomplete = () => { db.close(); resolve(); };
    tx.onerror = () => { db.close(); reject(tx.error); };
  });
}

async function failedAll() {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction('failed', 'readonly');
    const request = tx.objectStore('failed').getAll();
    request.onsuccess = () => { db.close(); resolve(request.result || []); };
    request.onerror = () => { db.close(); reject(request.error); };
  });
}

async function moveToFailed(item, status, responseText) {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(['queue', 'failed'], 'readwrite');
    tx.objectStore('failed').put({
      ...item,
      failedAt: Date.now(),
      lastStatus: status,
      lastError: String(responseText || '').slice(0, 2000)
    });
    tx.objectStore('queue').delete(item.id);
    tx.oncomplete = () => { db.close(); resolve(); };
    tx.onerror = () => { db.close(); reject(tx.error); };
  });
}

async function retryFailedQueue() {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(['queue', 'failed'], 'readwrite');
    const queue = tx.objectStore('queue');
    const failed = tx.objectStore('failed');
    const request = failed.getAll();
    let moved = 0;
    request.onsuccess = () => {
      for (const item of request.result || []) {
        const { failedAt, lastStatus, lastError, ...queued } = item;
        queue.put({ ...queued, createdAt: Date.now(), attempts: 0 });
        failed.delete(item.id);
        moved++;
      }
    };
    tx.oncomplete = () => { db.close(); resolve(moved); };
    tx.onerror = () => { db.close(); reject(tx.error); };
  });
}

async function queueDelete(id) {
  const db = await openQueueDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction('queue', 'readwrite');
    tx.objectStore('queue').delete(id);
    tx.oncomplete = () => { db.close(); resolve(); };
    tx.onerror = () => { db.close(); reject(tx.error); };
  });
}

async function notifyClients(message) {
  const clients = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
  for (const client of clients) client.postMessage(message);
}

async function userCacheKey(request) {
  const url = new URL(request.url);
  const authorization = request.headers.get('Authorization') || '';
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(authorization));
  const fingerprint = [...new Uint8Array(digest)].slice(0, 12).map(x => x.toString(16).padStart(2, '0')).join('');
  url.searchParams.set('__arya_user', fingerprint);
  return new Request(url.toString(), { method: 'GET' });
}

async function handleApiRead(request) {
  const key = await userCacheKey(request);
  try {
    const response = await fetch(request.clone());
    if (response.ok) {
      const cache = await caches.open(API_CACHE);
      await cache.put(key, response.clone());
      return response;
    }
    if (![502, 503, 504].includes(response.status)) return response;
    const cached = await caches.match(key);
    return cached || response;
  } catch {
    const cached = await caches.match(key);
    if (cached) return cached;
    return new Response(JSON.stringify({ message: 'این اطلاعات هنوز روی این دستگاه ذخیره نشده است. پس از اتصال، یک‌بار صفحه را بازخوانی کنید.' }), {
      status: 503,
      headers: { 'Content-Type': 'application/json; charset=utf-8' }
    });
  }
}

async function handleApiWrite(request) {
  try {
    const response = await fetch(request.clone());
    if (![502, 503, 504].includes(response.status)) return response;
  } catch {}
  {
    const url = new URL(request.url);
    const contentType = request.headers.get('Content-Type') || '';
    const excluded = url.pathname.includes('/auth/login')
      || url.pathname.includes('/auth/change-password')
      || url.pathname.includes('/admin/')
      || url.pathname.includes('/import/')
      || contentType.includes('multipart/form-data');
    if (excluded) {
      return new Response(JSON.stringify({ message: 'این عملیات در حالت آفلاین قابل انجام نیست.' }), {
        status: 503,
        headers: { 'Content-Type': 'application/json; charset=utf-8' }
      });
    }

    const id = crypto.randomUUID();
    const body = await request.clone().arrayBuffer();
    const headers = {};
    for (const [name, value] of request.headers.entries()) {
      if (!['content-length', 'authorization'].includes(name.toLowerCase())) headers[name] = value;
    }
    const ownerId = userIdFromToken((request.headers.get('Authorization') || '').replace(/^Bearer\s+/i, ''));
    if (!ownerId) {
      return new Response(JSON.stringify({ message: 'نشست کاربری معتبر نیست؛ دوباره وارد شوید.' }), {
        status: 401,
        headers: { 'Content-Type': 'application/json; charset=utf-8' }
      });
    }
    await queuePut({ id, url: request.url, method: request.method, headers, body, userId: ownerId, createdAt: Date.now(), attempts: 0 });
    try { await self.registration.sync.register('arya-offline-sync'); } catch {}
    await notifyClients({ type: 'OFFLINE_QUEUED', id });
    return new Response(JSON.stringify({
      queued: true,
      queueId: id,
      message: 'عملیات در دستگاه ذخیره شد و پس از اتصال دوباره ارسال می‌شود.'
    }), { status: 200, headers: { 'Content-Type': 'application/json; charset=utf-8' } });
  }
}

async function flushQueue() {
  const items = (await queueAll()).sort((a, b) => a.createdAt - b.createdAt);
  let completed = 0;
  let rejected = 0;
  let deferred = 0;
  for (const item of items) {
    if (!activeToken || !activeUserId || item.userId !== activeUserId) break;
    const headers = new Headers(item.headers || {});
    headers.set('Authorization', 'Bearer ' + activeToken);
    try {
      const response = await fetch(item.url, {
        method: item.method,
        headers,
        body: item.method === 'DELETE' ? undefined : item.body
      });
      if (response.ok) {
        await queueDelete(item.id);
        completed++;
        continue;
      }
      if (response.status === 401) {
        deferred++;
        break;
      }
      if (response.status === 408 || response.status === 429 || response.status >= 500) {
        await queueUpdate({ ...item, attempts: (item.attempts || 0) + 1, lastAttemptAt: Date.now() });
        deferred++;
        break;
      }
      const responseText = await response.clone().text().catch(() => '');
      await moveToFailed(item, response.status, responseText);
      rejected++;
      await notifyClients({
        type: 'OFFLINE_SYNC_REJECTED',
        id: item.id,
        status: response.status,
        message: 'عملیات در سرور پذیرفته نشد؛ برای جلوگیری از حذف اطلاعات در فهرست خطاها نگهداری شد.'
      });
    } catch {
      await queueUpdate({ ...item, attempts: (item.attempts || 0) + 1, lastAttemptAt: Date.now() });
      deferred++;
      break;
    }
  }
  await notifyClients({
    type: 'OFFLINE_SYNC_FINISHED',
    completed,
    rejected,
    deferred,
    remaining: (await queueAll()).length,
    failed: (await failedAll()).length
  });
}

self.addEventListener('sync', event => {
  if (event.tag === 'arya-offline-sync') event.waitUntil(flushQueue());
});

self.addEventListener('message', event => {
  const data = event.data || {};
  if (data.type === 'AUTH_TOKEN') {
    activeToken = data.token || '';
    activeUserId = userIdFromToken(activeToken);
    if (activeToken && activeUserId) event.waitUntil(flushQueue());
  }
  if (data.type === 'FLUSH_QUEUE') event.waitUntil(flushQueue());
  if (data.type === 'RETRY_FAILED_QUEUE') {
    event.waitUntil((async () => {
      const moved = await retryFailedQueue();
      await notifyClients({ type: 'OFFLINE_FAILED_REQUEUED', moved });
      await flushQueue();
    })());
  }
  if (data.type === 'GET_QUEUE_STATUS') {
    event.waitUntil((async () => {
      const queued = await queueAll();
      const failed = await failedAll();
      const status = {
        type: 'OFFLINE_QUEUE_STATUS',
        queued: queued.length,
        failed: failed.length,
        failedItems: failed.map(item => ({
          id: item.id, method: item.method, url: item.url,
          failedAt: item.failedAt, status: item.lastStatus, message: item.lastError
        }))
      };
      event.ports?.[0]?.postMessage(status);
      event.source?.postMessage(status);
    })());
  }
  if (data.type === 'CLEAR_USER_CACHE') {
    activeToken = '';
    activeUserId = '';
    event.waitUntil(Promise.all([caches.delete(API_CACHE), notifyClients({ type: 'USER_CACHE_CLEARED' })]));
  }
});

self.addEventListener('fetch', event => {
  const request = event.request;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  if (request.method === 'GET' && url.pathname.startsWith('/api/')) {
    if (url.pathname.startsWith('/api/auth/') || url.pathname.startsWith('/api/admin/')) return;
    event.respondWith(handleApiRead(request));
    return;
  }
  if (url.pathname.startsWith('/api/') && ['POST', 'PUT', 'PATCH', 'DELETE'].includes(request.method)) {
    event.respondWith(handleApiWrite(request));
    return;
  }
  if (request.method !== 'GET') return;
  if (request.mode === 'navigate') {
    event.respondWith(fetch(request).then(async response => {
      if (response.ok) {
        caches.open(CACHE_NAME).then(cache => cache.put('/', response.clone()));
        return response;
      }
      if (response.status < 500) return response;
      return (await caches.match('/')) || response;
    }).catch(async () => (await caches.match('/')) || Response.error()));
    return;
  }
  event.respondWith(caches.match(request).then(cached => cached || fetch(request)));
});
