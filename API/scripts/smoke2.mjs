import { createHmac } from 'node:crypto';
// Second smoke test: new-customer registration, customer-provided fabric handover, exception review queue, inspection gate.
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
const staff = async (e, p) => (await call('POST', '/auth/staff/login', { email: e, password: p })).data.accessToken;

const email = `smoke${Date.now()}@test.com`;
const reg = await call('POST', '/auth/register', { fullName: 'Smoke Tester', email, phone: '+91 9000000001', password: 'Passw0rd!x', gender: 'Female' });
ok(reg.status === 200, 'new customer registers');
const cust = reg.data.accessToken;
const profiles = (await call('GET', '/measurement-profiles', null, cust)).data;
ok(profiles.length === 1 && profiles[0].name === 'Self', 'default "Self" measurement profile is created');
ok((await call('POST', '/auth/register', { fullName: 'Dup', email, phone: '1', password: 'Passw0rd!x' })).status === 409, 'duplicate email rejected');

const admin = await staff('admin@stitchmate.com', 'Admin@123');
const manager = await staff('manager@stitchmate.com', 'Manager@123');
const tailor = await staff('tailor2@stitchmate.com', 'Tailor@123');
const inventory = await staff('inventory@stitchmate.com', 'Stock@123');

const garments = (await call('GET', '/catalog/garments?gender=Female', null, cust)).data;
const blouse = garments.find(g => g.code === 'F-BLOUSE');
const vals = { bust: 36, waist: 30, shoulder: 14, sleeve_length: 16, armhole: 17, garment_length: 20 };
const sub = await call('POST', '/measurements/submit', { measurementProfileId: profiles[0].id, garmentId: blouse.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust);
ok(sub.status === 200, 'measurements submitted');

const noConsent = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [{ garmentId: blouse.id, measurementSetId: sub.data.measurementSetId, quantity: 1 }] }, cust);
ok(noConsent.status === 422, 'order blocked without measurement consent');
ok((await call('PUT', '/customers/me', { fullName: 'Smoke Tester', phone: '+91 9000000001', gender: 'Female', measurementConsent: true }, cust)).status === 200, 'consent recorded');

const addr = (await call('POST', '/customers/addresses', { label: 'Home', line1: '5 Test Rd', city: 'New Delhi', state: 'Delhi', postalCode: '110002', isDefault: true }, cust)).data;
const order = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'HomeService', addressId: addr.id, items: [{ garmentId: blouse.id, measurementSetId: sub.data.measurementSetId, customerFabricWidthInches: 44, quantity: 1 }] }, cust);
ok(order.status === 200, 'order with own fabric created');
const orderId = order.data.summary.id;

const other = await call('GET', `/orders/${orderId}`, null, await staff('tailor@stitchmate.com', 'Tailor@123'));
ok(other.status === 403, 'unassigned tailor cannot read the order');

const tailors = (await call('GET', '/admin/tailors', null, admin)).data;
const t2 = tailors.find(t => t.fullName === 'Priya Assistant');
const start = new Date(Date.now() + 86400000 * (2 + Math.floor(Math.random() * 300))); start.setUTCHours(11, 0, 0, 0);
const assign = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t2.id, scheduledStartUtc: start, scheduledEndUtc: new Date(start.getTime() + 3600000) }, manager);
ok(assign.status === 200, 'visit assigned');
const visitId = assign.data.id;
await call('POST', `/visits/${visitId}/status`, { status: 'Accepted' }, tailor);
await call('POST', `/visits/${visitId}/arrive`, null, tailor);
await call('POST', `/visits/${visitId}/start`, null, tailor);
const vd = (await call('GET', `/visits/${visitId}`, null, tailor)).data;
ok(vd.fabricSource === 'CustomerProvided' && vd.summary.expectsFabricPickup, 'visit expects fabric pickup');
const itemId = vd.items[0].orderItemId;

