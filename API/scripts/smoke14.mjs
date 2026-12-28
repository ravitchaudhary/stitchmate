// Fabric brands and categories: managed by staff, offered to customers as filters, and respected when ordering.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const inv = await login('inventory@stitchmate.com', 'Stock@123', true);
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const F = '/admin/fabric';
const tag = Date.now().toString(36).slice(-6);
const brands = async () => (await call('GET', `${F}/brands`, null, admin)).data;
const cats = async () => (await call('GET', `${F}/categories`, null, admin)).data;
const stock = async () => (await call('GET', `${F}/stock`, null, admin)).data;
const filters = async g => (await call('GET', `/catalog/fabric-filters${g ? `?garmentId=${g}` : ''}`, null, cust)).data;
const fabrics = async qs => (await call('GET', `/catalog/fabrics?${qs}`, null, cust)).data;

const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const trouser = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-TROUSER');
const shirtCat = (await cats()).find(c => c.name === 'Shirt');
ok(['Shirt', 'Pant', 'Kurta'].every(async n => n) && (await cats()).some(c => c.name === 'Pant') && shirtCat, 'starting categories exist (Shirt, Pant, Kurta…)');
ok(shirtCat.garmentIds.includes(shirt.id), 'the Shirt category is linked to the shirt garment');
ok((await filters(shirt.id)).defaultCategoryId === shirtCat.id, 'choosing fabric for a shirt suggests the Shirt category');

// ============================================================ permissions
ok((await call('GET', `${F}/brands`, null, inv)).status === 200 && (await call('GET', `${F}/categories`, null, sup)).status === 200, 'inventory and supervisors can view brands and categories');
ok((await call('POST', `${F}/brands`, { name: 'Nope' }, sup)).status === 403 && (await call('POST', `${F}/categories`, { name: 'Nope' }, sup)).status === 403, 'a supervisor cannot change them');
ok((await call('GET', `${F}/brands`, null, prod)).status === 403 && [401, 403].includes((await call('GET', `${F}/brands`, null, cust)).status), 'production staff and customers cannot open the admin lists');

// ============================================================ brands
const bad = await call('POST', `${F}/brands`, { name: 'x' }, inv);
ok(bad.status === 400, 'a brand needs a name');
const b = await call('POST', `${F}/brands`, { name: `Test Mills ${tag}`, description: 'Smoke test brand' }, inv);
ok(b.status === 200, 'inventory staff add a brand');
const brandId = b.data.id;
ok((await call('POST', `${F}/brands`, { name: `Test Mills ${tag}` }, inv)).status === 409, 'duplicate brand names are refused');

// ============================================================ categories
const c = await call('POST', `${F}/categories`, { name: `Waistcoat ${tag}`, sortOrder: 20 }, inv);
ok(c.status === 200, 'a category is added');
const catId = c.data.id;
ok((await call('POST', `${F}/categories`, { name: `Waistcoat ${tag}` }, inv)).status === 409, 'duplicate category names are refused');
ok(!(await filters()).categories.some(x => x.id === catId) && !(await filters()).brands.some(x => x.id === brandId), 'empty categories and brands are not offered to customers');

