// Area-wise minimum deposit and discount percentage, and how they show in an order's price.
// Usage: node scripts/smoke20.mjs [baseUrl]   Creates data: use a throwaway database.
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
ok(cust && admin, 'logins work');
const tag = Date.now().toString(36);
const L = (kind, q = '') => call('GET', `/admin/locations/${kind}${q}`, null, admin);
const add = (kind, body) => call('POST', `/admin/locations/${kind}`, { sortOrder: 0, isActive: true, ...body }, admin);


const india = (await call('GET', '/admin/locations/countries', null, admin)).data.find(c => c.name === 'India');
const delhi = (await call('GET', `/admin/locations/states?parentId=${india.id}`, null, admin)).data.find(s => s.name === 'Delhi');
const d1 = (await call('POST', '/admin/locations/districts', { parentId: delhi.id, name: 'Dist ' + tag, sortOrder: 0, isActive: true }, admin)).data;
const c1 = (await call('POST', '/admin/locations/cities', { parentId: d1.id, name: 'City ' + tag, sortOrder: 0, isActive: true }, admin)).data;
const chain = { countryId: india.id, stateId: delhi.id, districtId: d1.id, cityId: c1.id };
let seq = 0;
const pins = [0, 1, 2, 3].map(() => String(600000 + Math.floor(Math.random() * 99999) + (seq++) * 100000));
const area = (id, body) => call(id ? 'PUT' : 'POST', `/admin/service-areas${id ? '/' + id : ''}`, { name: 'Z' + tag, visitFee: 100, deliveryFee: 50, isActive: true, ...chain, ...body }, admin);

ok((await area(null, { postalCodes: pins[0], discountPercent: 101 })).status === 400, 'a discount over 100% is refused');
ok((await area(null, { postalCodes: pins[0], discountPercent: -1 })).status === 400, 'a negative discount is refused');
ok((await area(null, { postalCodes: pins[0], minDepositPercent: 150 })).status === 400, 'a minimum deposit over 100% is refused');
const aFree = await area(null, { name: 'Free ' + tag, postalCodes: pins[0], minDepositPercent: 0, discountPercent: 10 });
const aTwenty = await area(null, { name: 'Twenty ' + tag, postalCodes: pins[1], minDepositPercent: 20, discountPercent: 0 });
const aDefault = await area(null, { name: 'Default ' + tag, postalCodes: pins[2] });
ok(aFree.status === 200 && aTwenty.status === 200 && aDefault.status === 200, 'three areas are saved');
const list = (await call('GET', '/admin/service-areas', null, admin)).data;
const row = id => list.find(a => a.id === id);
ok(row(aFree.data.id).minDepositPercent === 0 && row(aFree.data.id).discountPercent === 10 && row(aDefault.data.id).minDepositPercent === null && row(aDefault.data.id).discountPercent === 0, 'the list returns each area\'s deposit (blank = shop default) and discount');

const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const fields = (await call('GET', `/catalog/garments/${shirt.id}`, null, cust)).data.measurements;
const sub = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: fields.map(f => ({ code: f.code, value: Math.round((f.min + (f.max - f.min) / 2) * 10) / 10, unit: f.unit })) }, cust);
const addr = async pin => (await call('POST', '/customers/addresses', { label: 'T', line1: '1 Rd', city: 'X', state: 'Delhi', postalCode: pin, isDefault: false }, cust)).data;
const place = addressId => call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'HomeService', addressId, items: [{ garmentId: shirt.id, measurementSetId: sub.data.measurementSetId, measurementVersionId: sub.data.id, quantity: 2 }] }, cust);
const tax = Number((await call('GET', '/admin/settings', null, admin)).data.find(s => s.key === 'TaxPercent').value);
const globalDep = Number((await call('GET', '/admin/settings', null, admin)).data.find(s => s.key === 'pricing.deposit_percent').value);
const r2 = x => Math.round(x * 100) / 100;

const aFreeAddr = await addr(pins[0]);
ok(aFreeAddr.minDepositPercent === 0 && aFreeAddr.discountPercent === 10, 'the customer\'s address carries its area\'s deposit and discount');
const o1 = (await place(aFreeAddr.id)).data;
const d = (await call('GET', `/orders/${o1.summary?.id ?? o1.id}`, null, cust)).data;
const disc = r2(d.subtotal * 0.10);
ok(d.discountPercent === 10 && Math.abs(d.discountAmount - disc) < 0.011 && d.discountAmount > 0, `10% area discount (${d.discountAmount}) is taken off the items subtotal ${d.subtotal}`);
ok(d.serviceCharge === 150, 'the visit and delivery fee is not discounted');
ok(Math.abs(d.taxAmount - r2((d.subtotal - disc + d.serviceCharge) * tax / 100)) < 0.011, 'tax is charged on what is left after the discount');
ok(Math.abs(d.summary.totalAmount - (d.subtotal - disc + d.serviceCharge + d.taxAmount)) < 0.011, 'total = subtotal - discount + service charge + tax');
ok(d.depositPercent === 0 && d.depositAmount === 0 && d.summary.status === 'Confirmed', 'a 0% area deposit confirms the order at once, whatever the shop default is');

const o2 = (await call('GET', `/orders/${(await place((await addr(pins[1])).id)).data.summary.id}`, null, cust)).data;
ok(o2.discountAmount === 0 && o2.discountPercent === 0, 'an area without a discount gives none');
ok(o2.depositPercent === 20 && Math.abs(o2.depositAmount - r2(o2.summary.totalAmount * 0.2)) < 0.011 && o2.summary.status === 'AwaitingConfirmation', 'a 20% area deposit is what that order asks for');
const pay = amt => call('POST', `/orders/${o2.summary.id}/payments/initiate`, { amount: amt, idempotencyKey: 'k' + amt + Date.now() }, cust);
ok((await pay(r2(o2.depositAmount - 1))).status === 400, 'paying less than the area deposit is refused');
ok((await pay(o2.depositAmount)).status === 200, 'paying the area deposit is accepted');

const o3 = (await call('GET', `/orders/${(await place((await addr(pins[2])).id)).data.summary.id}`, null, cust)).data;
ok(o3.depositPercent === globalDep, `an area with no deposit set uses the shop-wide ${globalDep}%`);

// Changing an area afterwards does not re-price an order already placed
await area(aTwenty.data.id, { name: 'Twenty ' + tag, postalCodes: pins[1], minDepositPercent: 90, discountPercent: 50 });
const o2b = (await call('GET', `/orders/${o2.summary.id}`, null, cust)).data;
ok(o2b.depositPercent === 20 && o2b.discountPercent === 0, 'changing an area does not change orders already placed');
const o4 = (await call('GET', `/orders/${(await place((await addr(pins[1])).id)).data.summary.id}`, null, cust)).data;
ok(o4.depositPercent === 90 && o4.discountPercent === 50, 'new orders use the changed area settings');
const shop = (await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.data.measurementSetId, measurementVersionId: sub.data.id, quantity: 1 }] }, cust)).data;
const o5 = (await call('GET', `/orders/${shop.summary.id}`, null, cust)).data;
ok(o5.discountAmount === 0 && o5.depositPercent === globalDep, 'shop-service orders have no area, so no discount and the shop-wide deposit');
console.log(`\n${passed} checks passed`);
