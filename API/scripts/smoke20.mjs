// Location masters (country/state/district/city), service areas that use them, and the pincode check at order time.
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

const countries = (await L('countries')).data;
const india = countries.find(c => c.name === 'India');
ok(india, 'India is there to start with');
const states = (await L('states', `?parentId=${india.id}`)).data;
ok(states.length >= 28 && states.some(s => s.name === 'Delhi') && states.some(s => s.name === 'Gujarat'), `India comes with its ${states.length} states and territories`);
const delhi = states.find(s => s.name === 'Delhi');

const d1 = await add('districts', { parentId: delhi.id, name: 'Central Delhi ' + tag });
const c1 = await add('cities', { parentId: d1.data.id, name: 'Karol Bagh ' + tag });
ok(d1.status === 200 && c1.status === 200, 'a district and a city are added');
ok((await add('districts', { parentId: delhi.id, name: 'Central Delhi ' + tag })).status === 409, 'the same district twice in a state is refused');
ok((await add('cities', { parentId: states[0].id, name: 'Nowhere' })).status === 404, 'a city cannot hang off a state');
ok((await add('cities', { name: 'No parent' })).status === 400, 'a city needs its district');
ok((await add('districts', { parentId: delhi.id, name: '  ' })).status === 400, 'a blank name is refused');
ok((await call('GET', '/admin/locations/planets', null, admin)).status === 404, 'an unknown type is refused');
ok((await L('cities', `?parentId=${d1.data.id}`)).data.length === 1, 'cities filter by district');
const newCountry = await add('countries', { name: 'Testland ' + tag, code: 'tl' });
ok(newCountry.status === 200 && newCountry.data.code === 'TL', 'a country can be added');
ok((await call('PUT', `/admin/locations/countries/${newCountry.data.id}`, { name: 'Testland ' + tag, code: 'TL', sortOrder: 9, isActive: false }, admin)).data.isActive === false, 'a country can be switched off');
ok((await call('GET', '/admin/locations/countries', null, cust)).status === 403, 'customers cannot use the location master');

// Service areas pick a full chain
const area = (id, body) => call(id ? 'PUT' : 'POST', `/admin/service-areas${id ? '/' + id : ''}`, { name: 'Zone ' + tag, visitFee: 100, deliveryFee: 80, isActive: true, ...body }, admin);
const pin = String(700000 + Math.floor(Math.random() * 99999));
const chain = { countryId: india.id, stateId: delhi.id, districtId: d1.data.id, cityId: c1.data.id };
ok((await area(null, { ...chain, countryId: newCountry.data.id, postalCodes: pin })).status === 400, 'a state from another country is refused');
ok((await area(null, { ...chain, cityId: (await add('cities', { parentId: (await add('districts', { parentId: states[1].id, name: 'Elsewhere ' + tag })).data.id, name: 'Other ' + tag })).data.id, postalCodes: pin })).status === 400, 'a city from another district is refused');
ok((await area(null, { ...chain, postalCodes: 'AB-12' })).status === 400, 'odd characters in a pincode are refused');
const za = await area(null, { ...chain, postalCodes: pin + ', ' + (Number(pin) + 1) });
ok(za.status === 200, 'a service area is saved with country, state, district, city and pincodes');
const listed = (await call('GET', '/admin/service-areas', null, admin)).data.find(a => a.id === za.data.id);
ok(listed.cityId === c1.data.id && listed.stateId === delhi.id && listed.postalCodes === `${pin},${Number(pin) + 1}`, 'the location and cleaned pincode list come back');
const clash = await call('POST', '/admin/service-areas', { name: 'Clash ' + tag, postalCodes: String(Number(pin) + 1), visitFee: 0, deliveryFee: 0, isActive: true, ...chain }, admin);
ok(clash.status === 409, 'a pincode already used by another area is refused');

// Customer side
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const fields = (await call('GET', `/catalog/garments/${shirt.id}`, null, cust)).data.measurements;
const sub = await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: fields.map(f => ({ code: f.code, value: Math.round((f.min + (f.max - f.min) / 2) * 10) / 10, unit: f.unit })) }, cust);
const place = (fulfilmentType, addressId) => call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType, addressId, items: [{ garmentId: shirt.id, measurementSetId: sub.data.measurementSetId, measurementVersionId: sub.data.id, quantity: 1 }] }, cust);
const far = String(800000 + Math.floor(Math.random() * 99999));
const farAddr = await call('POST', '/customers/addresses', { label: 'Far', line1: '1 Faraway Rd', city: 'Nowhere', state: 'Delhi', postalCode: far, isDefault: false }, cust);
ok(farAddr.status === 200 && farAddr.data.isServiceable === false, 'an address outside every service area is saved but flagged not serviceable');
const near = await call('POST', '/customers/addresses', { label: 'Near', line1: '2 Close Rd', city: 'Karol Bagh', state: 'Delhi', postalCode: pin, isDefault: false }, cust);
ok(near.status === 200 && near.data.isServiceable === true && near.data.serviceAreaName === 'Zone ' + tag, 'an address inside a service area is flagged serviceable, with the area name');
const list = (await call('GET', '/customers/addresses', null, cust)).data;
ok(list.find(a => a.id === farAddr.data.id).isServiceable === false && list.find(a => a.id === near.data.id).isServiceable === true, 'the address list carries the flag');

const refused = await place('HomeService', farAddr.data.id);
ok(refused.status === 422 && refused.data.code === 'PINCODE_NOT_SERVED' && /do not provide service at pincode/.test(refused.data.title ?? refused.data.detail ?? JSON.stringify(refused.data)), `a home-service order to an unserved pincode is refused with a message (${refused.status})`);
ok((await place('HomeService', near.data.id)).status === 200, 'a home-service order to a served pincode is placed');
ok((await place('ShopService', null)).status === 200, 'shop service needs no address, so it is not blocked');

// Adding the pincode makes the same address work, and switching the area off closes it again.
const open = await area(za.data.id, { ...chain, postalCodes: `${pin},${far}` });
ok(open.status === 200, 'the pincode is added to the area');
ok((await call('GET', '/customers/addresses', null, cust)).data.find(a => a.id === farAddr.data.id).isServiceable === true, 'the address is serviceable straight away');
ok((await place('HomeService', farAddr.data.id)).status === 200, 'the same address can now order');
await area(za.data.id, { ...chain, postalCodes: `${pin},${far}`, isActive: false });
const closed = await place('HomeService', near.data.id);
ok(closed.status === 422 && closed.data.code === 'PINCODE_NOT_SERVED', 'switching the area off stops home-service orders for its pincodes');
console.log(`\n${passed} checks passed`);
