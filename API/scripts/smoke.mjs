// End-to-end smoke test of the core StitchMate workflow. Usage: node scripts/smoke.mjs [baseUrl]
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

// Online payment through the (mock) gateway: initiate -> hosted checkout simulates success -> server confirms.
const initiate = (id, amount, key, t) => call('POST', `/orders/${id}/payments/initiate`, { amount, idempotencyKey: key }, t);
const payOnline = async (id, amount, key, t) => {
  const i = await initiate(id, amount, key, t); if (i.status !== 200) return i;
  await fetch(BASE + `/payments/${i.data.paymentId}/mock-complete?success=true`, { method: 'POST' });
  return call('GET', `/orders/${id}`, null, t);
};
const login = async (email, pw, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email, password: pw })).data.accessToken;

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const tailor2 = await login('tailor2@stitchmate.com', 'Tailor@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
ok(cust && admin && tailor, 'logins work');

ok((await call('POST', '/auth/login', { email: 'admin@stitchmate.com', password: 'Admin@123' })).status === 401, 'staff cannot log in through customer endpoint');
ok((await call('GET', '/admin/dashboard', null, cust)).status === 403, 'customer blocked from admin API');

const garments = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data;
const shirt = garments.find(g => g.code === 'M-SHIRT');
ok(shirt, 'catalog returns shirt');
const detail = (await call('GET', `/catalog/garments/${shirt.id}`, null, cust)).data;
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const bad = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: [{ code: 'chest', value: 400, unit: 'in' }] }, cust);
ok(bad.status === 400, 'out-of-range / incomplete measurement rejected');
const sub = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust);
ok(sub.status === 200 && sub.data.status === 'VerificationPending', 'customer measurements saved as VerificationPending');
const v1 = sub.data;

const fabrics = (await call('GET', '/catalog/fabrics', null, cust)).data;
const fabric = fabrics.find(f => f.sku === 'COT-WHT-44');
const design = detail.designOptions.find(d => d.name === 'French cuff');
const order = await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: v1.measurementSetId, fabricVariantId: fabric.id, designOptionIds: [design.id], quantity: 2 }] }, cust);
ok(order.status === 200 && order.data.summary.status === 'AwaitingConfirmation', 'order is created awaiting payment (price set at once)');
const orderId = order.data.summary.id;
ok(order.data.isProvisionalPricing === true, 'pricing is flagged provisional before verification');

ok((await initiate(orderId, 100, 'a0', cust)).status === 400, 'below-deposit payment rejected before confirmation');

const tailors = (await call('GET', '/admin/tailors', null, admin)).data;
const t1 = tailors.find(t => t.fullName === 'Ravi Assistant');
const start = new Date(Date.now() + 86400000 * (2 + Math.floor(Math.random() * 300))); start.setUTCHours(10, 0, 0, 0);
const end = new Date(start.getTime() + 3600000);
const assign = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, scheduledStartUtc: start, scheduledEndUtc: end }, manager);
ok(assign.status === 200, 'admin assigns visit');
const visitId = assign.data.id;

ok((await call('GET', `/visits/${visitId}`, null, tailor2)).status === 403, 'other tailor cannot see unassigned visit');
const myVisits = (await call('GET', '/assistant-tailor/assignments', null, tailor)).data;
ok(myVisits.some(v => v.id === visitId), 'assigned tailor sees visit');
const vd = (await call('GET', `/visits/${visitId}`, null, tailor)).data;
ok(vd.items[0].measurements.values.length === 6, 'tailor sees customer-submitted summary');

ok((await call('POST', `/visits/${visitId}/measurements/verify`, { orderItemId: vd.items[0].orderItemId, fields: [] }, tailor)).status === 400, 'cannot verify before arriving');
await call('POST', `/visits/${visitId}/status`, { status: 'Accepted' }, tailor);
ok((await call('POST', `/visits/${visitId}/arrive`, null, tailor)).status === 204, 'tailor arrives');
await call('POST', `/visits/${visitId}/start`, null, tailor);

