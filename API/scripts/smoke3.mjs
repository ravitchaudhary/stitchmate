// Notifications smoke test: inbox events, privacy of content, read state, isolation, device tokens, preferences.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
// The customer pays before a field person is assigned: record the deposit at the counter first.
async function payFirst(orderId, token) {
  const h = { 'Content-Type': 'application/json', Authorization: 'Bearer ' + token };
  const o = await (await fetch(BASE + `/orders/${orderId}`, { headers: h })).json();
  if (o?.summary?.status !== 'AwaitingConfirmation') return;
  await fetch(BASE + `/orders/${orderId}/pay`, { method: 'POST', headers: h, body: JSON.stringify({ amount: o.depositAmount, method: 'Cash', idempotencyKey: 'pre-' + orderId }) });
}
async function call(method, path, body, token) {
  if (method === 'POST' && path === '/admin/visits/assign' && body?.orderId && token) await payFirst(body.orderId, token);
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const sleep = ms => new Promise(r => setTimeout(r, ms));
const inbox = async t => (await call('GET', '/notifications?pageSize=100', null, t)).data.items;
// Notifications are delivered asynchronously by a background dispatcher, so poll briefly.
const waitFor = async (t, title) => { for (let i = 0; i < 25; i++) { const n = (await inbox(t)).find(x => x.title === title); if (n) return n; await sleep(300); } return null; };

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);

// --- workflow that should generate notifications
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const order = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data;
const orderId = order.summary.id;
const t1 = tailor && (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const start = new Date(Date.now() + 86400000 * (400 + Math.floor(Math.random() * 300))); start.setUTCHours(9, 0, 0, 0);
const assign = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, scheduledStartUtc: start, scheduledEndUtc: new Date(start.getTime() + 3600000) }, manager);
ok(assign.status === 200, 'visit assigned');
const visitId = assign.data.id;

const tn = await waitFor(tailor, 'New visit assigned');
ok(tn && tn.type === 'VisitAssigned' && !tn.isRead, 'tailor receives "visit assigned" in the inbox');
ok(JSON.parse(tn.dataJson).visitId === visitId, 'notification carries a deep-link id (visitId)');
const cn = await waitFor(cust, 'Tailor visit scheduled');
ok(cn && /IST/.test(cn.body), 'customer is told when the tailor will visit (IST)');

await call('POST', `/visits/${visitId}/status`, { status: 'Accepted' }, tailor);
await call('POST', `/visits/${visitId}/status`, { status: 'EnRoute' }, tailor);
ok(!!(await waitFor(cust, 'Your tailor is on the way')), 'customer notified when tailor is en route');
await call('POST', `/visits/${visitId}/arrive`, null, tailor);
ok(!!(await waitFor(cust, 'Your tailor has arrived')), 'customer notified when tailor arrives');
await call('POST', `/visits/${visitId}/start`, null, tailor);
const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
await call('POST', `/visits/${visitId}/measurements/verify`, { orderItemId: itemId, fields: [] }, tailor);
ok(!!(await waitFor(cust, 'Measurements verified')), 'customer notified when measurements are verified');
await call('POST', `/visits/${visitId}/submit`, { report: 'ok' }, tailor);
await call('GET', `/orders/${orderId}`, null, manager);
ok(!!(await waitFor(cust, 'Your order amount is ready')), 'customer notified when the amount is ready');

// --- privacy: nothing sensitive in any notification text
const all = [...await inbox(cust), ...await inbox(tailor)];
ok(all.every(n => !/₹|\bINR\b|\b\d+(\.\d+)?\s?(in|cm|inches)\b/i.test(n.title + ' ' + n.body)), 'no money or measurement values appear in notification text');

// --- read state
const unread0 = (await call('GET', '/notifications/unread-count', null, cust)).data.count;
ok(unread0 >= 5, `unread count reflects inbox (${unread0})`);
ok((await call('POST', `/notifications/${cn.id}/read`, null, cust)).status === 204, 'mark one as read');
ok((await call('GET', '/notifications/unread-count', null, cust)).data.count === unread0 - 1, 'unread count decremented');
ok((await call('POST', `/notifications/${cn.id}/read`, null, tailor)).status === 404, "another user cannot touch someone else's notification");
ok((await call('POST', '/notifications/read-all', null, cust)).status === 204 && (await call('GET', '/notifications/unread-count', null, cust)).data.count === 0, 'mark all as read');
ok((await inbox(tailor)).every(n => n.id !== cn.id), 'inboxes are per user');

// --- manager gets alerted when a visit fails
const o2 = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary.id;
const s2 = new Date(start.getTime() + 86400000 * 3);
const v2 = (await call('POST', '/admin/visits/assign', { orderId: o2, assistantTailorId: t1.id, scheduledStartUtc: s2, scheduledEndUtc: new Date(s2.getTime() + 3600000) }, manager)).data.id;
await call('POST', `/visits/${v2}/status`, { status: 'Failed', note: 'Customer not home' }, tailor);
ok(!!(await waitFor(admin, 'Visit could not be completed')), 'admin/managers are alerted when a visit fails');

// --- preferences: disabling push/SMS never removes the inbox entry
ok((await call('PUT', '/notifications/preferences', { pushEnabled: false, smsEnabled: false }, cust)).status === 200, 'preferences updated');
const totalOf = async t => (await call('GET', '/notifications?pageSize=5', null, t)).data.total; // the page is capped at 100 items, the total is not
const before = await totalOf(cust);
await call('POST', `/orders/${o2}/cancel`, { reason: 'test' }, manager);
let after = before; for (let i = 0; i < 25 && after === before; i++) { await sleep(300); after = await totalOf(cust) }
ok(after === before + 1, 'inbox still receives notifications when push/SMS are off');
await call('PUT', '/notifications/preferences', { pushEnabled: true, smsEnabled: true }, cust);

// --- device tokens (registered last so the run never calls the push provider)
const tok = 'ExponentPushToken[abcdefghijklmnopqrstuv]';
ok((await call('POST', '/notifications/devices', { token: 'not-a-token', platform: 'android', app: 'customer' }, cust)).status === 400, 'invalid push token rejected');
ok((await call('POST', '/notifications/devices', { token: tok, platform: 'android', app: 'customer' }, cust)).status === 204, 'device token registered');
ok((await call('POST', '/notifications/devices', { token: tok, platform: 'android', app: 'customer' }, cust)).status === 204, 'registering twice is idempotent');
ok((await call('POST', '/notifications/devices/unregister', { token: tok }, cust)).status === 204, 'device token unregistered (sign-out)');
ok((await call('POST', '/notifications/devices', { token: tok, platform: 'android', app: 'customer' }, cust)).status === 204, 'token can be registered again after unregistering');
await call('POST', '/notifications/devices/unregister', { token: tok }, cust);
console.log(`\nAll ${passed} checks passed.`);