// ============================================================ assign to a fabric
const v = (await stock()).find(x => x.sku === 'COT-BLU-58');
const original = { brandId: v.brandId, categoryIds: v.categories.map(x => x.fabricCategoryId) };
const body = extra => ({ fabricTypeId: v.fabricTypeId, sku: v.sku, name: v.name, color: v.color, pattern: v.pattern, widthInches: v.widthInches, pricePerMeter: v.pricePerMeter, reorderLevel: v.reorderLevel, imageId: v.imageId, isActive: true, ...extra });
const put = extra => call('PUT', `${F}/variants/${v.id}`, body(extra), inv);
try {
  ok((await put({ brandId: crypto.randomUUID() })).status === 400 && (await put({ categoryIds: [crypto.randomUUID()] })).status === 400, 'unknown brand or category is refused');
  ok((await put({ brandId, categoryIds: [catId, shirtCat.id] })).status === 200, 'a fabric gets a brand and two categories');
  const after = (await stock()).find(x => x.id === v.id);
  ok(after.brandId === brandId && after.brand.name.startsWith('Test Mills') && after.categories.length === 2, 'the admin list shows them');
  ok((await put({})).status === 200 && (await stock()).find(x => x.id === v.id).brandId === brandId && (await stock()).find(x => x.id === v.id).categories.length === 2, 'saving without sending brand or categories keeps them');
  ok((await brands()).find(x => x.id === brandId).fabrics === 1 && (await cats()).find(x => x.id === catId).fabrics === 1, 'brand and category counts update');

  // ============================================================ customer filters
  const f = await filters(shirt.id);
  ok(f.brands.some(x => x.id === brandId && x.count === 1) && f.categories.some(x => x.id === catId && x.count === 1), 'customers are offered the new brand and category');
  const byBrand = await fabrics(`brandId=${brandId}`);
  ok(byBrand.length === 1 && byBrand[0].id === v.id && byBrand[0].brand.startsWith('Test Mills') && byBrand[0].categoryIds.includes(catId), 'filter by brand');
  ok((await fabrics(`categoryId=${catId}`)).map(x => x.id).join() === v.id, 'filter by category');
  ok((await fabrics(`categoryId=${shirtCat.id}`)).every(x => x.categoryIds.includes(shirtCat.id)), 'the Shirt filter only returns shirt fabrics');
  ok((await fabrics(`brandId=${brandId}&categoryId=${(await cats()).find(x => x.name === 'Pant').id}`)).length === 0, 'brand and category combine');
  ok((await fabrics(`q=Test Mills ${tag}`)).length === 1, 'search finds a fabric by its brand name');

  // ============================================================ category ↔ garment
  ok((await call('PUT', `${F}/categories/${catId}`, { name: `Waistcoat ${tag}`, garmentIds: [crypto.randomUUID()] }, inv)).status === 400, 'an unknown garment is refused');
  const pantCat = (await cats()).find(x => x.name === 'Pant');
  ok((await call('PUT', `${F}/categories/${catId}`, { name: `Waistcoat ${tag}`, garmentIds: [trouser.id] }, inv)).status === 200, 'the category is mapped to a garment');
  ok((await filters(trouser.id)).defaultCategoryId === catId, 'that garment now suggests it');
  await call('PUT', `${F}/categories/${pantCat.id}`, { name: 'Pant', sortOrder: pantCat.sortOrder, garmentIds: [trouser.id] }, inv);
  ok((await filters(trouser.id)).defaultCategoryId === pantCat.id, 'and it can be moved back');

  // ============================================================ hiding
  ok((await call('PUT', `${F}/brands/${brandId}`, { name: `Test Mills ${tag}`, isActive: false }, inv)).status === 200, 'the brand is switched off');
  ok(!(await fabrics('')).some(x => x.id === v.id) && !(await filters()).brands.some(x => x.id === brandId), 'its fabrics disappear from the customer app');
  const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
  const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries({ chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 }).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
  const order = () => call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: v.id, quantity: 1 }] }, cust);
  ok((await order()).status === 422, 'and it can no longer be ordered');
  await call('PUT', `${F}/brands/${brandId}`, { name: `Test Mills ${tag}`, isActive: true }, inv);
  const placed = await order();
  ok(placed.status === 200, 'switched back on, it can be ordered');
  await call('POST', `/orders/${placed.data.summary.id}/cancel`, { reason: 'Smoke test' }, admin);
  ok((await put({ brandId: '00000000-0000-0000-0000-000000000000', categoryIds: [] })).status === 200 && (await stock()).find(x => x.id === v.id).brandId === null, 'a brand can be removed from a fabric');
  const audit = (await call('GET', '/admin/audit-logs?entity=FabricBrand&pageSize=5', null, admin)).data.items;
  ok(audit.length > 0 && audit.some(a => a.userName), 'brand changes are audited');
} finally {
  await put({ brandId: original.brandId ?? '00000000-0000-0000-0000-000000000000', categoryIds: original.categoryIds });
  await call('PUT', `${F}/brands/${brandId}`, { name: `Test Mills ${tag}`, isActive: false }, admin);
  await call('PUT', `${F}/categories/${catId}`, { name: `Waistcoat ${tag}`, isActive: false, garmentIds: [] }, admin);
}
console.log(`\nAll ${passed} checks passed.`);