const noReason = await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: vd.items[0].orderItemId, fields: [{ code: 'chest', value: 41.5, unit: 'in', status: 'Corrected' }] }, tailor);
ok(noReason.status === 400, 'correction without reason rejected');
const corr = await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: vd.items[0].orderItemId, fields: [{ code: 'chest', value: 41.5, unit: 'in', status: 'Corrected', reason: 'Tape-measured, customer gained weight' }] }, tailor);
if (corr.status !== 200) console.log(corr);
ok(corr.status === 200 && corr.data.versionNumber === v1.versionNumber + 1 && corr.data.source === 'AssistantTailorVerified', 'correction creates a new linked version');
const chest = corr.data.values.find(v => v.code === 'chest');
ok(chest.value === 41.5 && chest.originalValue === 40, 'before/after retained on the new version');
const hist = (await call('GET', `/measurements/sets/${v1.measurementSetId}/history`, null, tailor)).data;
const orig = hist.find(h => h.id === v1.id);
ok(orig.values.find(v => v.code === 'chest').value === 40 && orig.status === 'Superseded', 'original customer values untouched');

ok((await call('POST', `/visits/${visitId}/submit`, { report: 'All good' }, tailor)).status === 204, 'visit submitted');
const q = await call('GET', `/orders/${orderId}`, null, manager);
ok(q.status === 200 && q.data.summary.status === 'Confirmed' && q.data.summary.totalAmount > 0, `confirmed before the visit, total ${q.data.summary.totalAmount}`);
ok(q.data.items[0].fabricMeters > 0 && !q.data.isProvisionalPricing, 'final calculation from verified version');

const total = q.data.summary.totalAmount;
const dep0 = q.data.summary.amountPaid; // deposit recorded at the counter before the field person was assigned
ok(dep0 > 0 && dep0 < total, 'the deposit was paid before the visit');
ok((await initiate(orderId, total, 'a2', cust)).status === 400, 'paying more than the balance is rejected');
const pay = await payOnline(orderId, 100, 'a3', cust);
ok(pay.data.summary.status === 'Confirmed' && pay.data.summary.amountPaid === dep0 + 100, 'online part-payment is recorded');
ok((await initiate(orderId, 100, 'a3', cust)).status === 409, 'processed payment key cannot be replayed');
ok((await call('GET', `/orders/${orderId}`, null, cust)).data.summary.amountPaid === dep0 + 100, 'amount paid unchanged by replay');
const dep = dep0 + 100;

const prodUsers = (await call('GET', '/admin/staff', null, admin)).data;
const pt = prodUsers.find(s => s.role === 'ProductionTailor');
const itemId = pay.data.items[0].id;
const task = await call('POST', '/production/tasks', { orderItemId: itemId, productionTailorId: pt.id }, manager);
ok(task.status === 200, 'production task assigned');
for (let i = 0; i < 4; i++) ok((await call('POST', `/production/tasks/${task.data.id}/complete`, null, prod)).status === 204, `production step ${i + 1}`);
ok((await call('POST', `/production/tasks/${task.data.id}/quality`, { passed: false, defectNotes: 'Loose button' }, qc)).status === 204, 'QC fail -> rework');
for (let i = 0; i < 1; i++) await call('POST', `/production/tasks/${task.data.id}/complete`, null, prod);
ok((await call('POST', `/production/tasks/${task.data.id}/quality`, { passed: true }, qc)).status === 204, 'QC pass');
const fin = (await call('GET', `/orders/${orderId}`, null, cust)).data;
ok(fin.summary.status === 'ReadyForCollection', 'order ready for collection');
ok((await call('POST', `/orders/${orderId}/status`, { status: 'Completed' }, manager)).status === 409, 'cannot complete with balance due');
await call('POST', `/orders/${orderId}/pay`, { amount: total - dep, method: 'Cash', idempotencyKey: 'a4' }, manager);
ok((await call('POST', `/orders/${orderId}/status`, { status: 'Completed' }, manager)).data.summary.status === 'Completed', 'order completed after full payment');
const audit = (await call('GET', '/admin/audit-logs?pageSize=5', null, admin)).data;
ok(audit.total > 5, 'audit trail recorded');
console.log(`\nAll ${passed} checks passed.`);