// big correction (>10%) -> NeedsReview
const corr = await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'bust', value: 40, unit: 'in', status: 'Corrected', reason: 'Re-measured over undergarment' }, { code: 'armhole', value: null, unit: 'in', status: 'NotMeasurable', reason: 'Customer in a thick jacket' }] }, tailor);
ok(corr.status === 200 && corr.data.status === 'Verified', 'a large correction / unmeasurable field is verified straight away (no review step)');
ok((await call('GET', `/orders/${orderId}`, null, cust)).data.summary.status === 'Confirmed', 'the order stays confirmed (paid before the visit)');

// Handover: submit blocked until acknowledged
const ho = await call('POST', `/visits/${visitId}/fabric-handover`, { items: [{ description: 'Maroon silk 1.5m', quantity: 1.5, unit: 'm', condition: 'Good' }] }, tailor);
ok(ho.status === 200 && ho.data.receiptNumber.startsWith('FH-'), 'fabric handover receipt generated');
ok((await call('POST', `/fabric-handovers/${ho.data.id}/otp`, null, tailor)).status === 204, 'OTP request succeeds through the SMS provider');
ok((await call('POST', `/visits/${visitId}/submit`, { report: 'x' }, tailor)).status === 400, 'visit submit blocked until customer acknowledges');
ok((await call('POST', `/fabric-handovers/${ho.data.id}/acknowledge`, { method: 'Otp', otp: '000000' }, tailor)).status === 400, 'wrong OTP rejected');
ok((await call('POST', `/fabric-handovers/${ho.data.id}/acknowledge`, { method: 'InApp' }, cust)).status === 204, 'customer acknowledges in-app');
ok((await call('POST', `/visits/${visitId}/submit`, { report: 'done' }, tailor)).status === 204, 'visit submitted after acknowledgement');

// There is no supervisor review step any more.
ok((await call('GET', '/admin/measurement-reviews', null, admin)).status === 404, 'there is no measurement review queue');

// Quote -> pay -> production gate needs fabric inspection
const quoted = await call('GET', `/orders/${orderId}`, null, manager);
ok(quoted.status === 200 && quoted.data.items[0].fabricPrice === 0, 'own-fabric quotation has no fabric charge');
await call('GET', `/orders/${orderId}`, null, cust);
const total = quoted.data.summary.totalAmount;
const paid = await payOnline(orderId, Math.round((total - quoted.data.summary.amountPaid) * 100) / 100, 'k' + Date.now(), cust);
ok(paid.data.summary.status === 'Confirmed' && paid.data.summary.amountPaid === total, 'deposit before the visit + balance online = paid in full');
const pt = (await call('GET', '/admin/production-tailors', null, manager)).data[0];
ok((await call('POST', '/production/tasks', { orderItemId: itemId, productionTailorId: pt.id }, manager)).status === 409, 'production blocked until customer fabric is inspected');
const rec = (await call('GET', `/fabric-handovers/${ho.data.id}/receipt`, null, inventory)).data;
ok((await call('POST', `/fabric-handovers/${ho.data.id}/inspect`, rec.items.map(i => ({ itemId: i.id, acceptedQuantity: i.quantity, remark: null })), inventory)).status === 204, 'inventory inspects fabric');
ok((await call('POST', '/production/tasks', { orderItemId: itemId, productionTailorId: pt.id }, manager)).status === 200, 'production can start after inspection');

// ---- Gateway: refund, signature verification, webhooks (dev mock secrets from appsettings.Development.json) ----
import { readFileSync } from 'node:fs';
const devCfg = JSON.parse(readFileSync(new URL('../src/StitchMate.API/appsettings.Development.json', import.meta.url), 'utf8'));
const pay = devCfg.Payments ?? Object.values(devCfg).find(v => v && v.KeySecret) ?? {};
const SECRET = pay.KeySecret, WH_SECRET = pay.WebhookSecret;
const sign = (s, d) => createHmac('sha256', s).update(d).digest('hex');
const paymentsOf = async () => (await call('GET', `/orders/${orderId}/payments`, null, admin)).data;
const paidNow = async () => (await call('GET', `/orders/${orderId}`, null, cust)).data.summary.amountPaid;
const allPays = await paymentsOf(); const firstPay = allPays[0];
ok((await call('POST', `/admin/payments/${firstPay.id}/refund`, { reason: 'test' }, manager)).status === 403, 'only admin can refund');
for (const p of allPays) await call('POST', `/admin/payments/${p.id}/refund`, { reason: 'Customer request' }, admin);
ok((await paidNow()) === 0, 'admin refunds every payment; amount paid reduced to nothing');
ok((await call('POST', `/admin/payments/${firstPay.id}/refund`, { reason: 'again' }, admin)).status === 409, 'cannot refund twice');

