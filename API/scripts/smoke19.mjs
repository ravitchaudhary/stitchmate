// Category -> sub-category -> garment. Usage: node scripts/smoke19.mjs [baseUrl]   Creates data: use a throwaway database.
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

const cats = (await call('GET', '/admin/catalog/categories', null, admin)).data;
const men = cats.find(c => c.gender === 'Male'), women = cats.find(c => c.gender === 'Female');
ok(men && women && 'isActive' in men && 'sortOrder' in men, "the category master lists Men's and Women's with order and status");

const mk = (categoryId, name, extra = {}) => call('POST', '/admin/catalog/subcategories', { categoryId, name, sortOrder: 1, isActive: true, ...extra }, admin);
const full = await mk(men.id, 'Full Shirt ' + tag), half = await mk(men.id, 'Half Shirt ' + tag), kurti = await mk(women.id, 'Kurti ' + tag);
ok([full, half, kurti].every(x => x.status === 200 && x.data.id), 'sub-categories are created under Men\'s and Women\'s');
ok((await mk(men.id, 'Full Shirt ' + tag)).status === 409, 'the same name twice in a category is refused');
ok((await mk(men.id, '  ')).status === 400, 'a blank name is refused');
ok((await call('PUT', `/admin/catalog/subcategories/${half.data.id}`, { categoryId: men.id, name: 'Half Sleeve Shirt ' + tag, sortOrder: 2, isActive: true }, admin)).data.name.startsWith('Half Sleeve'), 'a sub-category can be renamed');

const garment = (sub, categoryId, code, name) => call('POST', '/admin/catalog/garments', { categoryId, subCategoryId: sub, code, name, description: name, baseStitchingPrice: 500, estimatedDays: 5, isActive: true }, admin);
const g1 = await garment(full.data.id, men.id, 'FS-' + tag, 'Formal Full Shirt'), g2 = await garment(half.data.id, men.id, 'HS-' + tag, 'Casual Half Shirt'), g3 = await garment(kurti.data.id, women.id, 'KU-' + tag, 'Cotton Kurti');
ok([g1, g2, g3].every(x => x.status === 200), 'garments are saved with a sub-category');
ok((await garment(kurti.data.id, men.id, 'BAD-' + tag, 'Wrong')).status === 400, "a garment cannot use another category's sub-category");
ok((await garment(null, men.id, 'NO-' + tag, 'Plain Garment')).status === 200, 'a garment can have no sub-category');

// What the customer sees
const subsM = (await call('GET', '/catalog/subcategories?gender=Male', null, cust)).data;
ok(subsM.some(s => s.id === full.data.id) && subsM.some(s => s.id === half.data.id) && !subsM.some(s => s.id === kurti.data.id), "Men's sub-categories exclude Women's");
const subsW = (await call('GET', '/catalog/subcategories?gender=Female', null, cust)).data;
ok(subsW.some(s => s.id === kurti.data.id) && !subsW.some(s => s.id === full.data.id), "Women's sub-categories exclude Men's");
const byCat = (await call('GET', `/catalog/subcategories?categoryId=${men.id}`, null, cust)).data;
ok(byCat.length >= 2 && byCat.every(s => s.categoryId === men.id), 'sub-categories filter by category');
const gFull = (await call('GET', `/catalog/garments?gender=Male&subCategoryId=${full.data.id}`, null, cust)).data;
ok(gFull.length === 1 && gFull[0].name === 'Formal Full Shirt' && gFull[0].subCategoryName === 'Full Shirt ' + tag, 'picking Full Shirt shows only its garments, with the sub-category named');
ok((await call('GET', '/catalog/garments?gender=Male', null, cust)).data.length >= 3, 'with no sub-category chosen all garments of the category show');
const detail = (await call('GET', `/catalog/garments/${g1.data.id}`, null, cust)).data;
ok(detail.garment.subCategoryId === full.data.id, 'garment detail carries its sub-category');

// An empty or inactive sub-category is hidden from customers but stays in the admin master
const empty = await mk(men.id, 'Empty ' + tag);
ok(!(await call('GET', '/catalog/subcategories?gender=Male', null, cust)).data.some(s => s.id === empty.data.id), 'a sub-category with no garments is not offered to customers');
await call('PUT', `/admin/catalog/subcategories/${half.data.id}`, { categoryId: men.id, name: 'Half Sleeve Shirt ' + tag, sortOrder: 2, isActive: false }, admin);
ok(!(await call('GET', '/catalog/subcategories?gender=Male', null, cust)).data.some(s => s.id === half.data.id), 'an inactive sub-category is hidden from customers');
const adminList = (await call('GET', '/admin/catalog/subcategories', null, admin)).data;
ok(adminList.some(s => s.id === half.data.id && !s.isActive && s.garmentCount === 1), 'the admin master still lists it with its garment count');
ok((await call('PUT', `/admin/catalog/subcategories/${full.data.id}`, { categoryId: women.id, name: 'Full Shirt ' + tag, sortOrder: 1, isActive: true }, admin)).status === 409, 'a sub-category that has garments cannot be moved to another category');
ok((await call('GET', '/admin/catalog/subcategories', null, cust)).status === 403, 'customers cannot use the admin master');
console.log(`\n${passed} checks passed`);
