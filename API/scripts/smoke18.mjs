// Several garments in one order, each with its own measurements (or none: the field person measures).
// Usage: node scripts/smoke18.mjs [baseUrl]   Creates data: run it against a throwaway database.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('FAIL:', m); process.exit(1); } passed++; console.log('ok', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (email, pw, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email, password: pw })).data.accessToken;
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
ok(cust && admin && manager && tailor, 'logins work');

const garments = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data;
const shirt = garments.find(g => g.code === 'M-SHIRT');
const pant = garments.find(g => g.code !== 'M-SHIRT' && /pant|trouser/i.test(g.name)) ?? garments.find(g => g.code !== 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const fieldsOf = async g => (await call('GET', `/catalog/garments/${g.id}`, null, cust)).data.measurements;
const values = (fields, bump = 0) => fields.map(f => ({ code: f.code, value: Math.round((f.min + (f.max - f.min) / 2 + bump) * 10) / 10, unit: f.unit }));
const shirtFields = await fieldsOf(shirt), pantFields = await fieldsOf(pant);

// Own measurements are mandatory.
const missing = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: true, values: values(shirtFields).slice(1) }, cust);
ok(missing.status === 400, `own measurements with a required field missing are refused (${missing.status})`);
const none = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: true, values: [] }, cust);
ok(none.status === 400, 'own measurements with nothing entered are refused');

const s1 = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: true, values: values(shirtFields, 0) }, cust);
const s2 = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: true, values: values(shirtFields, 1) }, cust);
const p1 = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: pant.id, ownMeasurements: true, values: values(pantFields) }, cust);
const blank = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: false, values: [] }, cust);
ok([s1, s2, p1, blank].every(x => x.status === 200), 'three with measurements and one without are saved');
ok(blank.data.values.length === 0, "'I don't know' stores no measurement values");
const ignored = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, ownMeasurements: false, values: values(shirtFields) }, cust);
ok(ignored.status === 200 && ignored.data.values.length === 0, "values sent with 'I don't know' are ignored");

const order = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [
  { garmentId: shirt.id, measurementSetId: s1.data.measurementSetId, measurementVersionId: s1.data.id, quantity: 1 },
  { garmentId: shirt.id, measurementSetId: s2.data.measurementSetId, measurementVersionId: s2.data.id, quantity: 2 },
  { garmentId: pant.id, measurementSetId: p1.data.measurementSetId, measurementVersionId: p1.data.id, quantity: 1 },
  { garmentId: shirt.id, measurementSetId: blank.data.measurementSetId, measurementVersionId: blank.data.id, quantity: 1 },
] }, cust);
ok(order.status === 200, `one order with four garments is placed (${order.status})`);
const o = order.data, orderNo = o.summary.orderNumber;
ok(o.items.length === 4 && o.summary.itemCount === 4, 'the order has four items under one order number');
ok(o.items.map(i => i.itemNumber).join() === [1, 2, 3, 4].map(n => `${orderNo}-${n}`).join(), `items are numbered ${orderNo}-1 … -4 in the order they were added`);
ok(o.items[0].measurementVersionId === s1.data.id && o.items[1].measurementVersionId === s2.data.id, 'two shirts in one order keep their own measurements');
ok(o.items.map(i => i.hasMeasurements).join() === 'true,true,true,false', 'only the last garment has no customer measurements');
ok(o.summary.totalAmount === o.items.reduce((a, i) => a + i.lineTotal, 0) + o.serviceCharge + o.taxAmount - o.discountAmount, 'the total adds up over all garments');
const s1v = (await call('GET', `/measurements/${s1.data.id}/summary`, null, cust)).data, s2v = (await call('GET', `/measurements/${s2.data.id}/summary`, null, cust)).data;
ok(s1v.values[0].value !== s2v.values[0].value, 'the two shirts hold different values');

// Pay, assign, field person measures.
const total = o.summary.totalAmount, dep = o.depositAmount;
if (dep > 0) {
  const i = await call('POST', `/orders/${o.summary.id}/payments/initiate`, { amount: total, idempotencyKey: 'm18' }, cust);
  await fetch(BASE + `/payments/${i.data.paymentId}/mock-complete?success=true`, { method: 'POST' });
}
const t1 = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const s = new Date(Date.now() + 86400000 * (2 + Math.floor(Math.random() * 300))); s.setUTCHours(10, 0, 0, 0);
const assign = await call('POST', '/admin/visits/assign', { orderId: o.summary.id, assistantTailorId: t1.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager);
ok(assign.status === 200, 'the field person is assigned once for the whole order');
const vd = (await call('GET', `/visits/${assign.data.id}`, null, tailor)).data;
ok(vd.items.length === 4 && vd.items.map(i => i.itemNumber).join() === o.items.map(i => i.itemNumber).join(), 'the visit lists all four garments with their item numbers');
await call('POST', `/visits/${assign.data.id}/status`, { status: 'Accepted' }, tailor);
await call('POST', `/visits/${assign.data.id}/arrive`, null, tailor);
await call('POST', `/visits/${assign.data.id}/start`, null, tailor);
const blankItem = vd.items.find(i => i.itemNumber.endsWith('-4'));
ok(blankItem.measurements.values.length === 0, 'the field person sees no customer values for the last garment');
const fieldsIn = shirtFields.map(f => ({ code: f.code, value: Math.round((f.min + (f.max - f.min) / 3) * 10) / 10, unit: f.unit, status: 'Verified' }));
const ver = await call('POST', `/visits/${assign.data.id}/measurements/verify`, { orderItemId: blankItem.orderItemId, fields: fieldsIn }, tailor);
ok(ver.status === 200 && ver.data.status === 'Verified', `measuring from scratch needs no reasons (${ver.status})`);
ok(ver.data.values.every(v => v.verificationStatus === 'Verified' && v.originalValue == null), 'first readings are Verified, not Corrected');
const own = vd.items.find(i => i.itemNumber.endsWith('-1'));
const changed = await call('POST', `/visits/${assign.data.id}/measurements/verify`, { orderItemId: own.orderItemId, fields: own.measurements.values.map((v, k) => ({ code: v.code, value: k === 0 ? v.value + 2 : v.value, unit: v.unit, status: 'Verified', reason: k === 0 ? undefined : undefined })) }, tailor);
ok(changed.status === 400, 'changing a value the customer gave still needs a reason');
const after = (await call('GET', `/orders/${o.summary.id}`, null, cust)).data;
ok(after.items.find(i => i.itemNumber.endsWith('-4')).measurementStatus === 'Verified', 'the measured garment shows as verified');
console.log(`\n${passed} checks passed`);