const i1 = (await initiate(orderId, 100, 'g1' + Date.now(), cust)).data;
ok(i1.provider === 'Mock' && i1.amountMinor === 10000 && i1.checkoutUrl.includes(`/payments/${i1.paymentId}/checkout`), 'checkout initiated (amount in paise, hosted checkout URL)');
const html = await (await fetch(i1.checkoutUrl)).text();
ok(html.includes('TEST MODE') && !html.includes(SECRET), 'hosted checkout renders without leaking secrets');
ok((await call('POST', `/payments/${i1.paymentId}/verify`, { gatewayPaymentId: 'pay_x1', signature: 'deadbeef' })).status === 400, 'forged checkout signature rejected');
ok((await paidNow()) === 0, 'forged signature did not credit the order');
const goodSig = sign(SECRET, `${i1.gatewayOrderId}|pay_x1`);
const vr = await call('POST', `/payments/${i1.paymentId}/verify`, { gatewayPaymentId: 'pay_x1', signature: goodSig }); if (vr.status !== 204) console.log('verify ->', vr, 'paid', await paidNow());
ok(vr.status === 204 && (await paidNow()) === 100, 'valid signature credits the order');
ok((await call('POST', `/payments/${i1.paymentId}/verify`, { gatewayPaymentId: 'pay_x1', signature: goodSig })).status === 204 && (await paidNow()) === 100, 'verify is idempotent (no double credit)');

const webhook = (obj, secret = WH_SECRET) => { const body = JSON.stringify(obj); return fetch(BASE + '/payments/webhooks/razorpay', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Razorpay-Signature': sign(secret, body) }, body }).then(r => r.status); };
const i2 = (await initiate(orderId, 50, 'g2' + Date.now(), cust)).data;
const evt = (event, oid, pid) => ({ event, payload: { payment: { entity: { id: pid, order_id: oid, error_description: 'Card declined' } } } });
ok(await webhook(evt('payment.captured', i2.gatewayOrderId, 'pay_wh1'), 'wrong-secret') === 401, 'webhook with bad signature rejected');
ok(await webhook(evt('payment.captured', i2.gatewayOrderId, 'pay_wh1')) === 200 && (await paidNow()) === 150, 'signed webhook credits the order');
ok(await webhook(evt('payment.captured', i2.gatewayOrderId, 'pay_wh1')) === 200 && (await paidNow()) === 150, 'duplicate webhook delivery is harmless');
const i3 = (await initiate(orderId, 20, 'g3' + Date.now(), cust)).data;
ok(await webhook(evt('payment.failed', i3.gatewayOrderId, 'pay_wh2')) === 200, 'failure webhook accepted');
const st = (await call('GET', `/payments/${i3.paymentId}/status`, null, cust)).data;
ok(st.status === 'Failed' && (await paidNow()) === 150, 'failed payment recorded, nothing credited');
ok(await webhook({ event: 'payment.captured', payload: { payment: { entity: { id: 'p', order_id: 'order_unknown' } } } }) === 200, 'webhook for unknown order is acknowledged (no retry storm)');
ok((await call('GET', `/payments/${i1.paymentId}/status`, null, tailor)).status === 403, 'other roles cannot read payment status');

// Cancel/permissions sanity
ok((await call('POST', `/orders/${orderId}/cancel`, { reason: 'x' }, cust)).status === 409, 'customer cannot cancel a confirmed order');
ok((await call('GET', '/admin/audit-logs', null, manager)).status === 403, 'audit log is admin-only');
console.log(`\nAll ${passed} checks passed.`);
