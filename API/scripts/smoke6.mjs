// Offline-sync backend contract: idempotent replay, conflict codes, capture timestamps, offline pack.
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
async function call(method, path, body, token, headers = {}) {
  if (method === 'POST' && path === '/admin/visits/assign' && body?.orderId && token) await payFirst(body.orderId, token);
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}), ...headers }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data, replay: r.headers.get('idempotent-replay') === 'true' };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const sleep = ms => new Promise(r => setTimeout(r, ms));
const uid = () => crypto.randomUUID();

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
// A fresh tailor per run (the offline pack returns a tailor's earliest open visits, so reusing one account lets old leftovers crowd it out).
const stamp = Date.now();
const freshEmail = `pack.${stamp}@stitchmate.com`;
const freshStaff = (await call('POST', '/admin/staff', { fullName: `Pack Test Tailor ${stamp}`, email: freshEmail, phone: '+91 9000000078', password: 'Pack-Test-Pass-123', role: 'AssistantTailor' }, admin)).data;
const tailor = await login(freshEmail, 'Pack-Test-Pass-123', true);
const tailor2 = await login('tailor2@stitchmate.com', 'Tailor@123', true);

const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
let lastSub = sub;
const submitMeasurements = async () => (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const mkOrder = async () => (lastSub = await submitMeasurements(), (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: lastSub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary.id);
const t1 = { id: freshStaff.id };
let dayOffset = 1100 + Math.floor(Math.random() * 500);
const assign = async orderId => { const s = new Date(Date.now() + 86400000 * dayOffset++); s.setUTCHours(9, 0, 0, 0); return (await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager)).data.id; };

const orderA = await mkOrder(); const subA = lastSub; const visitA = await assign(orderA);

// ---- offline pack
const pack = await call('GET', '/assistant-tailor/offline-pack', null, tailor);
const inPack = pack.data.visits.find(v => v.summary.id === visitA);
ok(pack.status === 200 && Math.abs(Date.parse(pack.data.serverTimeUtc) - Date.now()) < 60000, 'offline pack returns server time for clock-skew detection');
ok(inPack && inPack.items[0].measurements.values.length === 6 && inPack.items[0].guide.length === 6 && inPack.customerPhone, 'pack contains customer, measurements and guides for each open visit');
ok((await call('GET', '/assistant-tailor/offline-pack', null, tailor2)).data.visits.every(v => v.summary.id !== visitA), "pack never includes another tailor's visits");
ok((await call('GET', '/assistant-tailor/offline-pack', null, cust)).status === 403, 'customers cannot download an offline pack');

// ---- idempotent replay of a status change
const k1 = uid();
ok((await call('POST', `/visits/${visitA}/status`, { status: 'Accepted' }, tailor, { 'Idempotency-Key': k1 })).status === 204, 'status change with an idempotency key succeeds');
const rep1 = await call('POST', `/visits/${visitA}/status`, { status: 'Accepted' }, tailor, { 'Idempotency-Key': k1 });
ok(rep1.status === 204 && rep1.replay, 'retrying the same key replays the stored result');
ok((await call('POST', `/visits/${visitA}/status`, { status: 'EnRoute' }, tailor, { 'Idempotency-Key': k1 })).status === 422, 'reusing a key for a different action is rejected');
ok((await call('POST', `/visits/${visitA}/status`, { status: 'Accepted' }, tailor)).status === 204, 'a repeated status change without a key is a harmless no-op');
const inv = await call('POST', `/visits/${visitA}/status`, { status: 'Assigned' }, tailor);
ok(inv.status === 409 && inv.data.code === 'INVALID_TRANSITION', 'invalid transition is a 409 with a machine-readable code');
const na = await call('POST', `/visits/${visitA}/status`, { status: 'EnRoute' }, tailor2);
ok(na.status === 403 && na.data.code === 'NOT_ASSIGNED', 'unassigned visit returns code NOT_ASSIGNED (so the app can drop it)');

// ---- late events: capture time honoured, customer not told "arrived" hours later
await call('POST', `/visits/${visitA}/status`, { status: 'EnRoute', occurredAtUtc: new Date().toISOString() }, tailor, { 'Idempotency-Key': uid() });
const countArrived = async () => (await call('GET', '/notifications?pageSize=100', null, cust)).data.items.filter(n => n.title === 'Your tailor has arrived').length;
const arrivedBefore = await countArrived();
const twoHoursAgo = new Date(Date.now() - 2 * 3600000).toISOString();
ok((await call('POST', `/visits/${visitA}/status`, { status: 'Arrived', occurredAtUtc: twoHoursAgo }, tailor, { 'Idempotency-Key': uid() })).status === 204, 'a late-synced arrival is accepted with its original capture time');
await call('POST', `/visits/${visitA}/status`, { status: 'InProgress' }, tailor, { 'Idempotency-Key': uid() });
await sleep(2500);
const titles = (await call('GET', '/notifications?pageSize=100', null, cust)).data.items.map(n => n.title + '|' + n.body);
ok(titles.some(t => t.startsWith('Your tailor is on the way')), 'a fresh "en route" event still notifies the customer');
const arrivedNotes = (await countArrived()) - arrivedBefore;

// ---- measurement verify: base-version conflict, replay, capture time
const itemId = (await call('GET', `/visits/${visitA}`, null, tailor)).data.items[0].orderItemId;
const baseVersion = inPack.items[0].measurements.id;
const bogus = await call('POST', `/visits/${visitA}/measurements/verify`, { orderItemId: itemId, fields: [], baseVersionId: uid() }, tailor, { 'Idempotency-Key': uid() });
ok(bogus.status === 409 && bogus.data.code === 'MEASUREMENTS_CHANGED' && bogus.data.currentVersionId === baseVersion, 'verify against a stale base version is rejected with MEASUREMENTS_CHANGED and the current version id');
const kv = uid();
const captured = new Date(Date.now() - 90 * 60000);
const ver = await call('POST', `/visits/${visitA}/measurements/verify`, { orderItemId: itemId, baseVersionId: baseVersion, capturedAtUtc: captured.toISOString(), fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured offline' }] }, tailor, { 'Idempotency-Key': kv });
ok(ver.status === 200 && ver.data.versionNumber === subA.versionNumber + 1, 'verify with the correct base version succeeds');
ok(Math.abs(Date.parse(ver.data.createdAtUtc + 'Z') - captured.getTime()) < 5000 || Math.abs(Date.parse(ver.data.createdAtUtc) - captured.getTime()) < 5000, 'the version is stamped with the capture time (not the sync time)');
const verReplay = await call('POST', `/visits/${visitA}/measurements/verify`, { orderItemId: itemId, baseVersionId: baseVersion, capturedAtUtc: captured.toISOString(), fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured offline' }] }, tailor, { 'Idempotency-Key': kv });
ok(verReplay.status === 200 && verReplay.replay && verReplay.data.id === ver.data.id, 'replaying the verify returns the same version');
const hist = (await call('GET', `/measurements/sets/${subA.measurementSetId}/history`, null, admin)).data;
ok(hist.filter(h => h.previousVersionId === baseVersion).length === 1, 'the replay did not create a second version');
const future = await call('GET', `/visits/${visitA}`, null, tailor);
ok(future.status === 200, 'visit detail still readable after verification');

// ---- clamping: future / ancient capture times fall back to server time
const orderB = await mkOrder(); const visitB = await assign(orderB);
for (const s of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${visitB}/status`, { status: s }, tailor);
const itemB = (await call('GET', `/visits/${visitB}`, null, tailor)).data.items[0].orderItemId;
const futureTs = new Date(Date.now() + 5 * 86400000).toISOString();
const vB = await call('POST', `/visits/${visitB}/measurements/verify`, { orderItemId: itemB, capturedAtUtc: futureTs, fields: [] }, tailor);
ok(vB.status === 200 && Date.parse(vB.data.createdAtUtc.endsWith('Z') ? vB.data.createdAtUtc : vB.data.createdAtUtc + 'Z') <= Date.now() + 5000, 'a future capture time (bad device clock) is clamped to server time');

// ---- submit is idempotent
ok((await call('POST', `/visits/${visitB}/submit`, { report: 'done', occurredAtUtc: new Date().toISOString() }, tailor, { 'Idempotency-Key': uid() })).status === 204, 'visit submit succeeds');
ok((await call('POST', `/visits/${visitB}/submit`, { report: 'done again' }, tailor)).status === 204, 'submitting an already-completed visit is a harmless no-op');

// ---- photo upload idempotency
const be16 = n => [(n >> 8) & 255, n & 255];
const sos = Buffer.from([3, 1, 0, 2, 0x11, 3, 0x11, 0, 0x3f, 0]);
const jpeg = Buffer.concat([Buffer.from([0xff, 0xd8, 0xff, 0xda, ...be16(sos.length + 2)]), sos, Buffer.from('PIXELS-offline'), Buffer.from([0xff, 0xd9])]);
const up = async key => { const fd = new FormData(); fd.append('kind', 'MeasurementEvidence'); fd.append('orderId', orderA); fd.append('file', new Blob([jpeg]), 'p.jpg'); const r = await fetch(BASE + '/attachments', { method: 'POST', headers: { Authorization: 'Bearer ' + tailor, 'Idempotency-Key': key }, body: fd }); return { status: r.status, data: await r.json(), replay: r.headers.get('idempotent-replay') === 'true' }; };
const pk = uid(); const p1 = await up(pk); const p2 = await up(pk);
ok(p1.status === 200 && p2.status === 200 && p2.replay && p1.data.id === p2.data.id, 'a retried photo upload returns the same attachment (no duplicate in storage)');
await call('PUT', `/admin/staff/${freshStaff.id}`, { fullName: `Pack Test Tailor ${stamp}`, phone: '+91 9000000078', isActive: false, serviceArea: null }, admin); // tidy up
console.log(`\nAll ${passed} checks passed. (arrived notifications seen by customer: ${arrivedNotes}, expected 0 for a late event)`);
if (arrivedNotes !== 0) { console.error('✗ FAIL: late arrival notified the customer'); process.exit(1); }
