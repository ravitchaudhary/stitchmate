// Minimum deposit 0: orders confirm at once, the customer pays nothing first, and the delivery person collects everything.
// CREATES ORDERS: run only against a throw-away database, e.g. node smoke17.mjs http://localhost:5044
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
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
const agent = await login('delivery@stitchmate.com', 'Delivery@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
ok(agent, 'the demo delivery person can sign in');
await call('PUT', '/admin/settings', { values: { 'fabric.company_enabled': 'true', 'pricing.deposit_percent': '0' }, reason: 'Test: no deposit' }, admin);
ok((await call('GET', '/features', null, cust)).data.depositPercent === 0, 'the apps are told the minimum deposit is 0');
let checkedNoDeposit = false;

const today = new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10);
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const address = (await call('GET', '/customers/addresses', null, cust)).data[0];
const ravi = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const cutter = (await call('GET', '/admin/production-tailors', null, admin)).data[0];
let day = 40 + Math.floor(Math.random() * 300);
async function readyOrder() {
  const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries({ chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 }).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
  const placed = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'HomeService', addressId: address.id, items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data;
  const o = placed.summary;
  if (!checkedNoDeposit) {
    checkedNoDeposit = true;
    ok(o.status === 'Confirmed' && o.totalAmount > 0 && o.amountPaid === 0, 'with no deposit the order is confirmed the moment it is placed, nothing paid');
    ok(placed.depositPercent === 0 && placed.depositAmount === 0, 'the order shows a deposit of 0');
    ok(placed.history.some(h => /no deposit required/i.test(h.note ?? '')), 'the history says why it was confirmed');
    const tryPay = await call('POST', `/orders/${o.id}/payments/initiate`, { amount: 100, idempotencyKey: 'nodep' + Date.now() }, cust);
    ok(tryPay.status === 409 && tryPay.data.code === 'PAY_ON_DELIVERY', 'the customer cannot pay online: it is paid on delivery');
  }
  const s = new Date(Date.now() + 86400000 * day++); s.setUTCHours(9, 0, 0, 0);
  const visitId = (await call('POST', '/admin/visits/assign', { orderId: o.id, assistantTailorId: ravi.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager)).data.id;
  for (const st of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${visitId}/status`, { status: st }, tailor);
  const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
  await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured' }] }, tailor);
  await call('POST', `/visits/${visitId}/submit`, { report: 'ok' }, tailor);
  await call('GET', `/orders/${o.id}`, null, manager);
  await call('GET', `/orders/${o.id}`, null, cust);
  const d = (await call('GET', `/orders/${o.id}`, null, manager)).data;
  const task = (await call('POST', '/production/tasks', { orderItemId: itemId, productionTailorId: cutter.id }, manager)).data.id;
  for (let i = 0; i < 4; i++) await call('POST', `/production/tasks/${task}/complete`, { actualFabricMeters: 1.8 }, prod);
  await call('POST', `/production/tasks/${task}/quality`, { passed: true }, qc);
  const now = (await call('GET', `/orders/${o.id}`, null, manager)).data;
  return { id: o.id, number: o.orderNumber, status: now.summary.status, balance: now.summary.totalAmount - now.summary.amountPaid, visitId };
}

const o1 = await readyOrder();
ok(o1.status === 'ReadyForCollection' && o1.balance > 0, `an order is ready with ₹${o1.balance} still due`);

// ============================================================ admin side
const board = async (t = manager) => (await call('GET', '/admin/deliveries', null, t)).data;
ok((await board()).ready.some(r => r.orderId === o1.id && r.address && r.balance === o1.balance), 'it appears under "ready to send" with address and balance');
ok((await call('GET', '/admin/deliveries', null, sup)).status === 200 && (await call('GET', '/admin/deliveries', null, prod)).status === 403, 'supervisors can view; production tailors cannot');
ok([401, 403].includes((await call('GET', '/admin/deliveries', null, agent)).status) && [401, 403].includes((await call('GET', '/admin/deliveries', null, cust)).status), 'delivery staff and customers cannot open the admin board');
const agents = (await call('GET', '/admin/deliveries/agents', null, manager)).data;
const me = agents.find(a => a.fullName === 'Deepak Delivery');
ok(me, 'the delivery person is offered for assignment');
const assign = (b, t = manager) => call('POST', '/admin/deliveries/assign', { orderId: o1.id, agentId: me.id, date: today, note: 'Ring twice', ...b }, t);
ok((await assign({}, sup)).status === 403, 'a supervisor cannot assign');
ok((await assign({ date: '2020-01-01' })).status === 400, 'a past date is refused');
ok((await assign({ agentId: ravi.id })).status === 404, 'only delivery staff can be chosen');
const a1 = await assign({});
ok(a1.status === 200, 'the delivery is assigned');
ok((await assign({})).status === 409, 'the same order cannot be assigned twice');

// ============================================================ the delivery person
const mine = (await call('GET', '/delivery/tasks', null, agent)).data;
const t1 = mine.find(t => t.orderId === o1.id);
ok(t1 && t1.status === 'Assigned' && t1.customerPhone && t1.address && t1.balanceToCollect === o1.balance && t1.note === 'Ring twice', 'the app shows the parcel: customer, address, amount to collect and note');
ok(!('code' in t1), 'but never the handover code');
ok((await call('GET', `/orders/${o1.id}`, null, agent)).status === 403, 'delivery staff cannot open the full order');
ok([401, 403].includes((await call('GET', '/orders?pageSize=5', null, agent)).status) && (await call('GET', `/orders/${o1.id}/handovers`, null, agent)).status === 403, '...nor the order list or fabric receipts');
ok([401, 403].includes((await call('POST', `/orders/${o1.id}/pay`, { amount: 1, method: 'Cash', idempotencyKey: 'x1' }, agent)).status), '...nor record payments directly');
ok((await call('GET', '/delivery/tasks', null, tailor)).status === 403, 'other roles cannot use the delivery endpoints');
const cd0 = (await call('GET', `/orders/${o1.id}/delivery`, null, cust)).data;
ok(cd0 && cd0.status === 'Assigned' && /^\d{6}$/.test(cd0.code) && cd0.agentName === 'Deepak Delivery' && cd0.balanceDue === o1.balance, 'the customer sees who is coming, the amount due and a 6-digit code');
ok((await board()).deliveries.find(d => d.orderId === o1.id).code === cd0.code, 'staff who assign can read the same code to a customer');
ok((await board(sup)).deliveries.find(d => d.orderId === o1.id).code === null, 'view-only staff cannot see it');

const deliver = b => call('POST', `/delivery/tasks/${t1.id}/deliver`, { code: cd0.code, receivedBy: 'Demo Customer', collectedAmount: o1.balance, method: 'Cash', photoId: null, ...b }, agent);
ok((await deliver({})).status === 409, 'handover is impossible before the parcel leaves the shop');
const started = await call('POST', `/delivery/tasks/${t1.id}/start`, {}, agent);
ok(started.status === 200 && started.data.status === 'OutForDelivery', 'the delivery person picks it up');
const status = async id => (await call('GET', `/orders/${id}`, null, manager)).data.summary.status;
ok(await status(o1.id) === 'OutForDelivery', 'the order shows "out for delivery" to admin and customer');
const wrong = cd0.code === '000000' ? '111111' : '000000';
ok((await deliver({ code: wrong })).status === 422, 'a wrong code is refused');
ok((await deliver({ receivedBy: '' })).status === 400, 'the receiver must be named');
ok((await deliver({ collectedAmount: o1.balance - 1 })).status === 422, 'a partial payment is refused');
ok((await deliver({ method: null })).status === 400, 'the payment method is required');
const done = await deliver({});
ok(done.status === 200 && done.data.status === 'Delivered' && done.data.cashCollected === o1.balance, 'the right code and full payment complete the delivery');
ok((await deliver({})).status === 200, 'a retried request is harmless');
const od = (await call('GET', `/orders/${o1.id}`, null, manager)).data.summary;
ok(od.status === 'Delivered' && od.amountPaid === od.totalAmount, 'the order is Delivered and fully paid');
const pays = (await call('GET', `/orders/${o1.id}/payments`, null, manager)).data;
ok(pays.length === 1 && pays[0].amount === od.totalAmount, 'the whole amount is recorded once, as the delivery person collection (even after the retry)');
ok((await call('GET', '/delivery/tasks?history=true', null, agent)).data.some(t => t.id === t1.id), 'it moves to the delivery history');
const cd1 = (await call('GET', `/orders/${o1.id}/delivery`, null, cust)).data;
ok(cd1.status === 'Delivered' && cd1.code === null && cd1.agentPhone === '', 'the code and phone number are no longer shown');

// ============================================================ failed, wrong codes and cancel
const o2 = await readyOrder();
const a2 = (await call('POST', '/admin/deliveries/assign', { orderId: o2.id, agentId: me.id, date: today }, manager)).data.id;
await call('POST', `/delivery/tasks/${a2}/start`, {}, agent);
ok((await call('POST', `/delivery/tasks/${a2}/fail`, { reason: '' }, agent)).status === 400, 'a failure needs a reason');
ok((await call('POST', `/delivery/tasks/${a2}/fail`, { reason: 'Nobody at home' }, agent)).data.status === 'Failed', 'the delivery person reports a failure');
ok(await status(o2.id) === 'ReadyForCollection' && (await board()).ready.some(r => r.orderId === o2.id), 'the order returns to "ready" so it can be re-sent');
const note = (await call('GET', '/notifications?pageSize=10', null, manager)).data.items.find(n => n.title === 'Delivery could not be completed' && n.body.includes(o2.number));
ok(note && note.body.includes('Nobody at home'), 'the office is told why');
const a3 = (await call('POST', '/admin/deliveries/assign', { orderId: o2.id, agentId: me.id, date: today }, manager)).data.id;
await call('POST', `/delivery/tasks/${a3}/start`, {}, agent);
const code3 = (await call('GET', `/orders/${o2.id}/delivery`, null, cust)).data.code;
const bad = code3 === '000000' ? '111111' : '000000';
for (let i = 0; i < 5; i++) await call('POST', `/delivery/tasks/${a3}/deliver`, { code: bad, receivedBy: 'X Y', collectedAmount: o2.balance, method: 'Upi' }, agent);
ok((await call('POST', `/delivery/tasks/${a3}/deliver`, { code: code3, receivedBy: 'X Y', collectedAmount: o2.balance, method: 'Upi' }, agent)).status === 423, 'after 5 wrong codes the delivery is locked');
ok((await call('POST', `/admin/deliveries/${a3}/cancel`, { reason: '' }, manager)).status === 400, 'cancelling needs a reason');
ok((await call('POST', `/admin/deliveries/${a3}/cancel`, { reason: 'Code locked; reassigning' }, manager)).status === 204, 'admin cancels it');
ok(await status(o2.id) === 'ReadyForCollection' && !(await call('GET', '/delivery/tasks', null, agent)).data.some(t => t.id === a3), 'it leaves the delivery app and the order is ready again');
const a4 = (await call('POST', '/admin/deliveries/assign', { orderId: o2.id, agentId: me.id, date: today }, manager)).data.id;
const code4 = (await call('GET', `/orders/${o2.id}/delivery`, null, cust)).data.code;
ok(code4 !== code3, 'a new assignment has a new code');
// ============================================================ switching to 0 confirms orders that were waiting for a deposit
await call('PUT', '/admin/settings', { values: { 'pricing.deposit_percent': '50' }, reason: 'Test: deposit back on' }, admin);
const sub2 = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries({ chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 }).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const waiting = (await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub2.measurementSetId, quantity: 1 }] }, cust)).data;
ok(waiting.summary.status === 'AwaitingConfirmation' && waiting.depositAmount > 0, 'with a deposit required again, an order waits for payment');
ok((await call('POST', `/orders/${waiting.summary.id}/payments/initiate`, { amount: waiting.depositAmount, idempotencyKey: 'dep' + Date.now() }, cust)).status === 200, 'and the customer can pay online');
await call('PUT', '/admin/settings', { values: { 'pricing.deposit_percent': '0' }, reason: 'Test: no deposit again' }, admin);
ok((await call('GET', `/orders/${waiting.summary.id}`, null, cust)).data.summary.status === 'Confirmed', 'switching the minimum deposit to 0 confirms the order that was waiting');
await call('PUT', '/admin/settings', { values: { 'pricing.deposit_percent': '50' }, reason: 'Test: restore' }, admin);
console.log("All " + passed + " checks passed.");
