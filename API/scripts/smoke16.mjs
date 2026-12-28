// Pay first, then the field person: the price is set when the order is placed, the customer pays, the shop assigns a field
// person, and the field person only verifies the measurements (no supervisor approval). Usage: node scripts/smoke16.mjs [baseUrl]
// Creates data: run it against a throwaway database, not your own.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('FAIL:', m); process.exit(1); } passed++; console.log('ok', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (email, pw, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email, password: pw })).data.accessToken;
const initiate = (id, amount, key, t) => call('POST', `/orders/${id}/payments/initiate`, { amount, idempotencyKey: key }, t);
const payOnline = async (id, amount, key, t) => {
  const i = await initiate(id, amount, key, t); if (i.status !== 200) return i;
  await fetch(BASE + `/payments/${i.data.paymentId}/mock-complete?success=true`, { method: 'POST' });
  return call('GET', `/orders/${id}`, null, t);
};

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
ok(cust && admin && manager && tailor, 'logins work');

const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const sub = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust);
const order = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.data.measurementSetId, quantity: 2 }] }, cust);
ok(order.status === 200, 'order placed with own fabric');
const orderId = order.data.summary.id;
ok(order.data.summary.status === 'AwaitingConfirmation', `the order is awaiting payment right away (${order.data.summary.status})`);
const total = order.data.summary.totalAmount, dep = order.data.depositAmount;
ok(total > 0 && order.data.items[0].stitchingPrice > 0, `the price is set when the order is placed: ${total}`);
ok(Math.abs(total - (order.data.subtotal + order.data.serviceCharge + order.data.taxAmount)) < 0.01, 'total = subtotal + service + tax');
ok(dep > 0 && dep <= total, `deposit offered: ${dep}`);
const inbox = JSON.stringify((await call('GET', '/notifications', null, cust)).data);
ok(inbox.includes('Your order amount is ready'), 'the customer gets the amount-ready notice');

for (const p of ['quote', 'accept', 'reject']) {
  const r = await call('POST', `/orders/${orderId}/${p}`, { discountAmount: 0, reason: 'x' }, p === 'quote' ? manager : cust);
  ok([404, 405].includes(r.status), `/${p} does not exist (${r.status})`);
}

const t1 = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const slot = () => { const s = new Date(Date.now() + 86400000 * (2 + Math.floor(Math.random() * 300))); s.setUTCHours(10, 0, 0, 0); return { scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }; };
const early = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, ...slot() }, manager);
ok(early.status === 409 && early.data.code === 'PAYMENT_REQUIRED', 'a field person cannot be assigned before the customer has paid');

ok((await initiate(orderId, dep - 1, 'p1', cust)).status === 400, 'less than the deposit is refused');
ok((await initiate(orderId, total + 1, 'p2', cust)).status === 400, 'more than the total is refused');
const first = Math.min(total, dep + 10);
const paid = await payOnline(orderId, first, 'p3', cust);
ok(paid.status === 200 && paid.data.summary.status === 'Confirmed' && paid.data.summary.amountPaid === first, `paying ${first} (between deposit and total) confirms the order`);

const assign = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, ...slot() }, manager);
ok(assign.status === 200, 'after payment the field person can be assigned');
ok((await call('GET', `/orders/${orderId}`, null, cust)).data.summary.status === 'Confirmed', 'assigning a field person does not change the order status');
const visitId = assign.data.id;
const vd = (await call('GET', `/visits/${visitId}`, null, tailor)).data;
await call('POST', `/visits/${visitId}/status`, { status: 'Accepted' }, tailor);
await call('POST', `/visits/${visitId}/arrive`, null, tailor);
await call('POST', `/visits/${visitId}/start`, null, tailor);

// A large correction used to go to a supervisor. Now the field person's verification is final.
const fields = Object.keys(vals).map(code => ({ code, value: code === 'chest' ? 48 : vals[code], unit: 'in', status: code === 'chest' ? 'Corrected' : 'Verified', reason: code === 'chest' ? 'Measured with tape' : undefined }));
const ver = await call('POST', `/visits/${visitId}/measurements/verify`, { orderItemId: vd.items[0].orderItemId, fields }, tailor);
if (ver.status !== 200) console.log(ver);
ok(ver.status === 200 && ver.data.status === 'Verified', `a 20% correction is verified straight away (${ver.data?.status}), no review step`);
const after = (await call('GET', `/orders/${orderId}`, null, cust)).data;
ok(after.summary.status === 'Confirmed' && after.summary.totalAmount === total, 'the order status and price are untouched by the verification');
ok(after.items[0].measurementStatus === 'Verified', 'the item shows verified measurements');
ok((await call('GET', '/admin/measurement-reviews', null, admin)).status === 404, 'there is no measurement review queue');
ok((await call('POST', `/measurements/${ver.data.id}/acknowledge`, null, cust)).status === 404, 'there is no customer acknowledgement');

const rest = total - first;
if (rest > 0) {
  const done = await payOnline(orderId, rest, 'p4', cust);
  ok(done.status === 200 && done.data.summary.amountPaid === total, 'the balance can be paid later');
}
const list = await call('GET', '/admin/orders?stage=quotation', null, admin);
ok(list.status === 200, 'the order board still loads');
const board = await call('GET', '/admin/orders?stage=preparation', null, admin);
ok(board.status === 200 && board.data.items.some(r => r.id === orderId), 'the paid order is on the board');
console.log(`\n${passed} checks passed`);
